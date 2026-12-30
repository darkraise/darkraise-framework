using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;

// Runs the SAO search over the CTUs of a trace, and what a decoder makes of its result.
internal static class HevcSaoReplay
{
    // Gives the search each CTU as Kvazaar's CTU search left it, and compares what it leaves with Kvazaar's.
    internal static void Check(HevcEncoderPicture picture, IReadOnlyList<HevcCtuRecord> records)
    {
        var search = new HevcSaoSearch(picture);
        var ctu = new HevcCtu();
        foreach (HevcCtuRecord record in records)
        {
            string at = $"CTU ({record.X}, {record.Y})";
            for (int i = 0; i < record.Cells.Length; i++)
                picture.CellAt(record.X + (i % (record.Width / 4) * 4), record.Y + (i / (record.Width / 4) * 4)) = record.Cells[
                    i
                ];
            for (int c = 0; c < record.Unfiltered.Length; c++)
                ForEachRow(
                    picture,
                    record,
                    c,
                    (row, start, width) => row.CopyTo(picture.Unfiltered[c], start),
                    record.Unfiltered
                );
            (ctu.X, ctu.Y) = (record.X, record.Y);

            search.Search(ctu, record.Contexts);

            for (int c = 0; c < record.Deblocked.Length; c++)
            {
                ForEachRow(
                    picture,
                    record,
                    c,
                    (row, start, width) =>
                        Assert.True(
                            row.AsSpan().SequenceEqual(picture.Deblocked[c].AsSpan(start, width)),
                            $"Component {c} of {at} is deblocked otherwise at sample {start}."
                        ),
                    record.Deblocked
                );
            }

            Assert.Equal((at, Text(record.Sao)), (at, Text(ctu.Sao)));
            Assert.Equal((at, record.MergeLeft, record.MergeUp), (at, ctu.MergeLeft, ctu.MergeUp));
            int index = 3 * ((record.Y / 64 * picture.WidthInCtus) + (record.X / 64));
            Assert.Equal((at, Text(record.Sao)), (at, Text(picture.Sao.AsSpan(index, 3))));
        }
    }

    // 8.7.3 over a finished picture of one slice: each plane with its SAO applied.
    internal static (ushort[] Samples, int Stride)[] Reconstruct(HevcEncoderPicture picture)
    {
        int maximum = (1 << picture.Settings.BitDepth) - 1;
        var planes = new (ushort[], int)[picture.Deblocked.Length];
        for (int c = 0; c < planes.Length; c++)
        {
            ushort[] from = picture.Deblocked[c];
            ushort[] to = [.. from];
            int shift = c == 0 ? 0 : 1;
            int width = picture.Width >> shift;
            int height = picture.Height >> shift;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int ctu = (y >> (6 - shift)) * picture.WidthInCtus + (x >> (6 - shift));
                    int offset = Offset(picture.Sao[(3 * ctu) + c], from, width, height, x, y, picture.Settings.BitDepth);
                    to[(y * width) + x] = (ushort)Math.Clamp(from[(y * width) + x] + offset, 0, maximum);
                }
            }

            planes[c] = (to, width);
        }

        return planes;
    }

    private static int Offset(HevcSaoParameters p, ushort[] samples, int width, int height, int x, int y, int bitDepth)
    {
        int[] offsets = [p.Offset0, p.Offset1, p.Offset2, p.Offset3];
        int sample = samples[(y * width) + x];
        if (p.Type == HevcSaoParameters.Band)
        {
            int band = (sample >> (bitDepth - 5)) - p.BandPosition;
            return band is >= 0 and < 4 ? offsets[band] : 0;
        }

        (int dx, int dy) = p.EdgeClass switch
        {
            0 => (1, 0),
            1 => (0, 1),
            2 => (1, 1),
            _ => (-1, 1),
        };
        bool isInside = x - Math.Abs(dx) >= 0 && x + Math.Abs(dx) < width && y - dy >= 0 && y + dy < height;
        if (p.Type != HevcSaoParameters.Edge || !isInside)
            return 0;
        int before = samples[((y - dy) * width) + x - dx];
        int after = samples[((y + dy) * width) + x + dx];
        return (Math.Sign(sample - before) + Math.Sign(sample - after)) switch
        {
            -2 => offsets[0],
            -1 => offsets[1],
            1 => offsets[2],
            2 => offsets[3],
            _ => 0,
        };
    }

    private static string Text(ReadOnlySpan<HevcSaoParameters> parameters)
    {
        var lines = new List<string>();
        foreach (HevcSaoParameters p in parameters)
            lines.Add($"{p.Type} {p.EdgeClass} {p.BandPosition} {p.Offset0},{p.Offset1},{p.Offset2},{p.Offset3}");
        return string.Join("; ", lines);
    }

    private static void ForEachRow(
        HevcEncoderPicture picture,
        HevcCtuRecord record,
        int component,
        Action<ushort[], int, int> visit,
        ushort[][] blocks
    )
    {
        int shift = component == 0 ? 0 : 1;
        int width = record.Width >> shift;
        int stride = picture.Width >> shift;
        for (int y = 0; y < record.Height >> shift; y++)
        {
            int start = (((record.Y >> shift) + y) * stride) + (record.X >> shift);
            visit(blocks[component][(y * width)..((y + 1) * width)], start, width);
        }
    }
}
