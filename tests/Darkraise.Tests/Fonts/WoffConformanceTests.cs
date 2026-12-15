using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// The W3C's decoder files are accepted or refused as its test suite expects. The theories over <c>SfntConformanceTests</c>'
/// cases hold each WOFF case to the reading of the font it was made from.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class WoffConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> W3CCases() =>
        FontCorpus.Cases.Where(row => row.Class == "w3c-woff").Select(row => new TheoryDataRow<string>(row.Id));

    [Fact]
    public void The_suite_expects_both_verdicts()
    {
        string?[] verdicts = [.. W3CCases().Select(row => FontCorpus.Case(row.Data).Expect!.Value.GetString())];

        Assert.Equal((262, 30), (verdicts.Count(v => v == "accept"), verdicts.Count(v => v == "refuse")));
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
