using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>A PNG colour type and bit depth; <paramref name="Key"/> says a gray or RGB form carries a <c>tRNS</c> key.</summary>
internal readonly record struct PngForm(PngColorType ColorType, int BitDepth, bool Key)
{
    // The order ties go in when two forms take the same bits per pixel.
    internal static readonly PngColorType[] TieOrder =
    [
        PngColorType.Gray,
        PngColorType.Palette,
        PngColorType.Rgb,
        PngColorType.GrayAlpha,
        PngColorType.Rgba,
    ];

    public int Channels =>
        ColorType switch
        {
            PngColorType.GrayAlpha => 2,
            PngColorType.Rgb => 3,
            PngColorType.Rgba => 4,
            _ => 1,
        };

    public int BitsPerPixel => Channels * BitDepth;

    public int RowBytes(int width) => (int)(((long)width * BitsPerPixel + 7) / 8);

    // Sub-byte rows and palette indices are written unfiltered, as libpng's default heuristic does for them.
    public bool Unfiltered => BitDepth < 8 || ColorType == PngColorType.Palette;

    public static bool IsLegal(PngColorType type, int depth) =>
        type switch
        {
            PngColorType.Gray => depth is 1 or 2 or 4 or 8 or 16,
            PngColorType.Palette => depth is 1 or 2 or 4 or 8,
            _ => depth is 8 or 16,
        };
}

/// <summary>Palette entries as packed R, G, B, A bytes, those with alpha below 255 first.</summary>
internal sealed class PngPalette
{
    private readonly Dictionary<uint, byte> _index = [];

    public PngPalette(IReadOnlyList<uint> firstAppearance)
    {
        Entries = [.. firstAppearance.Where(c => (byte)c != 255), .. firstAppearance.Where(c => (byte)c == 255)];
        TransparentCount = firstAppearance.Count(c => (byte)c != 255);
        for (int i = 0; i < Entries.Length; i++)
            _index[Entries[i]] = (byte)i;
    }

    public uint[] Entries { get; }

    public int TransparentCount { get; }

    public byte IndexOf(uint rgba) => _index[rgba];

    public static uint Pack(int r, int g, int b, int a) => ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | (uint)a;
}

/// <summary>
/// Writes one frame's rows in a <see cref="PngForm"/> to a zlib stream, sequentially or Adam7-interlaced, and chooses and
/// checks the form an encode asks for.
/// </summary>
internal sealed class PngImageWriter
{
    private const int MaxPaletteColours = 256;

    private static readonly int[] Depths = [1, 2, 4, 8, 16];

    private readonly PngForm _form;
    private readonly PixelFormat _input;
    private readonly int _sampleDepth;
    private readonly PngPalette? _palette;

    public PngImageWriter(PngForm form, PixelFormat input, PngPalette? palette)
    {
        _form = form;
        _input = input;
        _sampleDepth = SampleDepth(input);
        _palette = palette;
    }

    public static int SampleDepth(PixelFormat format) => format.SampleType == SampleType.UInt16 ? 16 : 8;

    /// <summary>The input's own form: its own channels at its sample depth, BGRA written as RGBA.</summary>
    public static PngForm OwnForm(PixelFormat input) =>
        new(
            input.ChannelCount switch
            {
                1 => PngColorType.Gray,
                2 => PngColorType.GrayAlpha,
                3 => PngColorType.Rgb,
                _ => PngColorType.Rgba,
            },
            SampleDepth(input),
            false
        );

    /// <summary>
    /// The form the options ask for, checked against every pixel of <paramref name="buffer"/>; a palette form also gets its
    /// palette, and a keyed form its key in <paramref name="key"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The depth is illegal for the type or above the input's, or no form asked for
    /// holds every pixel exactly.</exception>
    public static PngForm Select(
        PixelBuffer buffer,
        PngColorType? colorType,
        int? bitDepth,
        out PngPalette? palette,
        out ushort[]? key,
        string paramName,
        CancellationToken cancellationToken
    )
    {
        palette = null;
        key = null;
        int sampleDepth = SampleDepth(buffer.Format);
        // The input's own form holds every pixel, so it needs no pass over the image.
        PngForm own = OwnForm(buffer.Format);
        if (colorType is null && bitDepth is null || colorType == own.ColorType && bitDepth == own.BitDepth)
            return own;
        if (colorType is { } type && bitDepth is { } depth && !PngForm.IsLegal(type, depth))
            throw new ArgumentException($"PNG {type} takes {LegalDepths(type)} bits per sample, not {depth}.", paramName);
        if (bitDepth is { } d && d is not (1 or 2 or 4 or 8 or 16))
            throw new ArgumentException($"PNG takes 1, 2, 4, 8 or 16 bits per sample, not {d}.", paramName);
        if (bitDepth > sampleDepth)
        {
            throw new ArgumentException(
                $"A PNG depth of {bitDepth} bits is above the input's {sampleDepth}-bit samples.",
                paramName
            );
        }

        var facts = ImageFacts.Gather(buffer, cancellationToken);
        var candidates = PngForm
            .TieOrder.Where(t => colorType is null || t == colorType)
            .SelectMany(t => Depths.Select(dd => (Type: t, Depth: dd)))
            .Where(c => PngForm.IsLegal(c.Type, c.Depth) && c.Depth <= sampleDepth && (bitDepth is null || c.Depth == bitDepth))
            .OrderBy(c => new PngForm(c.Type, c.Depth, false).BitsPerPixel)
            .ThenBy(c => Array.IndexOf(PngForm.TieOrder, c.Type))
            .ToList();
        if (candidates.Count == 0)
        {
            throw new ArgumentException(
                $"PNG has no {colorType?.ToString() ?? "colour type"} form at {bitDepth} bits.",
                paramName
            );
        }

        string? reason = null;
        foreach (var (t, dd) in candidates)
        {
            reason = facts.WhyNot(t, dd);
            if (reason is not null)
                continue;
            bool keyed = t is PngColorType.Gray or PngColorType.Rgb && !facts.Opaque;
            if (keyed)
                key = facts.Key;
            if (t == PngColorType.Palette)
                palette = new PngPalette(facts.Colours);
            return new PngForm(t, dd, keyed);
        }
        string asked =
            candidates.Count == 1 ? $"{candidates[0].Type} at {candidates[0].Depth} bits"
            : colorType is { } named ? $"{named} at any depth"
            : $"{bitDepth}-bit form";
        throw new ArgumentException($"PNG {asked} cannot hold this image exactly: {reason}.", paramName);
    }

    private static string LegalDepths(PngColorType type) =>
        type switch
        {
            PngColorType.Gray => "1, 2, 4, 8 or 16",
            PngColorType.Palette => "1, 2, 4 or 8",
            _ => "8 or 16",
        };

    /// <summary>The <c>tRNS</c> body of a keyed form: the key's samples at the form's depth, big-endian.</summary>
    public static byte[] KeyChunk(PngForm form, ushort[] key, int sampleDepth)
    {
        int shift = sampleDepth - form.BitDepth;
        var body = new byte[form.ColorType == PngColorType.Gray ? 2 : 6];
        for (int i = 0; i < body.Length / 2; i++)
            BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(i * 2), (ushort)(key[i] >> shift));
        return body;
    }

    /// <summary>Writes every row of <paramref name="buffer"/>, filtered, into <paramref name="zlib"/>.</summary>
    public void Write(PixelBuffer buffer, Stream zlib, bool interlace, CancellationToken cancellationToken)
    {
        int width = buffer.Width;
        if (!interlace)
        {
            WritePass(buffer, zlib, 0, 0, 1, 1, width, buffer.Height, cancellationToken);
            return;
        }
        foreach (var (x0, y0, dx, dy) in PngCodec.Adam7)
        {
            int passWidth = width > x0 ? (width - x0 + dx - 1) / dx : 0;
            int passHeight = buffer.Height > y0 ? (buffer.Height - y0 + dy - 1) / dy : 0;
            if (passWidth > 0 && passHeight > 0)
                WritePass(buffer, zlib, x0, y0, dx, dy, passWidth, passHeight, cancellationToken);
        }
    }

    private void WritePass(
        PixelBuffer buffer,
        Stream zlib,
        int x0,
        int y0,
        int dx,
        int dy,
        int passWidth,
        int passHeight,
        CancellationToken cancellationToken
    )
    {
        int rowBytes = _form.RowBytes(passWidth);
        int unit = Math.Max(1, _form.BitsPerPixel / 8);
        bool direct = _form.ColorType == PngColorType.Rgba && _form == OwnForm(_input) && dx == 1;
        byte[] raw = CodecBuffers.Rent(rowBytes);
        byte[] previous = CodecBuffers.Rent(rowBytes);
        byte[] filtered = CodecBuffers.Rent(rowBytes + 1);
        byte[] scratch = CodecBuffers.Rent(rowBytes);
        ushort[] samples = direct ? [] : new ushort[buffer.Width * 4];
        try
        {
            Array.Clear(previous, 0, rowBytes);
            for (int r = 0; r < passHeight; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> source = buffer.GetRow(0, y0 + (r * dy));
                if (direct)
                {
                    ToPngOrder(source, raw.AsSpan(0, rowBytes), _sampleDepth == 16, _input.ChannelOrder == ChannelOrder.Bgr);
                }
                else
                {
                    ReadSamples(source, _input, buffer.Width, samples);
                    Pack(samples, x0, dx, passWidth, raw.AsSpan(0, rowBytes));
                }
                if (_form.Unfiltered)
                {
                    filtered[0] = 0;
                    raw.AsSpan(0, rowBytes).CopyTo(filtered.AsSpan(1));
                }
                else
                {
                    PngFilters.FilterBest(
                        raw.AsSpan(0, rowBytes),
                        previous.AsSpan(0, rowBytes),
                        unit,
                        filtered.AsSpan(0, rowBytes + 1),
                        scratch.AsSpan(0, rowBytes)
                    );
                }
                zlib.Write(filtered, 0, rowBytes + 1);
                (raw, previous) = (previous, raw);
            }
        }
        finally
        {
            CodecBuffers.Return(raw);
            CodecBuffers.Return(previous);
            CodecBuffers.Return(filtered);
            CodecBuffers.Return(scratch);
        }
    }

    // Pixels x0, x0 + dx, ... of a row of R, G, B, A samples, packed in the form: sub-byte samples MSB first, 16-bit
    // samples big-endian.
    private void Pack(ReadOnlySpan<ushort> samples, int x0, int dx, int count, Span<byte> row)
    {
        int depth = _form.BitDepth;
        int shift = _sampleDepth - depth;
        if (depth < 8)
            row.Clear();
        int bit = 0;
        int at = 0;
        for (int i = 0; i < count; i++)
        {
            int p = (x0 + (i * dx)) * 4;
            switch (_form.ColorType)
            {
                case PngColorType.Palette:
                    uint colour = PngPalette.Pack(
                        samples[p] >> (_sampleDepth - 8),
                        samples[p + 1] >> (_sampleDepth - 8),
                        samples[p + 2] >> (_sampleDepth - 8),
                        samples[p + 3] >> (_sampleDepth - 8)
                    );
                    Put(row, depth, _palette!.IndexOf(colour), ref at, ref bit);
                    break;
                case PngColorType.Gray:
                    Put(row, depth, samples[p] >> shift, ref at, ref bit);
                    break;
                case PngColorType.GrayAlpha:
                    Put(row, depth, samples[p] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 3] >> shift, ref at, ref bit);
                    break;
                case PngColorType.Rgb:
                    Put(row, depth, samples[p] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 1] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 2] >> shift, ref at, ref bit);
                    break;
                default:
                    Put(row, depth, samples[p] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 1] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 2] >> shift, ref at, ref bit);
                    Put(row, depth, samples[p + 3] >> shift, ref at, ref bit);
                    break;
            }
        }
    }

    private static void Put(Span<byte> row, int depth, int value, ref int at, ref int bit)
    {
        if (depth == 16)
        {
            BinaryPrimitives.WriteUInt16BigEndian(row[at..], (ushort)value);
            at += 2;
        }
        else if (depth == 8)
        {
            row[at++] = (byte)value;
        }
        else
        {
            row[bit >> 3] |= (byte)(value << (8 - depth - (bit & 7)));
            bit += depth;
        }
    }

    // Host-order samples in R, G, B, A or B, G, R, A; big-endian R, G, B, A out.
    internal static void ToPngOrder(ReadOnlySpan<byte> source, Span<byte> destination, bool wide, bool bgr)
    {
        int sampleBytes = wide ? 2 : 1;
        int pixelBytes = 4 * sampleBytes;
        for (int i = 0; i < destination.Length; i += pixelBytes)
        {
            for (int channel = 0; channel < 4; channel++)
            {
                int from = bgr && channel < 3 ? 2 - channel : channel;
                int s = i + (from * sampleBytes);
                int d = i + (channel * sampleBytes);
                if (wide)
                    BinaryPrimitives.WriteUInt16BigEndian(destination[d..], BitConverter.ToUInt16(source[s..]));
                else
                    destination[d] = source[s];
            }
        }
    }

    // One row of an encodable format as R, G, B, A samples at its own depth: gray repeats into R, G and B, and a format
    // without alpha reads as opaque.
    internal static void ReadSamples(ReadOnlySpan<byte> row, PixelFormat format, int width, Span<ushort> samples)
    {
        int channels = format.ChannelCount;
        bool wide = format.SampleType == SampleType.UInt16;
        bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
        ushort max = wide ? ushort.MaxValue : byte.MaxValue;
        ReadOnlySpan<ushort> wideRow = wide ? MemoryMarshal.Cast<byte, ushort>(row[..(width * channels * 2)]) : [];
        for (int x = 0; x < width; x++)
        {
            int s = x * channels;
            int d = x * 4;
            switch (channels)
            {
                case 1:
                case 2:
                    samples[d] = samples[d + 1] = samples[d + 2] = At(row, wideRow, wide, s);
                    samples[d + 3] = channels == 2 ? At(row, wideRow, wide, s + 1) : max;
                    break;
                default:
                    samples[d] = At(row, wideRow, wide, s + (bgr ? 2 : 0));
                    samples[d + 1] = At(row, wideRow, wide, s + 1);
                    samples[d + 2] = At(row, wideRow, wide, s + (bgr ? 0 : 2));
                    samples[d + 3] = channels == 4 ? At(row, wideRow, wide, s + 3) : max;
                    break;
            }
        }
    }

    private static ushort At(ReadOnlySpan<byte> row, ReadOnlySpan<ushort> wideRow, bool wide, int i) =>
        wide ? wideRow[i] : row[i];

    // What one pass over the image learns about the forms that can hold it.
    private sealed class ImageFacts
    {
        private readonly int _sampleDepth;
        private readonly bool[] _colourExact = [true, true, true, true, true];
        private readonly bool[] _alphaExact = [true, true, true, true, true];
        private readonly Dictionary<uint, int> _seen = [];
        private bool _gray = true;
        private bool _alphaBinary = true;
        private bool _keyConsistent = true;
        private bool _keyCollides;

        private ImageFacts(int sampleDepth) => _sampleDepth = sampleDepth;

        public bool Opaque { get; private set; } = true;

        public ushort[]? Key { get; private set; }

        public List<uint> Colours { get; } = [];

        private bool KeyUsable => Key is not null && _alphaBinary && _keyConsistent && !_keyCollides;

        public static ImageFacts Gather(PixelBuffer buffer, CancellationToken cancellationToken)
        {
            int depth = SampleDepth(buffer.Format);
            var facts = new ImageFacts(depth);
            var samples = new ushort[buffer.Width * 4];
            for (int y = 0; y < buffer.Height; y++)
            {
                if (y % PngCodec.BandRows == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                ReadSamples(buffer.GetRow(0, y), buffer.Format, buffer.Width, samples);
                facts.Add(samples);
            }
            // An opaque pixel of the key colour would turn transparent, so the key needs a second look.
            if (facts.Key is not null && facts._alphaBinary && facts._keyConsistent)
            {
                for (int y = 0; y < buffer.Height && !facts._keyCollides; y++)
                {
                    if (y % PngCodec.BandRows == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    ReadSamples(buffer.GetRow(0, y), buffer.Format, buffer.Width, samples);
                    facts.CheckKey(samples);
                }
            }
            return facts;
        }

        private void Add(ReadOnlySpan<ushort> samples)
        {
            int max = (1 << _sampleDepth) - 1;
            int narrow = _sampleDepth - 8;
            for (int p = 0; p < samples.Length; p += 4)
            {
                ushort r = samples[p],
                    g = samples[p + 1],
                    b = samples[p + 2],
                    a = samples[p + 3];
                _gray &= r == g && g == b;
                for (int i = 0; i < 4; i++)
                {
                    int depth = 1 << i;
                    _colourExact[i] &= Exact(r, depth) && Exact(g, depth) && Exact(b, depth);
                    _alphaExact[i] &= Exact(a, depth);
                }
                if (a != max)
                {
                    Opaque = false;
                    _alphaBinary &= a == 0;
                }
                if (a == 0)
                {
                    if (Key is null)
                        Key = [r, g, b];
                    else
                        _keyConsistent &= Key[0] == r && Key[1] == g && Key[2] == b;
                }
                if (Colours.Count <= MaxPaletteColours)
                {
                    uint colour = PngPalette.Pack(r >> narrow, g >> narrow, b >> narrow, a >> narrow);
                    if (_seen.TryAdd(colour, Colours.Count))
                        Colours.Add(colour);
                }
            }
        }

        private void CheckKey(ReadOnlySpan<ushort> samples)
        {
            for (int p = 0; p < samples.Length; p += 4)
            {
                if (samples[p + 3] != 0 && samples[p] == Key![0] && samples[p + 1] == Key[1] && samples[p + 2] == Key[2])
                    _keyCollides = true;
            }
        }

        // Whether a sample equals the bit replication of its own top depth bits, which is what the decoder widens to.
        private bool Exact(int sample, int depth)
        {
            if (depth >= _sampleDepth)
                return true;
            int top = sample >> (_sampleDepth - depth);
            int widened = 0;
            for (int filled = 0; filled < _sampleDepth; filled += depth)
                widened = (widened << depth) | top;
            return widened == sample;
        }

        private static int Slot(int depth) => BitOperations.Log2((uint)depth);

        public string? WhyNot(PngColorType type, int depth)
        {
            bool colourExact = depth >= _sampleDepth || _colourExact[Slot(depth)];
            bool alphaExact = depth >= _sampleDepth || _alphaExact[Slot(depth)];
            string inexact = $"a sample is not exact at {depth} bits";
            switch (type)
            {
                case PngColorType.Gray:
                case PngColorType.Rgb:
                    if (type == PngColorType.Gray && !_gray)
                        return "a pixel is not gray";
                    if (!colourExact)
                        return inexact;
                    return Opaque || KeyUsable ? null : "its alpha is neither opaque nor one transparent colour a key can mark";
                case PngColorType.Palette:
                    if (!_colourExact[Slot(8)] || !_alphaExact[Slot(8)])
                        return "a sample is not exact at 8 bits";
                    return Colours.Count > 1 << depth ? $"it has more than {1 << depth} colours" : null;
                case PngColorType.GrayAlpha:
                    if (!_gray)
                        return "a pixel is not gray";
                    return colourExact && alphaExact ? null : inexact;
                default:
                    return colourExact && alphaExact ? null : inexact;
            }
        }
    }
}
