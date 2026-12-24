using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// Component samples to pixels. The rows of the corpus are a few samples OpenJPEG decodes and the pixels its reference
// picture holds for them, in the delivered format.
public sealed class SampleMappingTests
{
    private const string Rgba8Premultiplied = "Rgb/UInt8/Premultiplied/Rgb";
    private const string Lab16 = "Lab/UInt16/None";

    // A case; its components as Dx, Dy, depth and an s for signed ones; a row of each component; the delivered format and
    // its samples, 8 or 16 bits.
    public static TheoryData<string, string, int[][], string, int[]> Rows =>
        new()
        {
            {
                "gray-1",
                "1,1,1",
                [
                    [0, 1],
                ],
                "Gray8",
                [0, 255]
            },
            {
                "gray-5",
                "1,1,5",
                [
                    [13, 12, 14, 31],
                ],
                "Gray8",
                [107, 99, 115, 255]
            },
            {
                "gray-12",
                "1,1,12",
                [
                    [2213, 2248, 2353, 2405],
                ],
                "Gray16",
                [35416, 35976, 37657, 38489]
            },
            {
                "jp2-gray-alpha-16",
                "1,1,16 1,1,16",
                [
                    [55350, 60977],
                    [18762, 18241],
                ],
                "GrayAlpha16",
                [55350, 18762, 60977, 18241]
            },
            {
                "depth-mixed-signed",
                "1,1,8 1,1,8,s 1,1,6,s",
                [
                    [109, 112, 115],
                    [16, 26, 33],
                    [31, 31, 31],
                ],
                "Rgb8",
                [109, 144, 255, 112, 154, 255, 115, 161, 255]
            },
            {
                "jp2-rgba-alpha-first",
                "1,1,8 1,1,8 1,1,8 1,1,8",
                [
                    [166, 174],
                    [159, 169],
                    [205, 219],
                    [94, 98],
                ],
                "Rgba8",
                [159, 205, 94, 166, 169, 219, 98, 174]
            },
            {
                "jp2-rgba-premultiplied",
                "1,1,8 1,1,8 1,1,8 1,1,8",
                [
                    [124, 125],
                    [166, 174],
                    [159, 169],
                    [205, 219],
                ],
                Rgba8Premultiplied,
                [124, 166, 159, 205, 125, 174, 169, 219]
            },
            {
                "jp2-bgr-order",
                "1,1,8 1,1,8 1,1,8",
                [
                    [159, 169],
                    [205, 219],
                    [94, 98],
                ],
                "Rgb8",
                [94, 205, 159, 98, 219, 169]
            },
            {
                "jp2-rgb-extra-unlabelled",
                "1,1,8 1,1,8 1,1,8 1,1,8",
                [
                    [205, 219],
                    [94, 98],
                    [108, 113],
                    [152, 151],
                ],
                "Rgb8",
                [205, 94, 108, 219, 98, 113]
            },
            {
                "jp2-cmyk",
                "1,1,8 1,1,8 1,1,8 1,1,8",
                [
                    [197, 206],
                    [200, 196],
                    [89, 87],
                    [139, 139],
                ],
                "Cmyk8",
                [197, 200, 89, 139, 206, 196, 87, 139]
            },
            {
                "jp2-sycc-420",
                "1,1,8 2,1,8 2,1,8",
                [
                    [88, 97, 102, 104, 98, 106],
                    [46, 52, 61],
                    [84, 84, 92],
                ],
                "Rgb8",
                [27, 147, 0, 36, 156, 0, 41, 159, 0, 43, 161, 0, 48, 146, 0, 56, 154, 0]
            },
            {
                "jp2-sycc-444-12",
                "1,1,12 1,1,12 1,1,12",
                [
                    [1734, 1983],
                    [2439, 2596],
                    [3164, 3537],
                ],
                "Rgb16",
                [52780, 12851, 38825, 65135, 11715, 47275]
            },
            {
                "jp2-esycc",
                "1,1,8 1,1,8 1,1,8",
                [
                    [152, 151, 162],
                    [197, 206, 220],
                    [200, 196, 218],
                ],
                "Rgb8",
                [253, 77, 255, 246, 76, 255, 255, 66, 255]
            },
            {
                "jp2-lab",
                "1,1,8 1,1,8 1,1,8",
                [
                    [89, 87, 94],
                    [139, 139, 140],
                    [130, 144, 151],
                ],
                Lab16,
                [22873, 34781, 39749, 22359, 34781, 42571, 24158, 34952, 43982]
            },
            {
                "jp2-lab-12-ranges",
                "1,1,12 1,1,12 1,1,12",
                [
                    [2225, 2229],
                    [2080, 2318],
                    [2810, 2988],
                ],
                Lab16,
                [35608, 33298, 43176, 35672, 36285, 45187]
            },
            {
                "jp2-palette-4",
                "1,1,4",
                [
                    [7, 8],
                ],
                "Rgb8",
                [65, 72, 59, 78, 72, 73]
            },
            {
                "jp2-palette-12",
                "1,1,8",
                [
                    [165, 173],
                ],
                "Rgb16",
                [51180, 53564, 54284, 5921, 6353, 7906]
            },
            {
                "jp2-palette-rgba",
                "1,1,8",
                [
                    [168, 177],
                ],
                "Rgba8",
                [234, 120, 239, 121, 31, 66, 28, 67]
            },
            {
                "grid-mixed",
                "2,2,8 3,1,8 1,4,8 1,1,8",
                [
                    [89, 95],
                    [88, 107],
                    [65, 60, 69, 67],
                    [123, 127, 124, 134],
                ],
                "Rgb8",
                [89, 88, 65, 89, 88, 60, 95, 88, 69, 95, 107, 67]
            },
        };

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_of_the_corpus_becomes_its_references_pixels(
        string id,
        string shapes,
        int[][] planes,
        string format,
        int[] expected
    )
    {
        string extension = id.StartsWith("jp2-", StringComparison.Ordinal) ? "jp2" : "j2k";
        Jp2File file = Jp2Boxes.Read(
            ByteSource.FromMemory(Jpeg2000Assets.Bytes($"jpeg2000/cases/{id}.{extension}")),
            DecodeLimits.Default,
            [],
            CancellationToken.None
        );
        CodestreamComponent[] components =
        [
            .. shapes
                .Split(' ')
                .Select(shape => shape.Split(','))
                .Select(shape => new CodestreamComponent(Number(shape[0]), Number(shape[1]), Number(shape[2]), shape.Length > 3)),
        ];
        var warnings = new List<DecodeWarning>();
        int width = expected.Length / Channels(format);
        CodestreamHeader header = Header(new RectI(0, 0, width, 1), components);
        SampleMapping mapping = SampleMapping.Create(header, file, warnings);

        Assert.Equal(format, mapping.Format.ToString());
        Assert.Empty(warnings);
        ComponentBand[] bands = [.. mapping.Components.Select(c => new ComponentBand(planes[c], 0, 0, planes[c].Length, 1))];
        Assert.Equal(expected, Map(mapping, bands, header, file, 0, 0, width));

        static int Channels(string format) =>
            format.Contains("Alpha", StringComparison.Ordinal) ? 2
            : format.StartsWith("Gray", StringComparison.Ordinal) ? 1
            : format.StartsWith("Rgba", StringComparison.Ordinal) || format is "Cmyk8" or Rgba8Premultiplied ? 4
            : 3;
    }

    // Sizes OpenJPEG gives the corpus cases tiles-offset-subsampled, ycc-420-tiles-36, grid-3x2 and grid-mixed.
    [Theory]
    [InlineData(11, 9, 88, 68, "1,1 2,2 2,2", 0, 77, 59)]
    [InlineData(11, 9, 88, 68, "1,1 2,2 2,2", 1, 38, 29)]
    [InlineData(11, 9, 88, 68, "1,1 2,2 2,2", 2, 19, 14)]
    [InlineData(0, 0, 81, 75, "1,1 2,2 2,2", 2, 21, 19)]
    [InlineData(0, 0, 120, 80, "3,2 3,2 3,2", 0, 40, 40)]
    [InlineData(0, 0, 60, 48, "2,2 3,1 1,4", 0, 60, 48)]
    public void The_finest_component_gives_the_pictures_size(
        int left,
        int top,
        int right,
        int bottom,
        string steps,
        int reduction,
        int width,
        int height
    )
    {
        CodestreamHeader header = Header(new RectI(left, top, right - left, bottom - top), Steps(steps));
        SampleMapping mapping = SampleMapping.Create(header, Boxes(), []);

        Assert.Equal(new SizeI(width, height), mapping.ReducedSize(header, reduction));
        if (reduction == 0)
            Assert.Equal(new SizeI(width, height), mapping.Size);
    }

    // An area in pixels, and the grid area whose components hold every sample it takes: a coarse sample above and left of
    // an odd pixel; the first coarse sample, when it lies right of and below the first pixel; steps of 3 and 2.
    [Theory]
    [InlineData(0, 0, 63, 49, "1,1 2,2 2,2", 21, 5, 1, 1, 20, 4, 2, 2)]
    [InlineData(0, 0, 63, 49, "1,1 2,2 2,2", 20, 4, 4, 3, 20, 4, 4, 3)]
    [InlineData(1, 1, 63, 49, "1,1 2,2 2,2", 0, 0, 1, 1, 1, 1, 2, 2)]
    [InlineData(13, 7, 90, 66, "1,1 1,1 1,1", 4, 5, 10, 20, 17, 12, 10, 20)]
    [InlineData(0, 0, 60, 48, "2,2 3,1 1,4", 7, 7, 2, 2, 6, 4, 3, 5)]
    [InlineData(0, 0, 60, 48, "4,4 6,4 4,4", 5, 1, 1, 1, 18, 4, 3, 1)]
    public void An_area_reaches_down_to_the_coarse_samples_it_takes(
        int left,
        int top,
        int right,
        int bottom,
        string steps,
        int x,
        int y,
        int width,
        int height,
        int gridX,
        int gridY,
        int gridWidth,
        int gridHeight
    )
    {
        CodestreamHeader header = Header(new RectI(left, top, right - left, bottom - top), Steps(steps));
        SampleMapping mapping = SampleMapping.Create(header, Boxes(), []);

        Assert.Equal(new RectI(gridX, gridY, gridWidth, gridHeight), mapping.GridArea(header, new RectI(x, y, width, height)));
    }

    [Fact]
    public void A_picture_is_cut_and_reduced_on_its_own_coordinates()
    {
        // Halved once, 5 to 13 becomes 3 to 7 and the coarse component's 3 to 7 becomes 2 to 4: pixels 3, 4, 5, 6 take
        // the coarse samples 1 (held to 2), 2, 2 and 3.
        CodestreamHeader header = Header(new RectI(5, 5, 8, 8), Steps("1,1 2,2 1,1"));
        Jp2File file = Boxes(Jp2ColourSpace.Srgb);
        SampleMapping mapping = SampleMapping.Create(header, file, []);
        int[] fine = [.. Enumerable.Range(0, 16)];
        ComponentBand[] bands = [new(fine, 3, 3, 4, 4), new([70, 71, 72, 73], 2, 2, 2, 2), new(fine, 3, 3, 4, 4)];

        Assert.Equal([0, 70, 0, 1, 70, 1, 2, 70, 2, 3, 71, 3], Map(mapping, bands, header, file, 0, 0, 4, 1));
        Assert.Equal([14, 72, 14, 15, 73, 15], Map(mapping, bands, header, file, 2, 3, 2, 1));
    }

    [Fact]
    public void A_wide_row_is_mapped_whole()
    {
        CodestreamHeader header = Header(new RectI(0, 0, 1000, 2), Steps("1,1 3,2 1,1", 16));
        Jp2File file = Boxes(Jp2ColourSpace.Srgb);
        SampleMapping mapping = SampleMapping.Create(header, file, []);
        int[] fine = [.. Enumerable.Range(0, 2000)],
            coarse = [.. Enumerable.Range(5000, 334)];

        int[] pixels = Map(
            mapping,
            [new(fine, 0, 0, 1000, 2), new(coarse, 0, 0, 334, 1), new(fine, 0, 0, 1000, 2)],
            header,
            file,
            7,
            1,
            990
        );

        for (int x = 0; x < 990; x++)
            Assert.Equal((1007 + x, 5000 + (7 + x) / 3, 1007 + x), (pixels[3 * x], pixels[3 * x + 1], pixels[3 * x + 2]));
    }

    [Fact]
    public void A_component_without_a_sample_in_the_band_does_not_fail()
    {
        CodestreamHeader header = Header(new RectI(1, 1, 1, 1), Steps("1,1 2,2 1,1"));
        Jp2File file = Boxes(Jp2ColourSpace.Srgb);
        SampleMapping mapping = SampleMapping.Create(header, file, []);

        Assert.Equal(
            [9, 0, 7],
            Map(mapping, [new([9], 1, 1, 1, 1), new([], 1, 1, 0, 0), new([7], 1, 1, 1, 1)], header, file, 0, 0, 1)
        );
        Assert.Equal(
            [9, 5, 7],
            Map(mapping, [new([9], 1, 1, 1, 1), new([5], 4, 4, 1, 1), new([7], 1, 1, 1, 1)], header, file, 0, 0, 1)
        );
    }

    [Theory]
    [InlineData(17, false, 0, 131071, 65536, 0, 65535, 32768)]
    [InlineData(31, false, 0, int.MaxValue, 1 << 30, 0, 65535, 32768)]
    [InlineData(31, true, -(1 << 30), (1 << 30) - 1, 0, 0, 65535, 32768)]
    [InlineData(1, true, -1, 0, 0, 0, 255, 255)]
    public void Every_depth_covers_the_delivered_range(
        int precision,
        bool isSigned,
        int least,
        int most,
        int middle,
        int first,
        int second,
        int third
    )
    {
        CodestreamHeader header = Header(new RectI(0, 0, 3, 1), [new CodestreamComponent(1, 1, precision, isSigned)]);
        SampleMapping mapping = SampleMapping.Create(header, Boxes(), []);

        Assert.Equal([first, second, third], Map(mapping, [new([least, most, middle], 0, 0, 3, 1)], header, Boxes(), 0, 0, 3));
    }

    [Theory]
    [InlineData("1,1 2,2 2,2", "Unspecified", true)]
    [InlineData("1,1 1,2 1,2", "Unspecified", true)]
    [InlineData("1,1 1,1 1,1", "Unspecified", false)]
    [InlineData("1,1 2,2 2,2 1,1", "Unspecified", false)]
    [InlineData("1,1 2,2 2,2", "Srgb", false)]
    [InlineData("1,1 1,1 1,1", "Sycc", true)]
    public void Only_an_unnamed_picture_is_taken_for_ycbcr_by_its_layout(string steps, string space, bool converted)
    {
        CodestreamHeader header = Header(new RectI(0, 0, 1, 1), Steps(steps));
        Jp2File file = Boxes(Enum.Parse<Jp2ColourSpace>(space));
        SampleMapping mapping = SampleMapping.Create(header, file, []);
        ComponentBand[] bands = [new([100], 0, 0, 1, 1), new([128], 0, 0, 1, 1), new([228], 0, 0, 1, 1)];

        // 100 + 140 and 100 - 71 with 1.402 and 0.714 times the red difference of 100.
        Assert.Equal(converted ? [240, 29, 100] : [100, 128, 228], Map(mapping, bands, header, file, 0, 0, 1));
    }

    [Theory]
    [InlineData(8, 7, 8)]
    [InlineData(8, 8, 9)]
    [InlineData(17, 17, 17)]
    public void Ycbcr_of_unequal_or_deep_components_is_unsupported(int first, int second, int third)
    {
        CodestreamHeader header = Header(
            new RectI(0, 0, 1, 1),
            [new(1, 1, first, false), new(1, 1, second, false), new(1, 1, third, false)]
        );

        Assert.Throws<UnsupportedFormatException>(() => SampleMapping.Create(header, Boxes(Jp2ColourSpace.Sycc), []));
        Assert.Equal(ColorModel.Rgb, SampleMapping.Create(header, Boxes(Jp2ColourSpace.Srgb), []).Format.ColorModel);
    }

    [Theory]
    [InlineData(1, 0, 1, 1, "3,1")]
    // Together the steps give pixels, but no component has a sample.
    [InlineData(1, 1, 61, 47, "1,255 255,1 255,255")]
    // The first component has the sample at 3, but no pixel of the second's step of 2 lies there.
    [InlineData(3, 0, 1, 1, "3,1 2,1 2,1")]
    public void A_picture_between_the_samples_of_its_components_is_malformed(int x, int y, int width, int height, string steps)
    {
        CodestreamHeader header = Header(new RectI(x, y, width, height), Steps(steps));
        Assert.Throws<MalformedFileException>(() => SampleMapping.Create(header, Boxes(), []));
    }

    [Theory]
    [InlineData("RGB ", 128, 3, true)]
    [InlineData("RGB ", 127, 3, false)]
    [InlineData("RGB ", 0, 3, false)]
    [InlineData("GRAY", 128, 1, true)]
    [InlineData("RGB ", 128, 1, false)]
    [InlineData("CMYK", 128, 3, false)]
    [InlineData("Lab ", 128, 3, false)]
    public void Only_a_profile_of_the_delivered_colours_is_reported(string space, int length, int components, bool kept)
    {
        byte[] profile = new byte[length];
        if (length > 20)
            for (int i = 0; i < 4; i++)
                profile[16 + i] = (byte)space[i];
        CodestreamHeader header = Header(new RectI(0, 0, 1, 1), Steps(string.Join(' ', Enumerable.Repeat("1,1", components))));
        var warnings = new List<DecodeWarning>();
        SampleMapping mapping = SampleMapping.Create(
            header,
            Boxes() with
            {
                Colour = new(Jp2ColourSpace.Icc, profile),
            },
            warnings
        );

        Assert.Same(kept ? profile : null, mapping.Profile);
        Assert.Equal(kept ? [] : ["jpeg2000.profile-ignored"], warnings.Select(warning => warning.Code));
    }

    [Theory]
    [InlineData("3:Opacity:0", "Rgba8", false)] // alpha alone: the others are colours in order
    [InlineData("0:Colour:1 1:Colour:2 2:Colour:3 3:Unspecified:65535", "Rgb8", false)]
    [InlineData("4:Opacity:0", "Rgb8", true)] // no such channel
    [InlineData("0:Colour:5", "Rgb8", true)] // no such colour
    [InlineData("0:Opacity:0 1:Opacity:0 2:Opacity:0 3:Opacity:0", "Rgb8", true)] // no colour
    [InlineData("0:Opacity:0 1:Opacity:0", "GrayAlpha8", false)]
    public void Channel_definitions_name_the_colours_and_alpha(string definitions, string format, bool dropped)
    {
        Jp2File file = Boxes(Jp2ColourSpace.Srgb) with
        {
            Definitions =
            [
                .. definitions
                    .Split(' ')
                    .Select(entry => entry.Split(':'))
                    .Select(entry => new Jp2ChannelDefinition(
                        Number(entry[0]),
                        Enum.Parse<Jp2ChannelKind>(entry[1]),
                        Number(entry[2])
                    )),
            ],
        };
        var warnings = new List<DecodeWarning>();
        SampleMapping mapping = SampleMapping.Create(Header(new RectI(0, 0, 1, 1), Steps("1,1 1,1 1,1 1,1")), file, warnings);

        Assert.Equal(format, mapping.Format.ToString());
        Assert.Equal(dropped ? ["jpeg2000.damaged"] : [], warnings.Select(warning => warning.Code));
    }

    [Fact]
    public void A_mapping_mixes_palette_columns_and_stored_components()
    {
        // Colours from the palette's columns in reverse, alpha as component 1 holds it with its own depth.
        Jp2File file = Boxes(Jp2ColourSpace.Srgb) with
        {
            Palette = Palette((10, 20, 30), (40, 50, 60)),
            Channels = [new(0, 2), new(0, 1), new(0, 0), new(1, null)],
            Definitions = [new(3, Jp2ChannelKind.Opacity, 0)],
        };
        CodestreamHeader header = Header(new RectI(0, 0, 3, 1), [new(1, 1, 2, false), new(1, 1, 4, false)]);
        SampleMapping mapping = SampleMapping.Create(header, file, []);

        Assert.Equal([0, 1], mapping.Components);

        // An index past the palette takes its last entry.
        Assert.Equal(
            [30, 20, 10, 0, 60, 50, 40, 119, 60, 50, 40, 255],
            Map(mapping, [new([0, 1, 3], 0, 0, 3, 1), new([0, 7, 15], 0, 0, 3, 1)], header, file, 0, 0, 3)
        );
    }

    [Fact]
    public void Signed_palette_values_are_shifted_into_the_range()
    {
        Jp2File file = Boxes() with { Palette = new Jp2Palette(2, [new(1, 1, 4, true)], [-8, 7]), Channels = [new(0, 0)] };
        CodestreamHeader header = Header(new RectI(0, 0, 2, 1), [new(1, 1, 1, false)]);

        Assert.Equal([0, 255], Map(SampleMapping.Create(header, file, []), [new([0, 1], 0, 0, 2, 1)], header, file, 0, 0, 2));
    }

    [Fact]
    public void A_mapping_that_leaves_the_palette_idle_is_mended_and_one_of_a_missing_component_malformed()
    {
        Jp2File file = Boxes(Jp2ColourSpace.Srgb) with
        {
            Palette = Palette((10, 20, 30), (40, 50, 60)),
            Channels = [new(0, null), new(0, null), new(0, null)],
        };
        CodestreamHeader header = Header(new RectI(0, 0, 1, 1), [new(1, 1, 1, false)]);
        var warnings = new List<DecodeWarning>();
        SampleMapping mapping = SampleMapping.Create(header, file, warnings);

        Assert.Equal([40, 50, 60], Map(mapping, [new([1], 0, 0, 1, 1)], header, file, 0, 0, 1));
        Assert.Equal("jpeg2000.damaged", Assert.Single(warnings).Code);
        Assert.Throws<MalformedFileException>(() =>
            SampleMapping.Create(header, file with { Channels = [new(0, 0), new(1, 1), new(0, 2)] }, [])
        );
    }

    [Fact]
    public void A_buffer_is_read_in_the_order_the_encoder_stores()
    {
        // Three pixels a row of 3 rows, with a wider stride; the area is the last two pixels of the last two rows.
        byte[] memory = new byte[3 * 16];
        for (int i = 0; i < memory.Length; i++)
            memory[i] = (byte)i;
        using PixelBuffer buffer = PixelBuffer.Wrap(memory, 3, 3, PixelFormat.Bgra8, 16);
        int[][] expected =
        [
            [22, 26, 38, 42],
            [21, 25, 37, 41],
            [20, 24, 36, 40],
            [23, 27, 39, 43],
        ];

        for (int c = 0; c < 4; c++)
            Assert.Equal(expected[c], Copy(buffer, c, new RectI(1, 1, 2, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Copy(buffer, 4, new RectI(0, 0, 1, 1)));
    }

    [Fact]
    public void Sixteen_bit_samples_are_read_whole()
    {
        using PixelBuffer buffer = PixelBuffer.Allocate(500, 2, PixelFormat.GrayAlpha16);
        Span<ushort> row = MemoryMarshal.Cast<byte, ushort>(buffer.GetRow(0, 1));
        for (int i = 0; i < row.Length; i++)
            row[i] = (ushort)(65535 - i);

        Assert.Equal(Enumerable.Range(0, 498).Select(x => 65535 - 2 * (x + 2)), Copy(buffer, 0, new RectI(2, 1, 498, 1)));
        Assert.Equal([64536], Copy(buffer, 1, new RectI(499, 1, 1, 1)));
    }

    [Fact]
    public void The_encoder_takes_gray_and_rgb_with_straight_alpha_only()
    {
        PixelFormat[] taken =
        [
            PixelFormat.Gray8,
            PixelFormat.Gray16,
            PixelFormat.GrayAlpha8,
            PixelFormat.GrayAlpha16,
            PixelFormat.Rgb8,
            PixelFormat.Rgb16,
            PixelFormat.Rgba8,
            PixelFormat.Rgba16,
            PixelFormat.Bgra8,
            PixelFormat.Bgra16,
        ];
        PixelFormat[] refused =
        [
            PixelFormat.Cmyk8,
            PixelFormat.RgbaHalf,
            PixelFormat.RgbaFloat,
            PixelFormat.YCbCr444Planar8,
            new(ColorModel.Lab, SampleType.UInt16),
            new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb),
            new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb, alphaFirst: true),
            new(ColorModel.Rgb, SampleType.UInt8, channelOrder: ChannelOrder.Bgr),
        ];

        Assert.All(taken, format => Assert.True(SampleSource.Supports(format), format.ToString()));
        Assert.All(refused, format => Assert.False(SampleSource.Supports(format), format.ToString()));
        Assert.Equal(Enumerable.Repeat(new CodestreamComponent(1, 1, 16, false), 4), SampleSource.Components(PixelFormat.Bgra16));
        Assert.Equal([new CodestreamComponent(1, 1, 8, false)], SampleSource.Components(PixelFormat.Gray8));
        Assert.Throws<ArgumentException>(() => SampleSource.Components(PixelFormat.Cmyk8));
    }

    private static int[] Copy(PixelBuffer buffer, int component, RectI area)
    {
        int[] samples = new int[area.Width * area.Height];
        SampleSource.CopyComponent(buffer, component, area, samples);
        return samples;
    }

    // One delivered row's samples, 8 or 16 bits.
    private static int[] Map(
        SampleMapping mapping,
        ComponentBand[] bands,
        CodestreamHeader header,
        Jp2File file,
        int x,
        int y,
        int width,
        int reduction = 0
    )
    {
        byte[] pixels = new byte[width * mapping.Format.BytesPerPixel(0)];
        mapping.MapRow(bands, header, file, reduction, x, y, width, pixels);
        return mapping.Format.SampleType == SampleType.UInt8
            ? [.. pixels.Select(value => (int)value)]
            : [.. MemoryMarshal.Cast<byte, ushort>(pixels).ToArray().Select(value => (int)value)];
    }

    private static CodestreamHeader Header(RectI image, IReadOnlyList<CodestreamComponent> components) =>
        new(image, image, components);

    private static CodestreamComponent[] Steps(string steps, int precision = 8) =>
        [
            .. steps
                .Split(' ')
                .Select(pair => pair.Split(','))
                .Select(pair => new CodestreamComponent(Number(pair[0]), Number(pair[1]), precision, false)),
        ];

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static Jp2File Boxes(Jp2ColourSpace space = Jp2ColourSpace.Unspecified) =>
        new()
        {
            IsContainer = true,
            CodestreamOffset = 0,
            CodestreamLength = 0,
            Colour = new Jp2Colour(space),
        };

    private static Jp2Palette Palette(params (int, int, int)[] entries) =>
        new(
            entries.Length,
            [new(1, 1, 8, false), new(1, 1, 8, false), new(1, 1, 8, false)],
            [.. entries.SelectMany(entry => new[] { entry.Item1, entry.Item2, entry.Item3 })]
        );
}
