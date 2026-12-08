using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Pnm;

// How a file stores its raster: bits or numbers as text, packed bits, one or two bytes a sample, or floats.
internal enum PnmRaster
{
    PlainBits,
    PlainNumbers,
    Bits,
    Bytes,
    Floats,
}

// A PNM, PAM or PFM header. P1 to P6, PF and Pf are whitespace-separated tokens: the magic number, the width, the
// height, then the maxval (none for a bitmap) or a PFM's scale, and one whitespace byte before the raster. A '#'
// starts a comment that runs to the end of its line and reads as that line end, so a comment can stand wherever
// whitespace can. P7 is lines instead: WIDTH, HEIGHT, DEPTH and MAXVAL once each in any order, TUPLTYPE lines that
// are not used, comments and blank lines, then ENDHDR. The header lies in the file's first 65,536 bytes.
internal readonly record struct PnmHeader(
    PnmRaster Raster,
    int Width,
    int Height,
    int Channels,
    int MaxValue,
    bool BigEndian,
    long RasterOffset
)
{
    internal const int MaxBytes = 65_536;

    private const int FirstRead = 512;
    private const int MaxScaleBytes = 64;
    private const int MaxBandRows = 256;

    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);
    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);

    internal bool IsFloat => Raster == PnmRaster.Floats;

    internal bool IsPlain => Raster is PnmRaster.PlainBits or PnmRaster.PlainNumbers;

    // Samples above 255 are delivered, and stored in a raw raster, as two bytes.
    internal bool Wide => MaxValue > 255;

    internal int SampleBytes => IsFloat ? 4 : (Wide ? 2 : 1);

    // The bytes of a delivered pixel, which a raster of bytes or floats stores a pixel in too.
    internal int PixelBytes => Channels * SampleBytes;

    internal int StoredRowBytes => Raster == PnmRaster.Bits ? (Width + 7) / 8 : Width * PixelBytes;

    internal int BitsPerSample => IsFloat ? 32 : 32 - int.LeadingZeroCount(MaxValue);

    internal PixelFormat Format =>
        (Channels, IsFloat, Wide) switch
        {
            (1, true, _) => GrayFloat,
            (_, true, _) => RgbFloat,
            (1, _, false) => PixelFormat.Gray8,
            (2, _, false) => PixelFormat.GrayAlpha8,
            (3, _, false) => PixelFormat.Rgb8,
            (_, _, false) => PixelFormat.Rgba8,
            (1, _, true) => PixelFormat.Gray16,
            (2, _, true) => PixelFormat.GrayAlpha16,
            (3, _, true) => PixelFormat.Rgb16,
            _ => PixelFormat.Rgba16,
        };

    internal static bool IsSpace(int value) => value is ' ' or (>= '\t' and <= '\r');

    internal static bool IsDigit(int value) => value is >= '0' and <= '9';

    internal static bool IsMagic(byte kind) => kind is (>= (byte)'1' and <= (byte)'7') or (byte)'F' or (byte)'f';

    // Reads the header. Most headers fit the first read; a longer one is read again from a pooled buffer.
    internal static PnmHeader Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        CodecCheckpoints.Check(CodecCheckpoints.PnmHeader, 0, cancellationToken);
        long length = source.Length;
        Span<byte> first = stackalloc byte[(int)Math.Min(length, FirstRead)];
        Fill(source, first);
        if (TryParse(first, limits, out PnmHeader header))
            return header;
        if (length > FirstRead)
        {
            int size = (int)Math.Min(length, MaxBytes);
            byte[] buffer = CodecBuffers.Rent(size);
            try
            {
                Fill(source, buffer.AsSpan(0, size));
                if (TryParse(buffer.AsSpan(0, size), limits, out header))
                    return header;
            }
            finally
            {
                CodecBuffers.Return(buffer);
            }
        }
        throw new MalformedFileException(
            length > MaxBytes ? "The PNM header is longer than 65,536 bytes." : "The file ends inside its PNM header."
        );
    }

    private static void Fill(IByteSource source, Span<byte> head)
    {
        if (head.Length > 0 && source.ReadAt(0, head) < head.Length)
            throw new MalformedFileException("The source ended before the length it reports.");
    }

    // Parses a header from the file's first bytes. False when the header runs past the bytes given, which decides
    // nothing: the caller knows whether the file holds more.
    internal static bool TryParse(ReadOnlySpan<byte> head, DecodeLimits limits, out PnmHeader header)
    {
        header = default;
        if (head.Length < 3)
            return false;
        byte kind = head[1];
        if (head[0] != 'P' || !IsMagic(kind) || !IsSpace(head[2]))
            throw new MalformedFileException("The file does not start with a PNM magic number and whitespace.");
        if (kind == '7')
            return TryParsePam(head, limits, out header);

        var scanner = new Scanner(head, 2);
        if (!TryNumber(ref scanner, "width", out int width) || !TryNumber(ref scanner, "height", out int height))
            return false;
        int maxValue = 1;
        bool bigEndian = false;
        if (kind is (byte)'F' or (byte)'f')
        {
            if (!TryScale(ref scanner, out bigEndian))
                return false;
        }
        else if (kind is not ((byte)'1' or (byte)'4') && !TryNumber(ref scanner, "maxval", out maxValue))
        {
            return false;
        }
        PnmRaster raster = kind switch
        {
            (byte)'1' => PnmRaster.PlainBits,
            (byte)'2' or (byte)'3' => PnmRaster.PlainNumbers,
            (byte)'4' => PnmRaster.Bits,
            (byte)'5' or (byte)'6' => PnmRaster.Bytes,
            _ => PnmRaster.Floats,
        };
        int channels = kind is (byte)'3' or (byte)'6' or (byte)'F' ? 3 : 1;
        header = Create(raster, width, height, channels, maxValue, bigEndian, scanner.Position, limits);
        return true;
    }

    private static PnmHeader Create(
        PnmRaster raster,
        int width,
        int height,
        int channels,
        int maxValue,
        bool bigEndian,
        int rasterOffset,
        DecodeLimits limits
    )
    {
        if (width == 0 || height == 0)
            throw new MalformedFileException($"The PNM declares an invalid size {width}x{height}.");
        if (channels == 0)
            throw new MalformedFileException("The PAM declares a depth of 0.");
        if (channels > 4)
            throw new UnsupportedFormatException($"A PAM of depth {channels} is not supported.");
        if (maxValue is 0 or > 65_535)
            throw new MalformedFileException($"The PNM maxval {maxValue} is not 1 to 65,535.");
        limits.CheckImage(width, height);
        var header = new PnmHeader(raster, width, height, channels, maxValue, bigEndian, rasterOffset);
        // A band is one buffer. Only limits raised far above their defaults let a width through that fails this.
        if ((long)width * header.PixelBytes * Math.Min(height, MaxBandRows) > Array.MaxLength)
            throw new ImageLimitExceededException($"A PNM {width} pixels wide is too wide to decode in bands.");
        return header;
    }

    // A decimal number and the one whitespace byte after it. A number too large for an int reads as the largest
    // int, which no limit lets through.
    private static bool TryNumber(ref Scanner scanner, string what, out int value)
    {
        value = 0;
        int next;
        do
        {
            next = scanner.Next();
        } while (IsSpace(next));
        if (next < 0)
            return false;
        long number = 0;
        int digits = 0;
        while (IsDigit(next))
        {
            number = Math.Min((number * 10) + (next - '0'), int.MaxValue);
            digits++;
            next = scanner.Next();
        }
        if (digits == 0 || (next >= 0 && !IsSpace(next)))
            throw new MalformedFileException($"The PNM {what} is not a number.");
        if (next < 0)
            return false;
        value = (int)number;
        return true;
    }

    // A PFM's scale and the one whitespace byte after it. Its sign is the byte order of the floats: positive for
    // most significant byte first. Its size multiplies nothing.
    private static bool TryScale(ref Scanner scanner, out bool bigEndian)
    {
        bigEndian = false;
        int next;
        do
        {
            next = scanner.Next();
        } while (IsSpace(next));
        Span<byte> token = stackalloc byte[MaxScaleBytes];
        int length = 0;
        while (next >= 0 && !IsSpace(next))
        {
            if (length == token.Length)
                throw new MalformedFileException("The PFM scale is not a number.");
            token[length++] = (byte)next;
            next = scanner.Next();
        }
        if (next < 0)
            return false;
        if (
            !double.TryParse(token[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out double scale)
            || !double.IsFinite(scale)
            || scale == 0
        )
            throw new MalformedFileException("The PFM scale is not a finite number other than zero.");
        bigEndian = scale > 0;
        return true;
    }

    private static bool TryParsePam(ReadOnlySpan<byte> head, DecodeLimits limits, out PnmHeader header)
    {
        header = default;
        // Whatever follows the magic number on its line is not read.
        int at = head.IndexOf((byte)'\n') + 1;
        if (at == 0)
            return false;
        int width = -1;
        int height = -1;
        int depth = -1;
        int maxValue = -1;
        while (true)
        {
            int end = head[at..].IndexOf((byte)'\n');
            if (end < 0)
                return false;
            ReadOnlySpan<byte> line = head.Slice(at, end).Trim(" \t\r\v\f"u8);
            at += end + 1;
            if (line.IsEmpty || line[0] == '#')
                continue;
            int space = line.IndexOfAny(" \t\r\v\f"u8);
            ReadOnlySpan<byte> label = space < 0 ? line : line[..space];
            ReadOnlySpan<byte> value = space < 0 ? [] : line[space..].Trim(" \t\r\v\f"u8);
            if (label.SequenceEqual("ENDHDR"u8))
                break;
            if (label.SequenceEqual("TUPLTYPE"u8))
                continue;
            if (label.SequenceEqual("WIDTH"u8))
                SetField(ref width, value, "WIDTH");
            else if (label.SequenceEqual("HEIGHT"u8))
                SetField(ref height, value, "HEIGHT");
            else if (label.SequenceEqual("DEPTH"u8))
                SetField(ref depth, value, "DEPTH");
            else if (label.SequenceEqual("MAXVAL"u8))
                SetField(ref maxValue, value, "MAXVAL");
            else
                throw new MalformedFileException("The PAM header holds a line that is none of its fields.");
        }
        if (width < 0 || height < 0 || depth < 0 || maxValue < 0)
            throw new MalformedFileException("The PAM header lacks one of WIDTH, HEIGHT, DEPTH and MAXVAL.");
        header = Create(PnmRaster.Bytes, width, height, depth, maxValue, false, at, limits);
        return true;
    }

    private static void SetField(ref int field, ReadOnlySpan<byte> value, string name)
    {
        if (field >= 0)
            throw new MalformedFileException($"The PAM header gives {name} twice.");
        if (value.IsEmpty || value.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
            throw new MalformedFileException($"The PAM {name} is not a number.");
        long number = 0;
        foreach (byte digit in value)
            number = Math.Min((number * 10) + (digit - '0'), int.MaxValue);
        field = (int)number;
    }

    // Reads the header's bytes one at a time, a comment as the line end that closes it.
    private ref struct Scanner(ReadOnlySpan<byte> bytes, int position)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;

        public int Position { get; private set; } = position;

        // The next byte, or -1 when the bytes given end first.
        public int Next()
        {
            if (Position >= _bytes.Length)
                return -1;
            byte value = _bytes[Position++];
            if (value != '#')
                return value;
            while (Position < _bytes.Length)
            {
                value = _bytes[Position++];
                if (value is (byte)'\n' or (byte)'\r')
                    return value;
            }
            return -1;
        }
    }
}
