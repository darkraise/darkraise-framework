using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Codecs.Raw.Correction.CorrectionFrames;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

public class DngOpcodeListTests
{
    private static readonly byte[] s_halve = [.. Area(0, 0, 4, 4), .. Numbers(1u, 0.0, 0.5)];
    private static readonly byte[] s_warp = Numbers(1u, 1.1, 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5);
    private static readonly byte[] s_fisheye = Numbers(1u, 1.1, 0.0, 0.0, 0.0, 0.5, 0.5);
    private static readonly byte[] s_radial = [.. Numbers(1u, 1.1), .. new byte[16 * 8], .. Numbers(0.0, 1.0, 0.5, 0.5, 0u)];

    // One of each opcode, with one unknown.
    private static readonly byte[] s_all = List(
        (4, 0, Numbers(0u, 1u)),
        (5, 0, Numbers(1u, 1u, 1u, 2u, 2u, 1u, 1u, 3u, 3u)),
        (6, 0, Numbers(0u, 0u, 4u, 4u)),
        (7, 0, [.. Area(0, 0, 4, 4), .. Numbers(2u, (ushort)1, (ushort)2)]),
        (8, 0, s_halve),
        (9, 0, [.. Area(0, 0, 4, 4), .. Numbers(1u, 2u, 1.0, 1.0, 0.0, 0.0, 1u, 1f, 2f)]),
        (10, 0, [.. Area(0, 0, 2, 4), .. Numbers(2u, 0.1f, 0.2f)]),
        (11, 0, [.. Area(0, 0, 4, 2), .. Numbers(2u, 0.1f, 0.2f)]),
        (12, 0, [.. Area(0, 0, 2, 4), .. Numbers(2u, 0.1f, 0.2f)]),
        (13, 0, [.. Area(0, 0, 4, 2), .. Numbers(2u, 0.1f, 0.2f)]),
        (99, 1, [1, 2, 3]),
        (3, 0, Numbers(0.1, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5)),
        (1, 0, s_warp),
        (2, 0, s_fisheye),
        (14, 0, s_radial)
    );

    public static TheoryData<string, uint, byte[]> Hostile =>
        new()
        {
            { "nothing", 8, [] },
            { "too many bytes", 8, [.. s_halve, 0] },
            { "undefined coefficient", 8, [.. Area(0, 0, 4, 4), .. Numbers(1u, double.NaN, 0.5)] },
            { "infinite coefficient", 1, Numbers(1u, double.PositiveInfinity, 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5) },
            { "undefined delta", 10, [.. Area(0, 0, 1, 1), .. Numbers(1u, float.NaN)] },
            { "infinite gain", 9, [.. Area(0, 0, 4, 4), .. Numbers(1u, 1u, 1.0, 1.0, 0.0, 0.0, 1u, float.PositiveInfinity)] },
            { "degree 9", 8, [.. Area(0, 0, 4, 4), .. Numbers(9u), .. new byte[80]] },
            { "empty table", 7, [.. Area(0, 0, 4, 4), .. Numbers(0u)] },
            { "table over 16 bits", 7, [.. Area(0, 0, 4, 4), .. Numbers(65537u), .. new byte[65537 * 2]] },
            { "no rows", 8, [.. Area(4, 0, 4, 4), .. Numbers(0u, 0.5)] },
            { "columns that end before they start", 8, [.. Area(0, 4, 4, 3), .. Numbers(0u, 0.5)] },
            { "no planes", 8, [.. Area(0, 0, 4, 4, planes: 0), .. Numbers(0u, 0.5)] },
            { "row pitch 0", 8, [.. Area(0, 0, 4, 4, rowPitch: 0), .. Numbers(0u, 0.5)] },
            { "column pitch 0", 8, [.. Area(0, 0, 4, 4, columnPitch: 0), .. Numbers(0u, 0.5)] },
            { "three numbers for two rows", 12, [.. Area(0, 0, 4, 4, rowPitch: 2), .. Numbers(3u, 1f, 1f, 1f)] },
            { "two numbers for three columns", 13, [.. Area(0, 0, 4, 5, columnPitch: 2), .. Numbers(2u, 1f, 1f)] },
            { "map without points", 9, [.. Area(0, 0, 4, 4), .. Numbers(0u, 2u, 1.0, 1.0, 0.0, 0.0, 1u)] },
            { "map without spacing", 9, [.. Area(0, 0, 4, 4), .. Numbers(1u, 2u, 1.0, 0.0, 0.0, 0.0, 1u, 1f, 1f)] },
            { "map of 2^31 cells", 9, [.. Area(0, 0, 4, 4), .. Numbers(32768u, 65536u, 1.0, 1.0, 0.0, 0.0, 1u, 1f)] },
            {
                "map of 2^96 cells",
                9,
                [.. Area(0, 0, 4, 4), .. Numbers(uint.MaxValue, uint.MaxValue, 1.0, 1.0, 0.0, 0.0, uint.MaxValue)]
            },
            { "phase 4", 4, Numbers(0u, 4u) },
            { "2^32 - 1 points", 5, Numbers(0u, uint.MaxValue, 0u) },
            { "empty trim", 6, Numbers(3u, 0u, 3u, 4u) },
            { "no coefficient set", 1, Numbers(0u, 0.5, 0.5) },
            { "two sets for one channel", 2, Numbers(2u, 1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.5, 0.5) },
            { "centre outside", 3, Numbers(0.1, 0.0, 0.0, 0.0, 0.0, 0.5, 1.01) },
            { "radii that cross", 14, [.. Numbers(1u, 1.1), .. new byte[16 * 8], .. Numbers(0.6, 0.6, 0.5, 0.5, 0u)] },
            { "radius over 1", 14, [.. Numbers(1u, 1.1), .. new byte[16 * 8], .. Numbers(0.0, 1.1, 0.5, 0.5, 0u)] },
        };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Parameters_that_make_no_sense_fail_before_they_are_kept(string why, uint opcode, byte[] parameters)
    {
        Assert.NotEmpty(why);
        long asked = 0;
        AllocationHook.Requested = bytes => asked += bytes;
        try
        {
            Assert.Throws<MalformedFileException>(() => DngOpcodeList.Parse(List((opcode, 1, parameters)), 2, 1));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(asked, 0, parameters.Length);
    }

    [Fact]
    public void A_list_cut_at_any_byte_fails_with_a_format_exception()
    {
        Assert.Equal(14, DngOpcodeList.Parse(s_all, 2, 1).Count);
        for (int length = 0; length < s_all.Length; length++)
            Assert.Throws<MalformedFileException>(() => DngOpcodeList.Parse(s_all.AsSpan(0, length), 2, 1));
    }

    [Theory]
    [InlineData("opcode-bad-list", 51008, 1)]
    [InlineData("opcode-gain-map", 51009, 1)]
    [InlineData("opcode3-warp-lateral", 51022, 3)]
    public void A_list_of_the_corpus_cut_at_any_byte_fails_with_a_format_exception(string id, ushort tag, int channels)
    {
        byte[] data = RawCorpusCase.Get(id).Bytes(tag);

        for (int length = 0; length < data.Length; length++)
            Assert.Throws<MalformedFileException>(() => DngOpcodeList.Parse(data.AsSpan(0, length), 3, channels));
    }

    [Theory]
    [InlineData(99u, 0x01030000u)]
    [InlineData(0u, 0x01030000u)]
    [InlineData(8u, 0x01070200u)]
    public void An_opcode_of_the_future_is_left_out_only_when_it_is_optional(uint opcode, uint version)
    {
        byte[] list =
        [
            .. Numbers(2u, opcode, version, 1u, (uint)s_halve.Length),
            .. s_halve,
            .. Numbers(8u, 0x01070100u, 0u, (uint)s_halve.Length),
            .. s_halve,
        ];

        Assert.Single(DngOpcodeList.Parse(list, 2, 1));
        list[4 + 8 + 3] = 0;
        Assert.Throws<UnsupportedFormatException>(() => DngOpcodeList.Parse(list, 2, 1));
    }

    // The specification: the skip rule applies only to the opcode immediately following the WarpRectilinear2.
    [Fact]
    public void Only_a_warp_right_after_an_optional_second_warp_is_left_out()
    {
        Assert.Single(DngOpcodeList.Parse(List((14, 1, s_radial), (1, 0, s_warp)), 3, 1));
        Assert.Single(DngOpcodeList.Parse(List((14, 1, s_radial), (2, 1, s_fisheye)), 3, 1));
        Assert.Equal(2, DngOpcodeList.Parse(List((14, 0, s_radial), (1, 0, s_warp)), 3, 1).Count);
        Assert.Equal(2, DngOpcodeList.Parse(List((14, 1, s_radial), (8, 0, s_halve)), 3, 1).Count);
        Assert.Equal(3, DngOpcodeList.Parse(List((14, 1, s_radial), (8, 0, s_halve), (1, 0, s_warp)), 3, 1).Count);
        Assert.Equal(2, DngOpcodeList.Parse(List((14, 1, s_radial), (1, 0, s_warp), (1, 0, s_warp)), 3, 1).Count);
        Assert.Equal(3, DngOpcodeList.Parse(List((14, 1, s_radial), (14, 1, s_radial), (14, 1, s_radial)), 3, 1).Count);
    }

    [Fact]
    public void More_opcodes_or_rectangles_than_the_limit_are_refused()
    {
        (uint, uint, byte[]) opcode = (8, 0, s_halve);
        byte[] rectangles = [.. Numbers(0u, 0u, 1025u), .. new byte[1025 * 16]];

        Assert.Equal(1024, DngOpcodeList.Parse(List([.. Enumerable.Repeat(opcode, 1024)]), 2, 1).Count);
        Assert.Throws<ImageLimitExceededException>(() => DngOpcodeList.Parse(List([.. Enumerable.Repeat(opcode, 1025)]), 2, 1));
        Assert.Throws<ImageLimitExceededException>(() => DngOpcodeList.Parse(List((5, 1, rectangles)), 1, 1));
    }

    [Fact]
    public void Bad_pixels_are_refused_in_a_picture_of_three_channels() =>
        Assert.Throws<MalformedFileException>(() => DngOpcodeList.Parse(List((4, 0, Numbers(0u, 0u))), 3, 3));

    [Fact]
    public void A_skippable_preview_opcode_still_runs()
    {
        ushort[] samples = Run(Picture(4, 4, 1, new ushort[16]), 2, List((10, 2, [.. Area(0, 0, 1, 4), .. Numbers(1u, 0.04f)])));

        Assert.Equal(2621, samples[0]);
    }
}
