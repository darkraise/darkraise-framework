// Origin: https://github.com/googlefonts/fontations/tree/main/skrifa/src/color
// Version: skrifa 0.50.0 with read-fonts 0.47.0, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Color;

// Reads a face's colour glyphs at one location of its axes.
internal sealed class ColorGlyphReader
{
    private const string Structure = "COLR paint";
    private const int MaxDepth = 64;

    // Flags in Noto Color Emoji take about 6,700. A gradient's stops count too, StopsPerNode for one.
    private const int MaxNodes = 16_384;
    private const int StopsPerNode = 64;
    private const uint NoVariation = 0xFFFF_FFFF;

    private readonly ColrTable _table;
    private readonly float[] _scales;

    public ColorGlyphReader(ColrTable table, ReadOnlySpan<float> location)
    {
        _table = table;
        _scales = location.ContainsAnyExcept(0f) ? table.Variations?.GetScales(location) ?? [] : [];
    }

    // The box a glyph is drawn in, when the font says it.
    public FontBounds? FindClip(int glyphId)
    {
        if (_table.FindPaint(glyphId) is null || _table.FindClip(glyphId) is not { } at)
        {
            return null;
        }

        var reader = new FontReader(_table.Data[at..], Structure);
        bool varies = reader.ReadByte() == 2;
        float left = reader.ReadInt16(),
            bottom = reader.ReadInt16(),
            right = reader.ReadInt16(),
            top = reader.ReadInt16();
        if (varies)
        {
            var deltas = new Deltas(this, reader.ReadUInt32());
            left += deltas.Next();
            bottom += deltas.Next();
            right += deltas.Next();
            top += deltas.Next();
        }

        return new FontBounds(left, bottom, right, top);
    }

    public bool Has(int glyphId) => _table.FindPaint(glyphId) is not null || _table.FindLayers(glyphId) is not null;

    // False for a glyph without colours. The sink is told of a damaged glyph up to the damage.
    public bool Send(int glyphId, IColorGlyphSink sink, CancellationToken cancellationToken)
    {
        if (_table.FindPaint(glyphId) is { } paint)
        {
            var walk = new Walk(sink, cancellationToken);
            SendPaint(paint, walk, 0);
            return true;
        }

        if (_table.FindLayers(glyphId) is not { } layers)
        {
            return false;
        }

        for (int i = 0; i < layers.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (ushort layer, int entry) = _table.GetLayer(layers.First + i);
            sink.Fill(layer, Identity, new SolidFill(new PaletteColor(entry, 1)));
        }

        return true;
    }

    private static FontMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    private void SendPaint(int at, Walk walk, int depth)
    {
        walk.Count(1);
        // The depth ends a graph that comes back to itself as well.
        if (depth >= MaxDepth)
        {
            throw new MalformedFileException($"A colour glyph's paints are nested deeper than {MaxDepth}.");
        }

        IColorGlyphSink sink = walk.Sink;
        var reader = new FontReader(_table.Data[at..], Structure);
        int format = reader.ReadByte();
        switch (format)
        {
            case 1:
                int count = reader.ReadByte();
                uint first = reader.ReadUInt32();
                for (int i = 0; i < count; i++)
                {
                    SendPaint(_table.GetPaintLayer((long)first + i), walk, depth + 1);
                }

                break;
            case >= 2 and <= 9:
                sink.Fill(ReadFill(at, format, walk));
                break;
            case 10:
                int inside = Child(at, ref reader);
                ushort outline = reader.ReadUInt16();
                SendGlyph(outline, inside, walk, depth);
                break;
            case 11:
                ushort other = reader.ReadUInt16();
                int root =
                    _table.FindPaint(other)
                    ?? throw new MalformedFileException($"A colour glyph is made of glyph {other}, which has no colours.");
                FontBounds? box = FindClip(other);
                if (box is { } clip)
                {
                    sink.PushClip(clip);
                }

                SendPaint(root, walk, depth + 1);
                if (box is not null)
                {
                    sink.PopClip();
                }

                break;
            case >= 12 and <= 31:
                FontMatrix matrix = ReadTransform(at, format, out int moved);
                sink.PushTransform(matrix);
                SendPaint(moved, walk, depth + 1);
                sink.PopTransform();
                break;
            case 32:
                int source = Child(at, ref reader);
                int mode = reader.ReadByte();
                int backdrop = Child(at, ref reader);
                if (mode > (int)ColorCompositeMode.Luminosity)
                {
                    throw new MalformedFileException($"A colour glyph names the composite mode {mode}.");
                }

                sink.PushLayer(ColorCompositeMode.SourceOver);
                SendPaint(backdrop, walk, depth + 1);
                sink.PushLayer((ColorCompositeMode)mode);
                SendPaint(source, walk, depth + 1);
                sink.PopLayer((ColorCompositeMode)mode);
                sink.PopLayer(ColorCompositeMode.SourceOver);
                break;
            default:
                throw new MalformedFileException($"A colour glyph's paint has the format {format}.");
        }
    }

    // An outline filled with one paint needs no clip.
    private void SendGlyph(ushort glyphId, int paint, Walk walk, int depth)
    {
        FontMatrix matrix = Identity;
        int at = paint;
        for (int below = depth + 1; below < MaxDepth; below++)
        {
            int format = _table.Data[at..] is [var value, ..] ? value : 0;
            if (format is >= 2 and <= 9)
            {
                walk.Count(1);
                walk.Sink.Fill(glyphId, matrix, ReadFill(at, format, walk));
                return;
            }

            if (format is not (>= 12 and <= 31))
            {
                break;
            }

            walk.Count(1);
            matrix = ReadTransform(at, format, out at).Then(matrix);
        }

        walk.Sink.PushClip(glyphId);
        SendPaint(paint, walk, depth + 1);
        walk.Sink.PopClip();
    }

    private ColorFill ReadFill(int at, int format, Walk walk)
    {
        var reader = new FontReader(_table.Data[at..], Structure);
        reader.Skip(1);
        bool varies = format % 2 == 1;
        if (format is 2 or 3)
        {
            int entry = reader.ReadUInt16();
            float alpha = F2Dot14(ref reader);
            if (varies)
            {
                alpha += new Deltas(this, reader.ReadUInt32()).NextF2Dot14();
            }

            return new SolidFill(new PaletteColor(entry, Math.Clamp(alpha, 0, 1)));
        }

        ColorLine line = ReadLine(Child(at, ref reader), varies, walk);
        Span<float> values = stackalloc float[6];
        values = values[..(format is 8 or 9 ? 4 : 6)];
        bool sweeps = values.Length == 4;
        for (int i = 0; i < values.Length; i++)
        {
            values[i] =
                sweeps && i >= 2 ? F2Dot14(ref reader)
                : format is 6 or 7 && i is 2 or 5 ? reader.ReadUInt16()
                : reader.ReadInt16();
        }

        if (varies)
        {
            var deltas = new Deltas(this, reader.ReadUInt32());
            for (int i = 0; i < values.Length; i++)
            {
                values[i] += sweeps && i >= 2 ? deltas.NextF2Dot14() : deltas.Next();
            }
        }

        var start = new Vector2(values[0], values[1]);
        return format switch
        {
            4 or 5 => new LinearFill(start, new Vector2(values[2], values[3]), new Vector2(values[4], values[5]), line),
            6 or 7 => new RadialFill(
                start,
                Math.Max(values[2], 0),
                new Vector2(values[3], values[4]),
                Math.Max(values[5], 0),
                line
            ),
            // OpenType 1.9.1 starts the angles half a turn on, so that a whole turn can be written.
            _ => new SweepFill(start, values[2] + 1, values[3] + 1, line),
        };
    }

    private ColorLine ReadLine(int at, bool varies, Walk walk)
    {
        var reader = new FontReader(_table.Data[at..], "COLR colour line");
        int extend = reader.ReadByte();
        int count = reader.ReadUInt16();
        if (reader.Remaining / (varies ? 10 : 6) < count)
        {
            throw new MalformedFileException($"A colour line declares {count} stops and ends before them.");
        }

        walk.Count(count / StopsPerNode);
        var stops = new ColorStop[count];
        for (int i = 0; i < stops.Length; i++)
        {
            float offset = F2Dot14(ref reader);
            int entry = reader.ReadUInt16();
            float alpha = F2Dot14(ref reader);
            if (varies)
            {
                var deltas = new Deltas(this, reader.ReadUInt32());
                offset += deltas.NextF2Dot14();
                alpha += deltas.NextF2Dot14();
            }

            stops[i] = new ColorStop(offset, new PaletteColor(entry, Math.Clamp(alpha, 0, 1)));
        }

        return new ColorLine(
            extend is 1 or 2 ? (ColorExtend)extend : ColorExtend.Pad,
            [.. stops.OrderBy(static stop => stop.Offset)]
        );
    }

    private FontMatrix ReadTransform(int at, int format, out int child)
    {
        var reader = new FontReader(_table.Data[at..], Structure);
        reader.Skip(1);
        child = Child(at, ref reader);
        bool varies = format % 2 == 1;
        if (format is 12 or 13)
        {
            var affine = new FontReader(_table.Data[Child(at, ref reader)..], "COLR transform");
            Span<double> v = stackalloc double[6];
            foreach (ref double value in v)
            {
                value = affine.ReadInt32() / 65_536.0;
            }

            if (varies)
            {
                var steps = new Deltas(this, affine.ReadUInt32());
                foreach (ref double value in v)
                {
                    value += steps.Next() / 65_536;
                }
            }

            return new FontMatrix(v[0], v[1], v[2], v[3], v[4], v[5]);
        }

        // Translations and centres are in font units, the rest are fractions.
        int kind = format - (varies ? 1 : 0);
        int fractions = kind switch
        {
            14 => 0,
            16 or 18 or 28 or 30 => 2,
            _ => 1,
        };
        bool centred = kind is 18 or 22 or 26 or 30;
        Span<double> values = stackalloc double[4];
        values = values[..(kind == 14 ? 2 : fractions + (centred ? 2 : 0))];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i < fractions ? F2Dot14(ref reader) : reader.ReadInt16();
        }

        if (varies)
        {
            var deltas = new Deltas(this, reader.ReadUInt32());
            for (int i = 0; i < values.Length; i++)
            {
                values[i] += i < fractions ? deltas.NextF2Dot14() : deltas.Next();
            }
        }

        if (kind == 14)
        {
            return new FontMatrix(1, 0, 0, 1, values[0], values[1]);
        }

        FontMatrix matrix = kind switch
        {
            16 or 18 => new FontMatrix(values[0], 0, 0, values[1], 0, 0),
            20 or 22 => new FontMatrix(values[0], 0, 0, values[0], 0, 0),
            24 or 26 => Rotation(values[0] * Math.PI),
            _ => new FontMatrix(1, Math.Tan(values[1] * Math.PI), -Math.Tan(values[0] * Math.PI), 1, 0, 0),
        };
        if (!centred)
        {
            return matrix;
        }

        double x = values[fractions],
            y = values[fractions + 1];
        return new FontMatrix(1, 0, 0, 1, -x, -y).Then(matrix).Then(new FontMatrix(1, 0, 0, 1, x, y));
    }

    private static FontMatrix Rotation(double angle)
    {
        (double sin, double cos) = Math.SinCos(angle);
        return new FontMatrix(cos, sin, -sin, cos, 0, 0);
    }

    private int Child(int at, ref FontReader reader)
    {
        ReadOnlySpan<byte> distance = reader.ReadBytes(3);
        return _table.Locate(at, (uint)((distance[0] << 16) | (distance[1] << 8) | distance[2]));
    }

    private static float F2Dot14(ref FontReader reader) => Variations.F2Dot14.Read(ref reader);

    private float GetDelta(uint index)
    {
        if (_table.VariationRows is not { } rows)
        {
            return _table.Variations!.GetDelta((int)(index >> 16), (int)(index & 0xFFFF), _scales);
        }

        (int list, int row) = rows.Find((int)Math.Min(index, int.MaxValue));
        return _table.Variations!.GetDelta(list, row, _scales);
    }

    // The deltas of a paint's values, one after the other.
    private struct Deltas(ColorGlyphReader reader, uint first)
    {
        private uint _next = reader._scales.Length == 0 ? NoVariation : first;

        public float Next()
        {
            // The last index stands for no variation, and there is none after it.
            if (_next == NoVariation)
            {
                return 0;
            }

            return reader.GetDelta(_next++);
        }

        public float NextF2Dot14() => Next() / 16_384;
    }

    private sealed class Walk(IColorGlyphSink sink, CancellationToken cancellationToken)
    {
        private int _left = MaxNodes;

        public IColorGlyphSink Sink => sink;

        public void Count(int nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _left -= nodes;
            if (_left < 0)
            {
                throw new LimitExceededException($"A colour glyph has more than {MaxNodes} paints.");
            }
        }
    }
}
