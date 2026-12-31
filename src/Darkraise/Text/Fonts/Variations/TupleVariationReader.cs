// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/gvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Variations;

// Reads a tuple variation store, the layout of each glyph's data in gvar and of cvar: variations that each apply in a
// region and hold deltas for some or all of the points. MoveNext stops at those that apply at the location.
internal ref struct TupleVariationReader
{
    private const int SharedPoints = 0x8000;
    private const int CountMask = 0x0FFF;

    private const int OwnPeak = 0x8000;
    private const int HasEnds = 0x4000;
    private const int OwnPoints = 0x2000;
    private const int PeakMask = 0x0FFF;

    private const int WordPoints = 0x80;
    private const int RunMask = 0x7F;

    private const int DeltaRunMask = 0x3F;
    private const int DeltaSizeMask = 0xC0;
    private const int ZeroDeltas = 0x80;
    private const int WordDeltas = 0x40;
    private const int LongDeltas = 0xC0;

    private const string Structure = "variation data";

    private readonly ReadOnlySpan<byte> _sharedPeaks;
    private readonly ReadOnlySpan<float> _location;
    private readonly GlyphWork _work;
    private readonly int[]? _sharedPoints;
    private FontReader _headers;
    private FontReader _bodies;
    private FontReader _deltas;
    private int[]? _points;
    private int _left;

    // `data` holds the store's header at `start`, and offsets from its own start; `sharedPeaks` holds one coordinate per axis for each shared peak.
    public TupleVariationReader(
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> sharedPeaks,
        ReadOnlySpan<float> location,
        GlyphWork work,
        int start = 0
    )
    {
        _sharedPeaks = sharedPeaks;
        _location = location;
        _work = work;
        _headers = new FontReader(data, Structure);
        _headers.Skip(start);
        int count = _headers.ReadUInt16();
        int bodies = _headers.ReadUInt16();
        _left = count & CountMask;
        _bodies = new FontReader(data, Structure);
        _bodies.Skip(bodies);
        if ((count & SharedPoints) != 0)
        {
            _sharedPoints = ReadPoints(ref _bodies);
        }
    }

    // How far the variation applies, above 0.
    public float Scale { get; private set; }

    // Whether the variation has a delta for every point, in order; Points is empty then.
    public readonly bool HoldsAllPoints => _points is null;

    // The points the deltas belong to, in ascending order. One may repeat, and one may lie past the glyph's points.
    public readonly ReadOnlySpan<int> Points => _points;

    public bool MoveNext()
    {
        while (_left > 0)
        {
            _left--;
            int length = _headers.ReadUInt16();
            int flags = _headers.ReadUInt16();
            _work.Charge(1 + _location.Length);
            Scale = ReadScale(flags);
            var body = new FontReader(_bodies.ReadBytes(length), Structure);
            if (Scale > 0)
            {
                _points = (flags & OwnPoints) != 0 ? ReadPoints(ref body) : _sharedPoints;
                _deltas = body;
                return true;
            }
        }

        return false;
    }

    // The next delta of each point; a glyph's variation holds every x, then every y.
    public void ReadDeltas(Span<float> deltas)
    {
        _work.Charge(deltas.Length);
        for (int i = 0; i < deltas.Length; )
        {
            int control = _deltas.ReadByte();
            int run = (control & DeltaRunMask) + 1;
            if (run > deltas.Length - i)
            {
                throw new MalformedFileException($"The {Structure} has more deltas than its {deltas.Length} points.");
            }

            for (int k = i; k < i + run; k++)
            {
                deltas[k] = (control & DeltaSizeMask) switch
                {
                    ZeroDeltas => 0,
                    WordDeltas => _deltas.ReadInt16(),
                    LongDeltas => _deltas.ReadInt32(),
                    _ => (sbyte)_deltas.ReadByte(),
                };
            }

            i += run;
        }
    }

    private float ReadScale(int flags)
    {
        int axes = _location.Length;
        int bytes = axes * F2Dot14.Bytes;
        FontReader peaks;
        if ((flags & OwnPeak) != 0)
        {
            peaks = new FontReader(_headers.ReadBytes(bytes), Structure);
        }
        else
        {
            peaks = new FontReader(_sharedPeaks, "shared variation peaks");
            peaks.Skip((flags & PeakMask) * bytes);
        }

        bool hasEnds = (flags & HasEnds) != 0;
        var starts = new FontReader(_headers.ReadBytes(hasEnds ? bytes : 0), Structure);
        var ends = new FontReader(_headers.ReadBytes(hasEnds ? bytes : 0), Structure);
        float scale = 1;
        for (int i = 0; i < axes; i++)
        {
            float peak = F2Dot14.Read(ref peaks);
            VariationRegion region = hasEnds
                ? new VariationRegion(F2Dot14.Read(ref starts), peak, F2Dot14.Read(ref ends))
                : VariationRegion.To(peak);
            scale *= region.ScaleAt(_location[i]);
        }

        return scale;
    }

    // Null stands for all points.
    private readonly int[]? ReadPoints(ref FontReader reader)
    {
        int count = reader.ReadByte();
        if ((count & WordPoints) != 0)
        {
            count = ((count & RunMask) << 8) | reader.ReadByte();
        }

        if (count == 0)
        {
            return null;
        }

        if (count > reader.Remaining)
        {
            throw new MalformedFileException($"The {Structure} names {count} points in {reader.Remaining} bytes.");
        }

        _work.Charge(count);
        int[] points = AllocationHook.Allocate<int>(count);
        int point = 0;
        for (int i = 0; i < points.Length; )
        {
            int control = reader.ReadByte();
            int run = (control & RunMask) + 1;
            if (run > points.Length - i)
            {
                throw new MalformedFileException($"The {Structure} names more points than its count of {count}.");
            }

            for (; run > 0; run--)
            {
                point += (control & WordPoints) != 0 ? reader.ReadUInt16() : reader.ReadByte();
                points[i++] = point;
            }
        }

        return points;
    }
}
