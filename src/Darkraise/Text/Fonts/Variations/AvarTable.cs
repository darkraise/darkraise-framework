// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/avar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Variations;

// How a font bends its axes: for each axis, the points of a line that gives each normalized coordinate another one.
internal sealed class AvarTable
{
    private const string Structure = "avar table";

    private readonly ReadOnlyMemory<byte> _maps;

    private AvarTable(ReadOnlyMemory<byte> maps, int axisCount, bool isPartial)
    {
        _maps = maps;
        AxisCount = axisCount;
        IsPartial = isPartial;
    }

    public int AxisCount { get; }

    // Whether the table is of version 2, whose second step, in which axes move each other, is not read.
    public bool IsPartial { get; }

    public static AvarTable Parse(ReadOnlyMemory<byte> data)
    {
        var reader = new FontReader(data.Span, Structure);
        int major = reader.ReadUInt16();
        if (major is not (1 or 2))
        {
            throw new MalformedFileException($"The avar table has the version {major}.");
        }

        reader.Skip(4);
        int axes = reader.ReadUInt16();
        ReadOnlyMemory<byte> maps = data[reader.Position..];
        for (int i = 0; i < axes; i++)
        {
            reader.Skip(4 * reader.ReadUInt16());
        }

        return new AvarTable(maps, axes, major == 2);
    }

    // The default stays the default whatever a damaged map says, so every way to ask for it gives the same instance.
    public void Map(Span<float> location)
    {
        var reader = new FontReader(_maps.Span, Structure);
        for (int i = 0; i < location.Length; i++)
        {
            float mapped = Map(location[i], ref reader);
            location[i] = location[i] == 0 ? 0 : Math.Clamp(mapped, -1, 1);
        }
    }

    // Reads the whole map, so that the reader is at the next one. Outside the points the line goes on at a slope of 1.
    private static float Map(float value, ref FontReader reader)
    {
        int count = reader.ReadUInt16();
        (float From, float To) before = default;
        float? mapped = null;
        for (int i = 0; i < count; i++)
        {
            (float From, float To) point = (F2Dot14.Read(ref reader), F2Dot14.Read(ref reader));
            if (mapped is null && value <= point.From)
            {
                mapped =
                    i == 0 || value == point.From
                        ? value - point.From + point.To
                        : before.To + ((point.To - before.To) * (value - before.From) / (point.From - before.From));
            }

            before = point;
        }

        return mapped ?? value - before.From + before.To;
    }
}
