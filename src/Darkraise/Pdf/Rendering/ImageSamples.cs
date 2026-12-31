// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_dib.cpp, jpx_decode_conversion.cpp, core/fxcodec/jpeg, core/fxcodec/jpx)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Compression;
using Darkraise.Pdf.Filters;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>The numbers of an image, in rows that begin at a byte. Rows may be missing at the end.</summary>
/// <param name="Bytes">The numbers, the first of a byte in its highest bits.</param>
/// <param name="Width">How many pixels a row has.</param>
/// <param name="Height">How many rows there should be.</param>
/// <param name="Bits">How many bits a number has.</param>
/// <param name="Components">How many numbers a pixel has.</param>
internal sealed record ImageSamples(ReadOnlyMemory<byte> Bytes, int Width, int Height, int Bits, int Components)
{
    private const int HighestReduction = 3;

    internal int Stride => GetStride(Width, Bits, Components);

    /// <summary>The space a JPEG 2000 file says its colours are in.</summary>
    internal Jp2ColourSpace? Space { get; init; }

    internal static int GetStride(int width, int bits, int components) =>
        checked((int)((((long)width * bits * components) + 7) / 8));

    /// <summary>Unpacks a picture.</summary>
    /// <param name="data">What the other filters left of it.</param>
    /// <param name="width">The width the file says it has.</param>
    /// <param name="height">The height the file says it has.</param>
    /// <param name="isIndexed">Whether its numbers are places in a table.</param>
    /// <param name="needed">The most pixels that will be seen; the picture may be made smaller when it has twice as many.</param>
    /// <param name="work">What unpacking it counts for.</param>
    /// <param name="maxBytes">The most bytes it may have.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal static ImageSamples Unpack(
        PdfStreamData data,
        int width,
        int height,
        bool isIndexed,
        SizeI needed,
        PdfWork work,
        long maxBytes,
        CancellationToken cancellationToken
    )
    {
        var limits = new DecodeLimits
        {
            MaxWidth = PdfImage.MaxSide,
            MaxHeight = PdfImage.MaxSide,
            MaxDecompressedBytes = maxBytes,
        };
        switch (data.Picture)
        {
            case PdfPictureFilter.CcittFax:
                return UnpackFax(data, width, height, work, maxBytes, cancellationToken);
            case PdfPictureFilter.Jbig2:
                return UnpackJbig2(data, width, height, work, limits, cancellationToken);
            case PdfPictureFilter.Jpeg:
                return UnpackJpeg(data, needed, work, limits, cancellationToken);
            default:
                return UnpackJpeg2000(
                    data,
                    isIndexed,
                    isIndexed ? 0 : GetReduction(width, height, needed),
                    work,
                    limits,
                    cancellationToken
                );
        }
    }

    private static byte[] Allocate(long stride, int height, PdfWork work, long maxBytes)
    {
        long size = stride * height;
        if (size > maxBytes)
            throw new ImageLimitExceededException($"An image of the PDF file takes more than {maxBytes} bytes.");
        work.Charge(size);
        return new byte[size];
    }

    // What is missing at the end takes no memory, since an image counts only the bytes it has.
    private static byte[] Cut(byte[] bytes, int length) => length == bytes.Length ? bytes : bytes[..length];

    private static ImageSamples UnpackFax(
        PdfStreamData data,
        int width,
        int height,
        PdfWork work,
        long maxBytes,
        CancellationToken cancellationToken
    )
    {
        const int DefaultColumns = 1728,
            MostRows = ushort.MaxValue;
        PdfDictionary parameters = data.Parameters;
        int coding = parameters.GetInt32("K"),
            columns = parameters.GetInt32("Columns", DefaultColumns),
            rows = parameters.GetInt32("Rows");
        columns = columns > 0 ? columns : width;
        rows = rows is > 0 and <= MostRows ? rows : height;
        if (columns > PdfImage.MaxSide)
            throw new MalformedFileException("A fax image of the PDF file is too wide.");
        bool isInverted = !IsSet(parameters["BlackIs1"]);
        var options = new CcittFaxOptions(
            coding < 0 ? CcittFaxCoding.Group4
                : coding == 0 ? CcittFaxCoding.Group3OneDimensional
                : CcittFaxCoding.Group3TwoDimensional,
            IsSet(parameters["EncodedByteAlign"]),
            !IsSet(parameters["EndOfLine"]) && !BeginsWithEol(data.Bytes.Span)
        );
        var decoder = new CcittFaxDecoder(data.Bytes, options, columns);
        int stride = GetStride(width, 1, 1);
        byte[] bytes = Allocate(stride, Math.Min(rows, height), work, maxBytes);
        byte[] line = new byte[GetStride(columns, 1, 1)];
        int row = 0;
        for (; row * (long)stride < bytes.Length; row++)
        {
            if (row % 64 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (decoder.ReadLine(line) == CcittFaxLine.PastEnd)
                break;
            Span<byte> to = bytes.AsSpan(row * stride, stride);
            line.AsSpan(0, Math.Min(line.Length, stride)).CopyTo(to);
            if (isInverted)
                Invert(to);
        }

        return new ImageSamples(Cut(bytes, row * stride), width, height, 1, 1);

        static bool BeginsWithEol(ReadOnlySpan<byte> bytes) => bytes is [0, < 0x20, ..];

        static bool IsSet(PdfObject value) =>
            value is PdfBoolean { Value: true } || (value as PdfNumber)?.ToInt32() is not (null or 0);
    }

    private static ImageSamples UnpackJbig2(
        PdfStreamData data,
        int width,
        int height,
        PdfWork work,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte> globals = data.Parameters["JBIG2Globals"] is PdfStream shared
            ? shared.DecodeKnown(work, limits.MaxDecompressedBytes, cancellationToken)
            : default;
        int stride = GetStride(width, 1, 1);
        byte[] bytes = Allocate(stride, height, work, limits.MaxDecompressedBytes);
        Jbig2Bitmap page = Jbig2Document
            .OpenEmbedded(globals, data.Bytes, limits, cancellationToken)
            .Decode(0, cancellationToken);
        for (int y = 0; y < Math.Min(height, page.Height); y++)
        {
            int count = Math.Min(stride, GetStride(page.Width, 1, 1));
            page.Data.AsSpan(y * page.Stride, count).CopyTo(bytes.AsSpan(y * stride));
        }

        Invert(bytes);
        return new ImageSamples(bytes, width, height, 1, 1);
    }

    private static void Invert(Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)~bytes[i];
    }

    private static int GetReduction(int width, int height, SizeI needed) =>
        BitOperations.Log2((uint)Math.Max(1, Math.Min(width / Math.Max(needed.Width, 1), height / Math.Max(needed.Height, 1))));

    private static ImageSamples UnpackJpeg(
        PdfStreamData data,
        SizeI needed,
        PdfWork work,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        const int BlockSize = 8;
        ReadOnlyMemory<byte> file = data.Bytes;
        int start = file.Span.IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8]);
        byte[] bytes = file[Math.Max(start, 0)..].ToArray();
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(new JpegInput(bytes), limits, stopAtFirstSos: true, cancellationToken);
        JpegFrame frame = headers.Frame;
        if (frame.Precision != 8)
            throw new UnsupportedFormatException($"A JPEG image of the PDF file has {frame.Precision} bits a sample.");
        if (frame.Components.Length == 3 && headers.Adobe is null && data.Parameters.GetInt32("ColorTransform", 1) == 0)
            bytes = KeepComponents(bytes);

        int reduction = Math.Min(GetReduction(frame.Width, frame.Height, needed), HighestReduction);
        if (
            frame.Width % (frame.Components.Max(component => component.H) * BlockSize) != 0
            || frame.Height % (frame.Components.Max(component => component.V) * BlockSize) != 0
        )
        {
            reduction = 0;
        }

        var sink = new SampleSink(work, limits.MaxDecompressedBytes);
        var request = new DecodeRequest
        {
            Limits = limits,
            TargetSize = reduction == 0 ? null : new SizeI(Shrink(frame.Width, reduction), Shrink(frame.Height, reduction)),
        };
        try
        {
            JpegDecoder.Decode(bytes, request, sink, cancellationToken);
        }
        catch (FileFormatException failure) when (failure is not ImageLimitExceededException && sink.Rows > 0)
        {
            // What was read before the damage is shown.
        }

        return new ImageSamples(Cut(sink.Bytes, sink.Rows * sink.Stride), sink.Width, sink.Height, BlockSize, sink.Components);
    }

    private static int Shrink(int size, int reduction) => (int)(((long)size + (1 << reduction) - 1) >> reduction);

    // An Adobe marker says that the components are red, green and blue, unless a JFIF one before it does not.
    private static byte[] KeepComponents(byte[] file)
    {
        ReadOnlySpan<byte> marker =
        [
            0xFF,
            0xD8,
            0xFF,
            0xEE,
            0,
            14,
            (byte)'A',
            (byte)'d',
            (byte)'o',
            (byte)'b',
            (byte)'e',
            0,
            100,
            0,
            0,
            0,
            0,
            0,
        ];
        byte[] changed = [.. marker, .. file.AsSpan(2)];
        int jfif = changed.AsSpan(marker.Length).IndexOf("JFIF\0"u8);
        if (jfif == 4)
            changed[marker.Length + jfif] = (byte)'X';
        return changed;
    }

    private static ImageSamples UnpackJpeg2000(
        PdfStreamData data,
        bool isIndexed,
        int reduction,
        PdfWork work,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        IByteSource source = ByteSource.FromMemory(data.Bytes);
        DecodedPicture picture = Jpeg2000Decoder.DecodeComponents(
            source,
            new ComponentRequest(reduction),
            !isIndexed,
            limits,
            cancellationToken
        );
        IReadOnlyList<DecodedComponent> components = picture.Components;
        DecodedComponent first = components[0];
        int count = isIndexed ? 1 : components.Count;
        for (int i = 1; i < count; i++)
        {
            if (components[i].Width == 0 || components[i].Height == 0)
                throw new MalformedFileException("A JPEG 2000 image of the PDF file has an empty component.");
        }

        Jp2ColourSpace space = picture.File.Colour.Space;
        bool isLuma =
            count == 3
            && (
                space is Jp2ColourSpace.Sycc or Jp2ColourSpace.Eycc
                || (first.Component.Dx == first.Component.Dy && components[1].Component.Dx != 1)
            );
        byte[] bytes = Allocate((long)first.Width * count, first.Height, work, limits.MaxDecompressedBytes);
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(components[i], first, bytes.AsSpan(i), count, isIndexed);
        }

        if (isLuma)
            ToRgb(bytes);
        return new ImageSamples(bytes, first.Width, first.Height, 8, count) { Space = space };
    }

    // Writes one component as every step-th byte, coarse ones as often as they are needed.
    private static void Write(DecodedComponent component, DecodedComponent first, Span<byte> to, int step, bool isIndexed)
    {
        int precision = component.Component.Precision,
            offset = component.Component.Signed ? 1 << (precision - 1) : 0,
            shift = precision - 8;
        long highest = (1L << precision) - 1;
        int at = 0;
        for (int y = 0; y < first.Height; y++)
        {
            int row = Math.Min((int)((long)y * component.Height / first.Height), component.Height - 1) * component.Width;
            for (int x = 0; x < first.Width; x++, at += step)
            {
                int column = component.Width == first.Width ? x : (int)((long)x * component.Width / first.Width);
                long value = Math.Clamp((long)component.Samples[row + column] + offset, 0, highest);
                if (shift > 0)
                    value = Math.Min((value >> shift) + ((value >> (shift - 1)) & 1), 255);
                else if (shift < 0 && !isIndexed)
                    value = value * 255 / highest;
                to[at] = (byte)value;
            }
        }
    }

    private static void ToRgb(Span<byte> pixels)
    {
        for (int i = 0; i + 2 < pixels.Length; i += 3)
        {
            int luma = pixels[i],
                blue = pixels[i + 1] - 128,
                red = pixels[i + 2] - 128;
            pixels[i] = (byte)Math.Clamp(luma + (int)(1.402 * red), 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(luma - (int)((0.344 * blue) + (0.714 * red)), 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(luma + (int)(1.772 * blue), 0, 255);
        }
    }

    private sealed class SampleSink(PdfWork work, long maxBytes) : IPixelSink
    {
        internal byte[] Bytes { get; private set; } = [];

        internal int Width { get; private set; }

        internal int Height { get; private set; }

        internal int Components { get; private set; }

        internal int Stride { get; private set; }

        /// <summary>How many rows came.</summary>
        internal int Rows { get; private set; }

        public void Begin(ImageHeader header)
        {
            (Width, Height) = (header.Extent.Width, header.Extent.Height);
            Components = header.Format.BytesPerPixel(0);
            Stride = GetStride(Width, 8, Components);
            Bytes = Allocate(Stride, Height, work, maxBytes);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            for (int i = 0; i < rowCount; i++)
                rows.Slice(i * stride, Stride).CopyTo(Bytes.AsSpan((y + i) * Stride));
            Rows = Math.Max(Rows, y + rowCount);
        }
    }
}
