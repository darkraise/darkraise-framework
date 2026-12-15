using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Sfnt;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every member of a TrueType, an OpenType and a WOFF2 collection answers as the font it was made from does alone. The
/// theories over <c>SfntConformanceTests</c>' cases hold the members to fontTools' reading of those fonts.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class CollectionConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        FontCorpus
            .Cases.Where(row => row.Class is "ttc" or "otc" or "woff2-collection")
            .Select(row => new TheoryDataRow<string>(row.Id));

    [Fact]
    public void The_cases_hold_every_kind_of_collection()
    {
        Assert.Equal(
            ["noto-sans-jp-otc", "noto-sans-serif-ttc", "noto-sans-serif-woff2-collection", "small-sans-serif-ttc"],
            Cases().Select(row => row.Data).Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_member_answers_as_its_font_does_alone(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        byte[] data = FontCorpus.Read(row.File);
        FontFile collection = FontFile.Load(data, cancellationToken: Token);
        using IByteSource source = ByteSource.FromMemory(data);
        IReadOnlyList<FontInfo> infos = FontFile.ReadInfo(source, new FontLoadOptions(), Token);

        Assert.Equal((2, 2, 2), (row.Faces.Count, collection.Faces.Count, infos.Count));
        Assert.NotEqual(collection.Faces[0].Names.FullName, collection.Faces[1].Names.FullName);
        for (int i = 0; i < row.Faces.Count; i++)
        {
            FontFace alone = Original(row.Faces[i].Reference);
            CheckFace(alone, collection.Faces[i], row.Faces[i]);
            Assert.Equal(alone.Names.FullName, infos[i].Names.FullName);
            Assert.Equal((alone.Format, alone.Style), (infos[i].Format, infos[i].Style));
        }
    }

    // The font whose own case has this reading.
    private static FontFace Original(string reference)
    {
        FontCorpusCase row = FontCorpus.Cases.Single(row =>
            row.Class is "truetype" or "cff" or "cid-cff" && row.Faces.Count == 1 && row.Faces[0].Reference == reference
        );
        FontCorpus.Require(row);
        return Assert.Single(FontCorpus.LoadFont(row, Token).Faces);
    }

    private static void CheckFace(FontFace alone, FontFace member, FontCorpusFace differences)
    {
        Assert.Equal(alone.GlyphCount, member.GlyphCount);
        Assert.Equal(alone.DefaultInstance.Metrics, member.DefaultInstance.Metrics);
        Assert.Equal(alone.CharacterMap!.EnumerateMappings(Token), member.CharacterMap!.EnumerateMappings(Token));
        for (int glyph = 0; glyph < alone.GlyphCount; glyph++)
        {
            Assert.Equal(alone.GetGlyphName((ushort)glyph), member.GetGlyphName((ushort)glyph));
            Assert.Equal(Glyph(alone, glyph), Glyph(member, glyph));
        }

        foreach (TableRecord record in alone.Sfnt.Tables)
        {
            string tag = SfntTag.ToText(record.Tag);
            if (differences.AbsentTables.Contains(tag) || differences.TableHashes.ContainsKey(tag))
                continue;

            Assert.True(alone.TryGetTable(tag, out ReadOnlyMemory<byte> expected));
            Assert.True(member.TryGetTable(tag, out ReadOnlyMemory<byte> table), $"no {tag} table");
            Assert.True(expected.Span.SequenceEqual(table.Span), $"the {tag} table's bytes differ");
        }
    }

    private static (float Advance, float Bearing, float? Height, FontBounds? Box, string Outline) Glyph(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        FontInstance instance = face.DefaultInstance;
        FontBounds? box = instance.GetOutline((ushort)glyph, sink, Token);
        return (
            instance.GetAdvanceWidth((ushort)glyph),
            instance.GetLeftSideBearing((ushort)glyph),
            instance.GetAdvanceHeight((ushort)glyph),
            box,
            sink.ToString()
        );
    }
}
