using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Pnm;

// Writes one frame as a PBM, PGM or PPM in the raw or the plain form, as a PAM or as a PFM: the header, then the rows
// without padding. A sample is stored as the frame holds it, at a maxval of 255 or 65,535 by its type; a 16-bit sample
// is stored most significant byte first and a float least significant byte first. A plain raster starts a line at
// each image row.
internal static class PnmEncoder
{
    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);
    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);

    internal static readonly PixelFormat[] Formats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        GrayFloat,
        RgbFloat,
    ];

    private const int LineLength = 70;

    // The file is built before the enumerator advances and written after it, so a refused or cancelled encode writes
    // nothing and the caller may reuse the frame's buffer as soon as a second frame is asked for.
    internal static void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        PnmEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        PixelFormat input = buffer.Format;
        if (Array.IndexOf(Formats, input) < 0)
            throw new ArgumentException($"PNM encodes {string.Join(", ", Formats)}, not {input}.", nameof(frames));
        PnmFormat format = Resolve(buffer, options, cancellationToken);
        int width = buffer.Width;
        int height = buffer.Height;
        int channels = input.ChannelCount;
        bool wide = input.SampleType == SampleType.UInt16;
        bool bits = format == PnmFormat.Pbm;
        bool plain = options.Plain;

        byte[] head = Head(format, plain, width, height, channels, wide ? ushort.MaxValue : byte.MaxValue);
        // The most bytes one row takes. A plain sample is its digits and the space or line end after it; a line of
        // plain bits ends after 70 of them and at the row's end.
        long rowBytes = (bits, plain) switch
        {
            (true, true) => width + (width / LineLength) + 1L,
            (true, false) => (width + 7L) / 8,
            (false, true) => (long)width * channels * (wide ? 6 : 4),
            _ => (long)width * input.BytesPerPixel(0),
        };
        if (rowBytes > (Array.MaxLength - head.Length) / height)
        {
            throw new ArgumentException(
                $"An image of {width}x{height} pixels is too large for a PNM of the format {format}.",
                nameof(frames)
            );
        }

        var file = new byte[head.Length + (rowBytes * height)];
        head.CopyTo(file, 0);
        int length = head.Length;
        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            if (fileRow % PnmCodec.BandRows == 0)
                CodecCheckpoints.Check(CodecCheckpoints.PnmEncodeBand, fileRow, cancellationToken);
            // A PFM stores the image's last row first.
            ReadOnlySpan<byte> row = buffer.GetRow(0, format == PnmFormat.Pfm ? height - 1 - fileRow : fileRow);
            Span<byte> stored = file.AsSpan(length);
            length += (bits, plain) switch
            {
                (true, true) => PlainBits(row, stored),
                (true, false) => PackBits(row, stored),
                (false, true) => PlainNumbers(row, stored, wide),
                _ => StoreRow(row, stored, input),
            };
        }

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("PNM encodes a single frame.", nameof(frames));
        // An image of one band has one check; a token cancelled after it still stops the encode here.
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(file, 0, length);
    }

    // The format written. Auto takes the one format that stores the frame as it is and that any reader of the family
    // knows: a graymap or a pixmap, a PAM for a frame with an alpha channel, a PFM for floats. A named format takes
    // the frames it stores without a conversion.
    private static PnmFormat Resolve(PixelBuffer buffer, PnmEncoderOptions options, CancellationToken cancellationToken)
    {
        PixelFormat input = buffer.Format;
        bool floats = input.SampleType == SampleType.Float32;
        PnmFormat own =
            floats ? PnmFormat.Pfm
            : input.AlphaMode != AlphaMode.None ? PnmFormat.Pam
            : input.ColorModel == ColorModel.Gray ? PnmFormat.Pgm
            : PnmFormat.Ppm;
        PnmFormat format = options.Format == PnmFormat.Auto ? own : options.Format;
        bool takes = format switch
        {
            PnmFormat.Pbm => input == PixelFormat.Gray8,
            PnmFormat.Pam => !floats,
            _ => format == own,
        };
        if (!takes)
            throw new ArgumentException($"A {input} frame does not encode as {format}.", nameof(options));
        if (options.Plain && format is PnmFormat.Pam or PnmFormat.Pfm)
            throw new ArgumentException($"{format} has no plain form.", nameof(options));
        if (format == PnmFormat.Pbm)
            RequireBits(buffer, cancellationToken);
        return format;
    }

    // A bitmap stores black and white alone, and no sample is rounded to one of them.
    private static void RequireBits(PixelBuffer buffer, CancellationToken cancellationToken)
    {
        for (int y = 0; y < buffer.Height; y++)
        {
            if (y % PnmCodec.BandRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            int x = row.IndexOfAnyExcept((byte)0, (byte)255);
            if (x >= 0)
            {
                throw new ArgumentException(
                    $"A PBM stores the samples 0 and 255 alone; the frame holds {row[x]} at ({x}, {y}).",
                    nameof(buffer)
                );
            }
        }
    }

    private static byte[] Head(PnmFormat format, bool plain, int width, int height, int channels, int maxValue)
    {
        string w = width.ToString(CultureInfo.InvariantCulture);
        string h = height.ToString(CultureInfo.InvariantCulture);
        string max = maxValue.ToString(CultureInfo.InvariantCulture);
        string text = format switch
        {
            PnmFormat.Pbm => $"P{(plain ? '1' : '4')}\n{w} {h}\n",
            PnmFormat.Pgm => $"P{(plain ? '2' : '5')}\n{w} {h}\n{max}\n",
            PnmFormat.Ppm => $"P{(plain ? '3' : '6')}\n{w} {h}\n{max}\n",
            PnmFormat.Pam =>
                $"P7\nWIDTH {w}\nHEIGHT {h}\nDEPTH {channels}\nMAXVAL {max}\nTUPLTYPE {TupleType(channels)}\nENDHDR\n",
            // A negative scale says the floats are little-endian.
            _ => $"P{(channels == 3 ? 'F' : 'f')}\n{w} {h}\n-1.0\n",
        };
        return Encoding.ASCII.GetBytes(text);
    }

    private static string TupleType(int channels) =>
        channels switch
        {
            1 => "GRAYSCALE",
            2 => "GRAYSCALE_ALPHA",
            3 => "RGB",
            _ => "RGB_ALPHA",
        };

    // One row of a raw PGM or PPM, a PAM or a PFM. Returns the bytes written.
    private static int StoreRow(ReadOnlySpan<byte> row, Span<byte> stored, PixelFormat input)
    {
        stored = stored[..row.Length];
        switch (input.SampleType)
        {
            case SampleType.UInt16 when BitConverter.IsLittleEndian:
                BinaryPrimitives.ReverseEndianness(
                    MemoryMarshal.Cast<byte, ushort>(row),
                    MemoryMarshal.Cast<byte, ushort>(stored)
                );
                break;
            case SampleType.Float32 when !BitConverter.IsLittleEndian:
                BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, uint>(row), MemoryMarshal.Cast<byte, uint>(stored));
                break;
            default:
                row.CopyTo(stored);
                break;
        }
        if (input == PixelFormat.Bgra8)
        {
            for (int x = 0; x < stored.Length; x += 4)
                (stored[x], stored[x + 2]) = (stored[x + 2], stored[x]);
        }
        return row.Length;
    }

    // One row of a raw bitmap: a bit a pixel from the most significant bit down, 1 for black, the row ending on a
    // whole byte. The bytes written to are zero.
    private static int PackBits(ReadOnlySpan<byte> row, Span<byte> stored)
    {
        for (int x = 0; x < row.Length; x++)
        {
            if (row[x] == 0)
                stored[x >> 3] |= (byte)(0x80 >> (x & 7));
        }
        return (row.Length + 7) / 8;
    }

    // One row of a plain bitmap: a digit a pixel, 1 for black, with no space between them.
    private static int PlainBits(ReadOnlySpan<byte> row, Span<byte> stored)
    {
        int at = 0;
        for (int x = 0; x < row.Length; x++)
        {
            if (x > 0 && x % LineLength == 0)
                stored[at++] = (byte)'\n';
            stored[at++] = row[x] == 0 ? (byte)'1' : (byte)'0';
        }
        stored[at++] = (byte)'\n';
        return at;
    }

    // One row of a plain PGM or PPM: decimal samples a space apart, a line ending before the sample that would take
    // it past 70 characters.
    private static int PlainNumbers(ReadOnlySpan<byte> row, Span<byte> stored, bool wide)
    {
        ReadOnlySpan<ushort> words = wide ? MemoryMarshal.Cast<byte, ushort>(row) : default;
        int samples = wide ? words.Length : row.Length;
        int at = 0;
        int line = 0;
        for (int k = 0; k < samples; k++)
        {
            uint sample = wide ? words[k] : row[k];
            // The sample is written one byte on, and what goes before it is chosen once its length is known.
            int start = line == 0 ? at : at + 1;
            _ = sample.TryFormat(stored[start..], out int digits, default, CultureInfo.InvariantCulture);
            if (line > 0)
            {
                bool fits = line + 1 + digits <= LineLength;
                stored[at] = fits ? (byte)' ' : (byte)'\n';
                line = fits ? line + 1 : 0;
            }
            at = start + digits;
            line += digits;
        }
        stored[at++] = (byte)'\n';
        return at;
    }
}
