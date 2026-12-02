using System.Numerics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>
/// What a pass over an encode's frames learns about the PNG forms that hold every pixel exactly (spec §5): the candidate
/// forms the options allow, and the one an encode takes, the fewest bits per pixel with ties in
/// <see cref="PngForm.TieOrder"/>.
/// </summary>
internal sealed class PngFormAnalysis
{
    private const int MaxPaletteColours = 256;

    private static readonly int[] Depths = [1, 2, 4, 8, 16];

    private readonly int _sampleDepth;
    private readonly PngColorType? _colorType;
    private readonly int? _bitDepth;
    private readonly bool[] _colourExact = [true, true, true, true, true];
    private readonly bool[] _alphaExact = [true, true, true, true, true];
    private readonly Dictionary<uint, int> _seen = [];
    private bool _gray = true;
    private bool _alphaBinary = true;
    private bool _keyConsistent = true;
    private bool _keyCollides;

    private PngFormAnalysis(int sampleDepth, PngColorType? colorType, int? bitDepth)
    {
        _sampleDepth = sampleDepth;
        _colorType = colorType;
        _bitDepth = bitDepth;
    }

    public bool Opaque { get; private set; } = true;

    /// <summary>The colour of the transparent pixels, at the input's sample depth, when there are any.</summary>
    public ushort[]? Key { get; private set; }

    /// <summary>The distinct colours in first-appearance order, packed at 8 bits, stopping one past a palette's 256.</summary>
    public List<uint> Colours { get; } = [];

    private bool KeyUsable => Key is not null && _alphaBinary && _keyConsistent && !_keyCollides;

    /// <summary>Reads every pixel of <paramref name="frames"/>, which share one pixel format.</summary>
    public static PngFormAnalysis Gather(
        IReadOnlyList<PixelBuffer> frames,
        PngColorType? colorType,
        int? bitDepth,
        CancellationToken cancellationToken
    )
    {
        var analysis = new PngFormAnalysis(PngImageWriter.SampleDepth(frames[0].Format), colorType, bitDepth);
        var samples = new ushort[frames.Max(f => f.Width) * 4];
        foreach (PixelBuffer frame in frames)
        {
            for (int y = 0; y < frame.Height; y++)
            {
                if (y % PngCodec.BandRows == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                PngImageWriter.ReadSamples(frame.GetRow(0, y), frame.Format, frame.Width, samples);
                analysis.Add(samples.AsSpan(0, frame.Width * 4));
            }
        }
        // An opaque pixel of the key colour would turn transparent, and it may come before the key is known.
        if (analysis.Key is not null && analysis._alphaBinary && analysis._keyConsistent)
        {
            foreach (PixelBuffer frame in frames)
            {
                for (int y = 0; y < frame.Height && !analysis._keyCollides; y++)
                {
                    if (y % PngCodec.BandRows == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    PngImageWriter.ReadSamples(frame.GetRow(0, y), frame.Format, frame.Width, samples);
                    analysis.CheckKey(samples.AsSpan(0, frame.Width * 4));
                }
            }
        }
        return analysis;
    }

    /// <summary>
    /// The colour types and depths the options allow: legal, not above the input's sample depth, fewest bits per pixel
    /// first, ties in <see cref="PngForm.TieOrder"/>.
    /// </summary>
    public IReadOnlyList<(PngColorType Type, int Depth)> Allowed() =>
        [
            .. PngForm
                .TieOrder.Where(t => _colorType is null || t == _colorType)
                .SelectMany(t => Depths.Select(d => (Type: t, Depth: d)))
                .Where(c =>
                    PngForm.IsLegal(c.Type, c.Depth) && c.Depth <= _sampleDepth && (_bitDepth is null || c.Depth == _bitDepth)
                )
                .OrderBy(c => new PngForm(c.Type, c.Depth, false).BitsPerPixel)
                .ThenBy(c => Array.IndexOf(PngForm.TieOrder, c.Type)),
        ];

    /// <summary>The allowed forms that hold every pixel exactly, in the order <see cref="Allowed"/> gives.</summary>
    public IReadOnlyList<PngForm> Candidates() =>
        [
            .. Allowed()
                .Where(c => WhyNot(c.Type, c.Depth) is null)
                .Select(c => new PngForm(c.Type, c.Depth, c.Type is PngColorType.Gray or PngColorType.Rgb && !Opaque)),
        ];

    /// <summary>The first candidate.</summary>
    /// <exception cref="InvalidOperationException">No allowed form holds every pixel.</exception>
    public PngForm Choose() =>
        Candidates() is [var first, ..]
            ? first
            : throw new InvalidOperationException("No PNG form the options allow holds every pixel exactly.");

    /// <summary>Why a form cannot hold every pixel exactly, or null when it can.</summary>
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
}
