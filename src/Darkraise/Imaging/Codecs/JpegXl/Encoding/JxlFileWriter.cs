// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/encode.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding;

// What a file holds beside its codestream: the TIFF data of an Exif block, an XMP packet and the reconstruction data of a
// JPEG, each null when there is none.
internal sealed record JxlFileBoxes(byte[]? Exif, byte[]? Xmp, byte[]? Jbrd);

// The image header and the boxes of a file. A codestream that needs no box is written bare.
internal static class JxlFileWriter
{
    // What a decoder of level 5, the level assumed without a jxll box, must read (VerifyLevelSettings).
    public const long Level5Side = 1 << 18;
    public const long Level5Pixels = 1 << 28;
    private const int Level5Profile = 1 << 22;
    private const uint Level5SampleBits = 12;
    private const byte Level10 = 10;

    private const int ProfileHeader = 128;

    private const uint Jxll = 0x6A786C6C;
    private const uint Brand = 0x6A786C20;

    // Level 10's limit (VerifyLevelSettings).
    private const int MaxProfile = 1 << 28;

    // The image header of a picture of integer samples, alpha at the same depth. lossy is for a picture whose colours are
    // stored in XYB: only what is stored as it is can need more than a reader's 16-bit buffers.
    public static JxlCodecMetadata Describe(
        int width,
        int height,
        uint bitsPerSample,
        JxlColorEncoding colours,
        bool alpha,
        bool lossy,
        int orientation
    )
    {
        var depth = new JxlBitDepth(false, bitsPerSample, 0);
        var image = new JxlImageMetadata(
            orientation,
            IntrinsicSize: null,
            PreviewSize: null,
            Animation: null,
            depth,
            Modular16BitBufferSufficient: bitsPerSample <= Level5SampleBits || (lossy && !alpha),
            alpha ? [new JxlExtraChannelInfo(JxlExtraChannelType.Alpha, depth, 0, "", false, [0, 0, 0, 0], 1)] : [],
            XybEncoded: lossy,
            colours,
            JxlToneMappingInfo.Default
        );
        return new JxlCodecMetadata(width, height, image, JxlCustomTransform.Default);
    }

    // The colour encoding of samples kept as they are: sRGB's, or with an ICC profile no more than gray or RGB.
    public static JxlColorEncoding ExactColours(bool gray, bool hasProfile) =>
        JxlColorEncoding.Srgb with
        {
            WantIcc = hasProfile,
            ColorSpace = gray ? JxlColorSpace.Gray : JxlColorSpace.Rgb,
        };

    // Whether a profile describes gray or RGB samples, as a picture of one or three colour channels needs.
    public static bool IsProfileOf(ReadOnlySpan<byte> icc, bool gray) =>
        icc.Length >= ProfileHeader && icc.Slice(16, 4).SequenceEqual(gray ? "GRAY"u8 : "RGB "u8);

    // The codestream up to its first frame. False when no reader would take the profile: it does not fit the format, or it
    // shrinks so far that readers hold its stream for a damaged one.
    public static bool TryWriteImageHeader(
        JxlCodecMetadata metadata,
        byte[]? icc,
        out byte[] header,
        CancellationToken cancellationToken
    )
    {
        header = [];
        if (icc?.Length > MaxProfile)
        {
            return false;
        }

        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteImageHeader(writer, metadata);
        if (metadata.Image.ColorEncoding.WantIcc)
        {
            JxlIccWriter.Write(writer, icc, cancellationToken);
        }

        writer.ZeroPadToByte();
        header = writer.Written.ToArray();
        return icc is null || GivesBack(header, icc, cancellationToken);
    }

    // Writes the file: header is TryWriteImageHeader's, and each frame is let go once it is written. Everything that can
    // fail or be cancelled happens before the first byte.
    public static void Write(
        Stream output,
        JxlCodecMetadata metadata,
        int profileLength,
        byte[] header,
        JxlEncodedFrame[] frames,
        JxlFileBoxes boxes,
        CancellationToken cancellationToken
    )
    {
        byte[][] frameHeaders = new byte[frames.Length][];
        long size = header.Length;
        for (int i = 0; i < frames.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var writer = new JxlBitWriter();
            frames[i].WriteHeader(writer, metadata);
            frameHeaders[i] = writer.Written.ToArray();
            size += frameHeaders[i].Length + frames[i].Bytes;
        }

        bool level10 = NeedsLevel10(metadata, profileLength);
        if (level10 || boxes.Exif is not null || boxes.Xmp is not null || boxes.Jbrd is not null)
        {
            WriteBoxes(output, level10, boxes);
            WriteBoxHeader(output, JxlBoxes.Jxlc, size);
        }

        output.Write(header);
        for (int i = 0; i < frames.Length; i++)
        {
            byte[][] sections = frames[i].Sections;
            frames[i] = null!;
            output.Write(frameHeaders[i]);
            foreach (byte[] section in sections)
            {
                output.Write(section);
            }
        }
    }

    private static bool NeedsLevel10(JxlCodecMetadata metadata, int profileLength) =>
        !metadata.Image.Modular16BitBufferSufficient
        || Math.Max(metadata.Width, metadata.Height) > Level5Side
        || metadata.Width * metadata.Height > Level5Pixels
        || profileLength > Level5Profile;

    // A decoder that rebuilds a JPEG as it reads needs the other boxes before the codestream.
    private static void WriteBoxes(Stream output, bool level10, JxlFileBoxes boxes)
    {
        output.Write(JxlBoxes.Signature);
        Span<byte> fileType = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(fileType, Brand);
        BinaryPrimitives.WriteUInt32BigEndian(fileType[4..], 0);
        BinaryPrimitives.WriteUInt32BigEndian(fileType[8..], Brand);
        WriteBox(output, JxlBoxes.Ftyp, [], fileType);
        if (level10)
        {
            WriteBox(output, Jxll, [], [Level10]);
        }

        if (boxes.Jbrd is { } jbrd)
        {
            WriteBox(output, JxlBoxes.Jbrd, [], jbrd);
        }

        if (boxes.Exif is { } exif)
        {
            // The box starts with the offset of the TIFF header behind it.
            WriteBox(output, JxlBoxes.Exif, [0, 0, 0, 0], exif);
        }

        if (boxes.Xmp is { } xmp)
        {
            WriteBox(output, JxlBoxes.Xml, [], xmp);
        }
    }

    private static void WriteBox(Stream output, uint type, ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> payload)
    {
        WriteBoxHeader(output, type, (long)prefix.Length + payload.Length);
        output.Write(prefix);
        output.Write(payload);
    }

    // A size over 32 bits follows the type in 64, with 1 in its place.
    private static void WriteBoxHeader(Stream output, uint type, long payload)
    {
        Span<byte> header = stackalloc byte[16];
        bool large = payload + 8 > uint.MaxValue;
        int length = large ? 16 : 8;
        BinaryPrimitives.WriteUInt32BigEndian(header, large ? 1 : (uint)(payload + length));
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], type);
        if (large)
        {
            BinaryPrimitives.WriteUInt64BigEndian(header[8..], (ulong)(payload + length));
        }

        output.Write(header[..length]);
    }

    private static bool GivesBack(byte[] header, byte[] icc, CancellationToken cancellationToken)
    {
        try
        {
            JxlHeaderInfo read = JxlHeader.Read(
                header.Length,
                (offset, target) => header.AsSpan((int)offset, target.Length).CopyTo(target),
                new JxlReadLimits(int.MaxValue, 0),
                cancellationToken
            );
            return read.Icc is { } back && back.AsSpan().SequenceEqual(icc);
        }
        catch (FileFormatException)
        {
            return false;
        }
    }
}
