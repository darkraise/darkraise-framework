using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class TileSelectionTests
{
    private const int Side = 160;
    private const int Levels = 5;

    // One coefficient after the other is set in a row or a column of zeros and transformed back. Every sample that is then
    // not zero is made of it, and a decode of that sample alone must select it. The 9/7 filter reaches the fourth
    // coefficient beside the sample's own from the third level on.
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void A_decode_of_one_sample_selects_every_coefficient_it_is_made_of(bool reversible, bool across)
    {
        var area = across ? new RectI(0, 0, Side, 1) : new RectI(0, 0, 1, Side);
        var header = new CodestreamHeader(area, area, [new CodestreamComponent(1, 1, 8, false)]);
        TileLayout layout = TileLayout.Create(header, Coding(reversible), 0, encoding: false, budget: null, default);
        TileComponentLayout component = layout.Components[0];
        TileSelection[] selections =
        [
            .. Enumerable
                .Range(0, Side)
                .Select(sample => new TileSelection(header, layout, 0, At(sample), [true], transformed: false)),
        ];

        int farthest = 0;
        for (int r = 0; r <= Levels; r++)
        for (int b = 0; b < component.Resolutions[r].Bands.Count; b++)
        {
            BandLayout band = component.Resolutions[r].Bands[b];
            for (int i = 0; i < band.Area.Width * band.Area.Height; i++)
            {
                bool[] made = Reached(component, band.PlaneX + band.PlaneY + i, reversible);
                for (int sample = 0; sample < Side; sample++)
                {
                    if (!made[sample])
                        continue;
                    Assert.True(selections[sample].Includes(0, r, b, At(i)), $"sample {sample}, resolution {r}, {i}");
                    RectI own = TileLayout.BandArea(At(sample), band.Orientation, Levels - r);
                    (int from, int to) = across ? (own.X, own.Right) : (own.Y, own.Bottom);
                    farthest = Math.Max(farthest, Math.Max(from - i, i + 1 - to));
                }
            }
        }
        Assert.Equal(reversible ? 2 : 4, farthest);

        RectI At(int index) => across ? new RectI(index, 0, 1, 1) : new RectI(0, index, 1, 1);
    }

    private static bool[] Reached(TileComponentLayout component, int coefficient, bool reversible)
    {
        if (reversible)
        {
            var plane = new int[Side];
            // Large enough that no rounding hides what it adds.
            plane[coefficient] = 1 << 24;
            Wavelet.Inverse53(plane, component, Levels, default);
            return [.. plane.Select(sample => sample != 0)];
        }

        var samples = new float[Side];
        samples[coefficient] = 1;
        Wavelet.Inverse97(samples, component, Levels, default);
        return [.. samples.Select(sample => sample != 0)];
    }

    private static TileCoding Coding(bool reversible) =>
        new()
        {
            Progression = Jpeg2000Progression.LayerResolution,
            Layers = 1,
            MultiComponentTransform = false,
            Components =
            [
                new ComponentCoding
                {
                    Levels = Levels,
                    BlockWidthLog2 = 2,
                    BlockHeightLog2 = 2,
                    Style = BlockStyle.None,
                    Reversible = reversible,
                    Precincts = [.. Enumerable.Repeat((15, 15), Levels + 1)],
                    Quantization = QuantizationStyle.ScalarExpounded,
                    GuardBits = 2,
                    Steps = [.. Enumerable.Repeat(new QuantizationStep(8, 0), 3 * Levels + 1)],
                },
            ],
        };
}
