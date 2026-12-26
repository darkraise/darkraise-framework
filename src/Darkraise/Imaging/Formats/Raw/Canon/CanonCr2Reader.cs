// Origin: https://dechifro.org/dcraw/dcraw.c (identify, apply_tiff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>Canon's CR2, with the pictures of reduced size (sRAW, mRAW), and the TIFF files of the EOS-1D and 1Ds.</summary>
internal sealed class CanonCr2Reader : IRawFormatReader
{
    /// <inheritdoc/>
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.CanonCr2];

    /// <inheritdoc/>
    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => ReadCamera(OpenTiff(source, context)).Color;

    /// <inheritdoc/>
    public SizeI ReadSize(IByteSource source, RawDecodeContext context) => Stream.Find(source, context).Picture.Size;

    /// <inheritdoc/>
    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        var stream = Stream.Find(source, context);
        CanonPicture picture = stream.Picture;

        // The shortest code of a sample is a bit; half of a small raw's samples are chroma of two pixels or more.
        if (picture.Width * (long)picture.Height > stream.Length * 8)
        {
            throw new MalformedFileException(
                $"The CR2's picture of {picture.Width}x{picture.Height} samples has a stream of {stream.Length} bytes."
            );
        }

        return picture.Read(frame => stream.Decode(source, frame, context), context);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = OpenTiff(source, context);
        IReadOnlyList<RawPreview> previews = tiff.Previews();
        return previews.Count == 0 && ReadStrip(source, tiff) is { } strip ? [strip] : previews;
    }

    // The EOS-1D's one preview, the first directory's rows of red, green and blue bytes.
    private static RawPreview? ReadStrip(IByteSource source, VendorTiff tiff)
    {
        TiffIfd first = tiff.Directories[0];
        if (
            tiff.Values(first, 256) is not [> 0 and <= ushort.MaxValue and var width]
            || tiff.Values(first, 257) is not [> 0 and <= ushort.MaxValue and var height]
            || tiff.Values(first, 258) is not [8, 8, 8]
            || tiff.Values(first, 259) is not [1]
            || tiff.Values(first, 273) is not [var offset]
            || tiff.Values(first, 279) is not [var length]
        )
        {
            return null;
        }

        ulong size = width * height * 3;
        ulong end = (ulong)source.Length;
        return length >= size && size <= end && offset <= end - size
            ? new RawPreview(RawPreviewKind.Rgb8, (long)offset, (long)size, (int)width, (int)height, tiff.Orientation)
            : null;
    }

    private static VendorTiff OpenTiff(IByteSource source, RawDecodeContext context) => VendorTiff.Open(source, 0, context);

    private static CanonCamera ReadCamera(VendorTiff tiff) => CanonCamera.Read(tiff.Model, tiff.OpenMakerNote(), null);

    // The JPEG stream of the sensor's samples and the picture its header describes.
    internal sealed record Stream(long Offset, long Length, CanonSlices Slices, CanonCamera Camera, int LitWidth)
    {
        public required CanonPicture Picture { get; init; }

        public static Stream Find(IByteSource source, RawDecodeContext context)
        {
            const ushort StripOffsets = 273;
            const ushort StripByteCounts = 279;
            const ushort SliceWidths = 50752;
            const ushort EarlyStream = 0x81;
            VendorTiff tiff = OpenTiff(source, context);
            MakerNote? note = tiff.OpenMakerNote();
            CanonCamera camera = CanonCamera.Read(tiff.Model, note, null);
            if (note?.Integers(EarlyStream, 1) is [var early and > 0, ..])
                return Of(early, source.Length - early, default, 1);

            if (
                tiff.Picture is not { } raw
                || tiff.Values(raw, StripOffsets) is not [var offset, ..]
                || tiff.Values(raw, StripByteCounts) is not [var length, ..]
            )
            {
                throw new MalformedFileException("The CR2 has no directory of a raw picture.");
            }

            return Of(
                (long)Math.Min(offset, long.MaxValue),
                (long)Math.Min(length, long.MaxValue),
                CanonSlices.Read(tiff.Values(raw, SliceWidths)),
                0
            );

            Stream Of(long start, long bytes, CanonSlices slices, int layout)
            {
                bytes = Math.Min(bytes, source.Length - start);
                if (JpegFrame.Read(source, start, bytes) is not { IsLossless: true } frame)
                    throw new MalformedFileException("The CR2's raw picture is no lossless JPEG stream.");

                // The one precision that none but the small raws have.
                const int SmallRawBits = 15;
                if (frame.Bits != SmallRawBits)
                {
                    if (frame.Samples is not (1 or 2 or 4))
                        throw new UnsupportedFormatException($"The CR2's JPEG frame has {frame.Samples} samples a unit.");

                    return new Stream(start, bytes, slices, camera, 0)
                    {
                        Picture = new CanonPicture(
                            camera,
                            frame.Width,
                            frame.Height,
                            frame.Bits,
                            layout,
                            tiff.Orientation,
                            context
                        ),
                    };
                }

                (int width, int height, int litWidth) = SmallRawSize(frame, camera);
                return new Stream(start, bytes, slices, camera, litWidth)
                {
                    Picture = CanonPicture.Small(camera, width, height, litWidth, tiff.Orientation, context),
                };
            }
        }

        public void Decode(IByteSource source, RawFrame frame, RawDecodeContext context)
        {
            if (Picture.IsSmallRaw)
                CanonSmallRawDecoder.Decode(source, Offset, Length, Slices, Camera, LitWidth, frame, context);
            else
                CanonLosslessDecoder.Decode(source, Offset, Length, Slices, frame, context);
        }

        // Some cameras give the frame of a small raw another shape than its picture's, with as many samples.
        internal static (int Width, int Height, int LitWidth) SmallRawSize(JpegFrame frame, CanonCamera camera)
        {
            (int width, int height) = (frame.Width, frame.Height);
            if (camera.Sensor is { } sensor && sensor.Width * (long)sensor.Height == width * (long)height)
                (width, height) = (sensor.Width, sensor.Height);
            else if (height > width)
                (width, height) = (height, width);
            else if ((width, height) == (7200, 3888))
                (width, height) = (6480, 4320);

            // Columns of two sizes that hold no picture. dcraw falls through from the first case, 66 columns, into the second.
            int unlit = width switch
            {
                3344 => 72,
                3872 => 6,
                _ => 0,
            };
            return (width, height, width - unlit);
        }
    }
}
