using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// The W3C's decoder files are accepted or refused as its test suite expects. The theories over <c>SfntConformanceTests</c>'
/// cases hold each WOFF and WOFF2 case to the reading of the font it was made from.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class WoffConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> W3CCases() =>
        FontCorpus.Cases.Where(row => row.Class is "w3c-woff" or "w3c-woff2").Select(row => new TheoryDataRow<string>(row.Id));

    [Theory]
    [InlineData("w3c-woff", 262, 30)]
    [InlineData("w3c-woff2", 264, 34)]
    public void Each_suite_expects_both_verdicts(string suite, int accepted, int refused)
    {
        string?[] verdicts =
        [
            .. W3CCases()
                .Select(row => FontCorpus.Case(row.Data))
                .Where(row => row.Class == suite)
                .Select(row => row.Expect!.Value.GetString()),
        ];

        Assert.Equal((accepted, refused), (verdicts.Count(v => v == "accept"), verdicts.Count(v => v == "refuse")));
    }

    [Theory]
    [MemberData(nameof(W3CCases))]
    public void A_decoder_file_is_taken_as_its_suite_expects(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        byte[] data = FontCorpus.Read(row.File);
        if (row.Expect!.Value.GetString() == "refuse")
        {
            Exception? raised = Record.Exception(() => FontFile.Load(data));
            Assert.True(raised is MalformedFileException or UnsupportedFormatException, $"{id}: {raised}");
            return;
        }

        FontFace face = Assert.Single(FontFile.Load(data, cancellationToken: Token).Faces);
        using IByteSource source = ByteSource.FromMemory(data);
        FontInfo info = Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token));

        Assert.Empty(face.Warnings);
        Assert.Equal(face.Names.FullName, info.Names.FullName);
        Assert.Equal(face.Style, info.Style);
        var sink = new OutlineRecorder();
        for (int glyph = 0; glyph < face.GlyphCount; glyph++)
            face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        Assert.NotEmpty(sink.Steps);
    }

    [Theory]
    [InlineData("malformed-woff-bad-zlib")]
    [InlineData("malformed-woff-orig-length-short")]
    [InlineData("malformed-woff2-bad-brotli")]
    [InlineData("malformed-woff2-compressed-length-short")]
    public void Every_malformed_case_keeps_its_contract(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;

        Exception? raised = Record.Exception(() => FontFile.Load(FontCorpus.Read(row.File)));

        Assert.Equal("load", expect.GetProperty("stage").GetString());
        Assert.Equal(expect.GetProperty("exception").GetString(), raised?.GetType().Name);
    }
}
