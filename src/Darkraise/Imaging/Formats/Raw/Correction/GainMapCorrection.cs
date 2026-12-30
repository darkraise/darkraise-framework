using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>The gains of a <see cref="GainMapCorrection"/>: rows, then columns, then planes.</summary>
/// <param name="Rows">The points of a column of the map.</param>
/// <param name="Columns">The points of a row of the map.</param>
/// <param name="Planes">The planes of the map.</param>
/// <param name="SpacingV">The distance of two rows as a part of the picture's height.</param>
/// <param name="SpacingH">The distance of two columns as a part of the picture's width.</param>
/// <param name="OriginV">Where the first row lies, as a part of the picture's height.</param>
/// <param name="OriginH">Where the first column lies, as a part of the picture's width.</param>
/// <param name="Values">The gains.</param>
internal sealed record GainMap(
    int Rows,
    int Columns,
    int Planes,
    double SpacingV,
    double SpacingH,
    double OriginV,
    double OriginH,
    float[] Values
);

/// <summary>GainMap: every sample times a gain interpolated between the points of a coarse map.</summary>
internal sealed class GainMapCorrection(RawArea area, GainMap map) : AreaCorrection(area)
{
    public override long ExtraBytes(int width, int height, int channels) => (long)width * (sizeof(int) + sizeof(float));

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        RawArea.Span inside = Area.Inside(picture);
        byte[] places = CodecBuffers.Rent(inside.Columns * (sizeof(int) + sizeof(float)));
        try
        {
            Span<int> points = Points(places, inside.Columns);
            Span<float> parts = Parts(places, inside.Columns);
            for (int i = 0; i < inside.Columns; i++)
                (points[i], parts[i]) = Place(inside.Column(i), picture.Width, map.OriginH, map.SpacingH, map.Columns);

            CorrectionRows.Run(
                inside.Rows,
                context,
                line =>
                {
                    int y = inside.Row(line);
                    (int point, float part) = Place(y, picture.Height, map.OriginV, map.SpacingV, map.Rows);
                    int stride = map.Columns * map.Planes;
                    ReadOnlySpan<float> upper = map.Values.AsSpan(point * stride, stride);
                    ReadOnlySpan<float> lower = map.Values.AsSpan(Math.Min(point + 1, map.Rows - 1) * stride, stride);
                    ReadOnlySpan<int> columns = Points(places, inside.Columns);
                    ReadOnlySpan<float> across = Parts(places, inside.Columns);
                    Span<ushort> row = picture.Row(y);
                    for (int i = 0; i < columns.Length; i++)
                    {
                        int left = columns[i] * map.Planes;
                        int right = Math.Min(columns[i] + 1, map.Columns - 1) * map.Planes;
                        Span<ushort> samples = row.Slice(inside.Column(i) * picture.Channels + inside.Plane, inside.Planes);
                        for (int p = 0; p < samples.Length; p++)
                        {
                            // The map's planes are those of the picture, not of the area, as in Adobe's reader.
                            int plane = Math.Min(inside.Plane + p, map.Planes - 1);
                            float above = Mix(upper[left + plane], upper[right + plane], across[i]);
                            float below = Mix(lower[left + plane], lower[right + plane], across[i]);
                            samples[p] = CorrectionRows.Clip(samples[p] * Mix(above, below, part));
                        }
                    }
                }
            );
        }
        finally
        {
            CodecBuffers.Return(places);
        }

        return picture;
    }

    // Where the middle of a pixel lies in the map: the point before it, and how far it is on the way to the next one.
    private static (int Point, float Part) Place(int pixel, int size, double origin, double spacing, int points)
    {
        double place = points == 1 ? 0 : Math.Clamp(((pixel + 0.5) / size - origin) / spacing, 0, points - 1);
        int point = (int)place;
        return (point, (float)(place - point));
    }

    private static float Mix(float from, float to, float part) => from + (to - from) * part;

    private static Span<int> Points(byte[] places, int columns) =>
        MemoryMarshal.Cast<byte, int>(places.AsSpan(0, columns * sizeof(int)));

    private static Span<float> Parts(byte[] places, int columns) =>
        MemoryMarshal.Cast<byte, float>(places.AsSpan(columns * sizeof(int), columns * sizeof(float)));
}
