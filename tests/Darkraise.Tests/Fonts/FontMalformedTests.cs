using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every damaged font of the corpus fails as its case says: the load, or one glyph alone, with the expected exception, or a
/// table left out with a warning.
/// </summary>
public sealed class FontMalformedTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        FontCorpus.Cases.Where(row => row.Class == "malformed").Select(row => new TheoryDataRow<string>(row.Id));

    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(Cases))]
    public void Every_malformed_case_keeps_its_contract(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;
        FontFile? font = null;
        Exception? raised = Record.Exception(() => font = FontCorpus.LoadFont(row, Token));

        if (expect.TryGetProperty("warning", out JsonElement table))
        {
            Assert.Null(raised);
            FontFace face = Assert.Single(font!.Faces);
            Assert.Equal(table.GetString(), Assert.Single(face.Warnings).Table);
            for (int glyph = 0; glyph < face.GlyphCount; glyph++)
                face.DefaultInstance.GetOutline((ushort)glyph, new OutlineRecorder(), Token);
            return;
        }

        if (expect.GetProperty("stage").GetString() == "glyph")
        {
            Assert.Null(raised);
            int damaged = expect.GetProperty("glyph").GetInt32();
            FontInstance instance = font!.Faces[0].DefaultInstance;
            var sink = new OutlineRecorder();
            raised = Record.Exception(() => instance.GetOutline((ushort)damaged, sink, Token));
            Assert.Empty(sink.Steps);
            if (raised is MalformedFileException)
                Assert.Contains($"Glyph {damaged} ", raised.Message, StringComparison.Ordinal);
            // The glyphs before it are sound.
            for (int glyph = 0; glyph < Math.Min(damaged, 3); glyph++)
                instance.GetOutline((ushort)glyph, sink, Token);
        }

        Assert.Equal(expect.GetProperty("exception").GetString(), raised?.GetType().Name);
    }

    // Describing a font reads less of it, so it may pass over the damage, but it fails in no other way.
    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(Cases))]
    public void Describing_a_malformed_case_gives_a_description_or_its_failure(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        var options = new FontLoadOptions { Format = row.IsBareCff ? FontFormat.Cff : null };
        using IByteSource source = ByteSource.FromMemory(FontCorpus.Read(row.File));

        Exception? raised = Record.Exception(() => Assert.NotEmpty(FontFile.ReadInfo(source, options, Token)));

        if (raised is not null)
            Assert.Equal(row.Expect!.Value.GetProperty("exception").GetString(), raised.GetType().Name);
    }
}
