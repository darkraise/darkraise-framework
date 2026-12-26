using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>One of the main colours of a figure in a picture.</summary>
/// <param name="Colour">The mean of the pixels that count to it.</param>
/// <param name="Share">Their share of the figure, in percent.</param>
/// <param name="FromRow">The row below which nearly all of them lie.</param>
/// <param name="ToRow">The row above which nearly all of them lie.</param>
[Experimental("DRMODEL001")]
public sealed record PictureColour(RenderColor Colour, double Share, int FromRow, int ToRow);

/// <summary>Finds the main colours of a figure.</summary>
[Experimental("DRMODEL001")]
internal static class PictureColours
{
    private const int Most = 8;
    private const int Bits = 4;
    private const int Cells = 1 << (3 * Bits);

    // Colours this near to each other (sum of the squares over the channels) are one, lit differently.
    private const double Near = 26 * 26;

    public static IReadOnlyList<PictureColour> Of(ReferenceView view, CancellationToken cancellationToken)
    {
        ReadOnlySpan<byte> pixels = view.Pixels;
        byte[] figure = view.Figure.Cells;
        var count = new long[Cells];
        var sums = new long[Cells * 3];
        for (int i = 0; i < figure.Length; i++)
        {
            if (figure[i] == 0)
                continue;
            int cell = CellOf(pixels, i);
            count[cell]++;
            for (int c = 0; c < 3; c++)
                sums[(cell * 3) + c] += pixels[(i * 4) + c];
        }

        cancellationToken.ThrowIfCancellationRequested();
        int[] order =
        [
            .. Enumerable
                .Range(0, Cells)
                .Where(cell => count[cell] > 0)
                .OrderByDescending(cell => count[cell])
                .ThenBy(cell => cell),
        ];
        var groupOf = new int[Cells];
        var groups = new List<(double[] Seed, long Count, long[] Sums)>();
        foreach (int cell in order)
        {
            double[] mean = [.. Enumerable.Range(0, 3).Select(c => (double)sums[(cell * 3) + c] / count[cell])];
            int group = groups.FindIndex(g => Enumerable.Range(0, 3).Sum(c => Math.Pow(g.Seed[c] - mean[c], 2)) < Near);
            if (group < 0)
            {
                group = groups.Count;
                groups.Add((mean, 0, new long[3]));
            }

            groupOf[cell] = group;
            (double[] seed, long total, long[] all) = groups[group];
            for (int c = 0; c < 3; c++)
                all[c] += sums[(cell * 3) + c];
            groups[group] = (seed, total + count[cell], all);
        }

        long figurePixels = groups.Sum(group => group.Count);
        int[] main = [.. Enumerable.Range(0, groups.Count).OrderByDescending(g => groups[g].Count).ThenBy(g => g).Take(Most)];
        var rows = new long[main.Length, view.Height];
        for (int i = 0; i < figure.Length; i++)
        {
            int place = figure[i] == 0 ? -1 : main.IndexOf(groupOf[CellOf(pixels, i)]);
            if (place >= 0)
                rows[place, i / view.Width]++;
        }

        return
        [
            .. main.Select(
                (group, place) =>
                    new PictureColour(
                        new RenderColor(Mean(group, 0), Mean(group, 1), Mean(group, 2), 255),
                        100.0 * groups[group].Count / figurePixels,
                        RowAt(place, groups[group].Count * 0.05),
                        RowAt(place, groups[group].Count * 0.95)
                    )
            ),
        ];

        byte Mean(int group, int channel) => (byte)Math.Round((double)groups[group].Sums[channel] / groups[group].Count);

        int RowAt(int place, double wanted)
        {
            long seen = 0;
            for (int y = 0; y < view.Height; y++)
            {
                seen += rows[place, y];
                if (seen >= wanted)
                    return y;
            }

            return view.Height - 1;
        }
    }

    private static int CellOf(ReadOnlySpan<byte> pixels, int pixel)
    {
        int at = pixel * 4;
        return ((pixels[at] >> (8 - Bits)) << (2 * Bits))
            | ((pixels[at + 1] >> (8 - Bits)) << Bits)
            | (pixels[at + 2] >> (8 - Bits));
    }
}
