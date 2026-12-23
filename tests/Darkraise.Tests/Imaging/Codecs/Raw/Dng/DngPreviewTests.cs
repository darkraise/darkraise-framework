using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Tests.Codecs.Tiff;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngPreviewTests
{
    [Fact]
    public void The_corpus_preview_is_found_where_its_generator_put_it()
    {
        RawPreview preview = Assert.Single(
            DngTestFile.Previews(File.ReadAllBytes(RawCorpusCase.Get("layout-preview-subifd").FilePath))
        );

        Assert.Equal((RawPreviewKind.Rgb8, 16, 12, 16L * 12 * 3), (preview.Kind, preview.Width, preview.Height, preview.Length));
    }

    [Theory]
    [InlineData(7, 6, false)]
    [InlineData(7, 1, false)]
    [InlineData(34892, 6, false)]
    [InlineData(52546, 2, true)]
    public void A_compressed_preview_is_the_bytes_of_its_strip(int compression, int photometric, bool jpegXl)
    {
        byte[] stream = [0xFF, 0xD8, 0xFF, 0xDB, 1, 2, 3];
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) => first.Set(259, 3, (ulong)compression).Set(262, 3, (ulong)photometric).Strip(stream)
        );

        RawPreview preview = Assert.Single(DngTestFile.Previews(file));

        Assert.Equal((jpegXl ? RawPreviewKind.JpegXl : RawPreviewKind.Jpeg, 4, 3), (preview.Kind, preview.Width, preview.Height));
        Assert.Equal(stream, file.AsSpan((int)preview.Offset, (int)preview.Length).ToArray());
    }

    [Fact]
    public void Rows_in_several_strips_are_a_preview_only_when_they_follow_each_other()
    {
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) => first.Set(278, 4, 1).Segments([new byte[12], new byte[12], new byte[12]])
        );
        Assert.Equal(36, Assert.Single(DngTestFile.Previews(file)).Length);

        // The strips are written on even offsets, so ones of 13 bytes leave a gap.
        file = DngTestFile.BuildWithPreview(
            (_, first) => first.Set(278, 4, 1).Segments([new byte[13], new byte[13], new byte[13]])
        );
        Assert.Empty(DngTestFile.Previews(file));
    }

    public static TheoryData<string> NoPreview => [.. s_none.Keys];

    private static readonly Dictionary<string, Action<TiffTestDirectory>> s_none = new()
    {
        ["the raw's own kind"] = first => first.Set(254, 4, 0),
        ["lossless JPEG"] = first => first.Set(259, 3, 7).Set(262, 3, 2),
        ["shared JPEG tables"] = first => first.Set(259, 3, 7).Set(262, 3, 6).Bytes(347, 7, [0xFF, 0xD8, 0xFF, 0xD9]),
        ["sixteen bits"] = first => first.Set(258, 3, 16, 16, 16),
        ["another compression"] = first => first.Set(259, 3, 8),
        ["no width"] = first => first.Remove(256),
        ["a strip outside the file"] = first => first.Set(273, 4, 0x7FFFFFF0),
        ["a strip too short for its rows"] = first => first.Strip(new byte[35]),
    };

    [Theory]
    [MemberData(nameof(NoPreview))]
    public void A_picture_no_viewer_can_show_as_it_is_is_left_out(string change) =>
        Assert.Empty(DngTestFile.Previews(DngTestFile.BuildWithPreview((_, first) => s_none[change](first))));

    [Fact]
    public void A_file_whose_raw_picture_is_refused_still_has_its_previews()
    {
        byte[] file = DngTestFile.BuildWithPreview((_, _) => { }, raw => raw.Set(258, 3, 7));

        Assert.Throws<UnsupportedFormatException>(() => DngTestFile.Size(file));
        Assert.Single(DngTestFile.Previews(file));
    }
}
