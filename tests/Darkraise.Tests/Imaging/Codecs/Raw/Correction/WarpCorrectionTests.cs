using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Codecs.Raw.Correction.CorrectionFrames;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

public class WarpCorrectionTests
{
    private const int Width = 24;
    private const int Height = 16;

    // What dng_validate gives for WarpRectilinear2 on Colors(): row 0 of red, row 7 of green and row 15 of blue.
    public static TheoryData<string, ushort[]> Radial =>
        new()
        {
            {
                "radial",
                [
                    .. (ushort[])[2668, 2668, 2971, 3916, 5335, 7171, 9459, 12201, 15401, 19061, 23185, 27777],
                    .. (ushort[])[32841, 38116, 44117, 48006, 4452, 14627, 22353, 30514, 40513, 36857, 36857, 36857],
                    .. (ushort[])[33712, 33989, 34807, 36510, 38624, 41099, 45351, 51687, 5334, 7262, 10721, 15811],
                    .. (ushort[])[21582, 27532, 33904, 40697, 48170, 5333, 14254, 23538, 32816, 30995, 30995, 30995],
                    .. (ushort[])[38349, 38349, 40116, 43432, 52582, 9868, 5623, 11569, 17207, 23313, 29613, 36632],
                    .. (ushort[])[44130, 51733, 9032, 18598, 27874, 37883, 42501, 4128, 19645, 16770, 16770, 16770],
                ]
            },
            {
                "reciprocal",
                [
                    .. (ushort[])[2668, 2850, 3605, 4773, 6286, 8229, 10564, 13175, 16259, 19883, 23749, 27988],
                    .. (ushort[])[32841, 37867, 43292, 52008, 9432, 11733, 19037, 26491, 34355, 47927, 36857, 36857],
                    .. (ushort[])[34579, 34679, 36051, 37789, 39964, 42527, 45484, 46322, 1414, 6596, 11284, 16394],
                    .. (ushort[])[21926, 27600, 33957, 40736, 49679, 8734, 12620, 20714, 29231, 38161, 31374, 31374],
                    .. (ushort[])[38349, 39472, 42435, 47521, 39836, 0, 8181, 13123, 18441, 24131, 30488, 36949],
                    .. (ushort[])[44130, 52478, 11516, 17305, 25910, 34788, 48250, 11967, 11819, 24112, 16770, 16770],
                ]
            },
            {
                "tangential and radii",
                [
                    .. (ushort[])[2668, 2668, 2953, 3885, 5288, 7171, 9459, 12306, 15528, 19213, 23365, 28199],
                    .. (ushort[])[33287, 38820, 45307, 43237, 3270, 15776, 23708, 31881, 44165, 36857, 36857, 36857],
                    .. (ushort[])[33451, 33451, 34264, 35959, 38413, 40848, 45941, 51651, 6288, 8259, 10497, 15736],
                    .. (ushort[])[21520, 27485, 34147, 41714, 45860, 4502, 14726, 24513, 33807, 30305, 30305, 30305],
                    .. (ushort[])[38349, 38349, 40039, 43528, 52435, 8511, 6055, 11768, 17435, 23575, 30190, 36949],
                    .. (ushort[])[44501, 49938, 7927, 19951, 29210, 40947, 34968, 4914, 21923, 16770, 16770, 16770],
                ]
            },
            {
                "three sets",
                [
                    .. (ushort[])[2668, 2668, 2971, 3916, 5335, 7171, 9459, 12201, 15401, 19061, 23185, 27777],
                    .. (ushort[])[32841, 38116, 44117, 48006, 4452, 14627, 22353, 30514, 40513, 36857, 36857, 36857],
                    .. (ushort[])[34284, 34284, 35596, 37330, 39486, 42064, 45064, 48486, 2330, 6596, 11284, 16394],
                    .. (ushort[])[21926, 27880, 34256, 41054, 48274, 5916, 13980, 22466, 31374, 31374, 31374, 31374],
                    .. (ushort[])[38349, 38474, 41454, 45147, 46368, 1056, 7802, 12911, 18197, 24131, 30190, 36949],
                    .. (ushort[])[44130, 52478, 10591, 17305, 26274, 35146, 47693, 8711, 15090, 26314, 16770, 16770],
                ]
            },
        };

    [Theory]
    [MemberData(nameof(Radial))]
    public void The_second_rectilinear_warp_gives_the_samples_of_dng_validate(string form, ushort[] expected)
    {
        byte[] plain = RadialSet([1, 0.03, 0.02, -0.01]);
        byte[] parameters = form switch
        {
            "radial" => [.. Numbers(1u), .. plain, .. Numbers(0.5, 0.5, 0u)],
            "reciprocal" => [.. Numbers(1u), .. plain, .. Numbers(0.5, 0.5, 1u)],
            "tangential and radii" =>
            [
                .. Numbers(1u),
                .. RadialSet([1, 0.06, 0.02], 0.004, -0.003, 0.3, 0.7),
                .. Numbers(0.4, 0.6, 0u),
            ],
            _ => [.. Numbers(3u), .. plain, .. RadialSet([1]), .. RadialSet([0.98, 0, 0.02]), .. Numbers(0.5, 0.5, 0u)],
        };

        ushort[] samples = Run(Picture(Width, Height, 3, Colors()), 3, List((14, 0, parameters)), workers: 3);

        ushort[] actual = [.. Line(samples, 0, 0), .. Line(samples, 7, 1), .. Line(samples, 15, 2)];
        Assert.Equal(expected, actual);
    }

    // Halfway between two pixels the kernel weighs them 0.59375 each and the next two -0.09375.
    [Fact]
    public void A_bright_column_seen_from_halfway_shows_the_kernel()
    {
        var samples = new ushort[32 * 8];
        Array.Fill(samples, (ushort)10000);
        for (int y = 0; y < 8; y++)
            samples[y * 32 + 9] = 42000;
        byte[] parameters = [.. Numbers(1u), .. Numbers(1 + 1 / 16.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0)];

        ushort[] warped = Run(Picture(32, 8, 1, samples), 3, List((1, 0, parameters)));

        Assert.Equal(29000, warped[2 * 32 + 8]);
        Assert.Equal((ushort)10000, warped[2 * 32 + 5]);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(14u)]
    public void A_warp_that_moves_nothing_leaves_the_edges_alone(uint opcode)
    {
        byte[] parameters =
            opcode == 1
                ? [.. Numbers(1u, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5)]
                : [.. Numbers(1u), .. RadialSet([1]), .. Numbers(0.5, 0.5, 1u)];

        Assert.Equal(Colors(), Run(Picture(Width, Height, 3, Colors()), 3, List((opcode, 0, parameters))));
    }

    // A lens correction for colour fringes leaves green where it is, and rounding must not move it.
    [Theory]
    [InlineData(301, 9)]
    [InlineData(400, 7)]
    public void A_channel_that_maps_to_itself_keeps_its_samples(int width, int height)
    {
        ushort[] samples = [.. Enumerable.Range(0, width * height * 3).Select(i => (ushort)(i * 7919 % 65536))];
        byte[] parameters =
        [
            .. Numbers(3u, 1.001, 0.01, 0.0, 0.0, 0.0, 0.0),
            .. Numbers(1.0, 0.0, 0.0, 0.0, 0.0, 0.0),
            .. Numbers(0.999, 0.01, 0.0, 0.0, 0.0, 0.0),
            .. Numbers(0.47, 0.51),
        ];

        ushort[] warped = Run(Picture(width, height, 3, samples), 3, List((1, 0, parameters)));

        for (int y = 1; y <= height - 4; y++)
        {
            for (int x = 1; x <= width - 4; x++)
                Assert.Equal(samples[(y * width + x) * 3 + 1], warped[(y * width + x) * 3 + 1]);
        }
    }

    [Theory]
    [InlineData(4, 9)]
    [InlineData(9, 4)]
    [InlineData(1, 1)]
    public void A_picture_smaller_than_the_kernel_stays_as_it_is(int width, int height)
    {
        ushort[] samples = [.. Enumerable.Range(1, width * height).Select(value => (ushort)value)];

        Assert.Equal(samples, Run(Picture(width, height, 1, samples), 3, List((1, 0, Scaled(1.2)))));
    }

    [Theory]
    [InlineData(1e300)]
    [InlineData(-1e300)]
    [InlineData(0.0)]
    public void Coefficients_that_lead_out_of_the_picture_still_give_samples_of_it(double scale)
    {
        ushort[] samples = [.. Enumerable.Repeat((ushort)777, 24 * 16)];

        Assert.All(
            Run(Picture(24, 16, 1, samples), 3, List((1, 0, Scaled(scale)), (2, 0, Fisheye(scale)), (14, 0, Reciprocal(scale)))),
            sample => Assert.Equal(777, sample)
        );
    }

    [Fact]
    public void A_warp_holds_one_more_picture_and_nothing_else()
    {
        RawPicture picture = Picture(Width, Height, 3, Colors());
        RawCorrection warp = Assert.Single(DngOpcodeList.Parse(List((1, 0, Scaled(1.02))), 3, 3));
        long asked = 0;
        AllocationHook.Requested = bytes => asked += bytes;
        try
        {
            Apply(picture, [warp], RawCorpusCase.Context()).Dispose();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(Width * Height * 3 * 2, asked);
        Assert.Equal(Width * Height * 3 * 2, warp.ExtraBytes(Width, Height, 3));
    }

    private static IEnumerable<ushort> Line(ushort[] samples, int y, int channel) =>
        Enumerable.Range(0, Width).Select(x => samples[(y * Width + x) * 3 + channel]);

    private static ushort[] Colors()
    {
        var samples = new ushort[Width * Height * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            (int c, int x, int y) = (i % 3, i / 3 % Width, i / 3 / Width);
            samples[i] = (ushort)(2000 + (x * x * 211 + y * y * 457 + x * y * c * 97 + c * 9001) % 50000);
        }

        return samples;
    }

    private static byte[] Scaled(double scale) => Numbers(1u, scale, 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5);

    private static byte[] Fisheye(double scale) => Numbers(1u, scale, 0.0, 0.0, 0.0, 0.5, 0.5);

    private static byte[] Reciprocal(double scale) => [.. Numbers(1u), .. RadialSet([scale]), .. Numbers(0.5, 0.5, 1u)];

    private static byte[] RadialSet(double[] terms, double kt0 = 0, double kt1 = 0, double least = 0, double most = 1) =>
        [
            .. terms.SelectMany(term => Numbers(term)),
            .. new byte[(15 - terms.Length) * sizeof(double)],
            .. Numbers(kt0, kt1, least, most),
        ];
}
