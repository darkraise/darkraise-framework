using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class GlyphNameTests
{
    private const int Version1 = 0x00010000;
    private const int Version2 = 0x00020000;
    private const int Version25 = 0x00025000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Glyph 0 takes the second string, glyph 1 the first, glyph 2 a standard name and glyph 3 an empty string.
    [Fact]
    public void Version_2_names_are_read_by_index()
    {
        FontFace face = Load(Post(Version2, [.. Words(4, 259, 258, 3, 260), 2, .. "fi"u8, 1, 0xE9, 0]), glyphs: 5);

        Assert.Equal(["é", "fi", "space", null, null, null], Names(face, 6));
        Assert.Empty(face.Warnings);
    }

    [Fact]
    public void A_glyph_past_the_font_has_no_name()
    {
        Assert.Equal([".notdef", ".null", null, null], Names(Load(Post(Version1), glyphs: 2), 4));
        Assert.Equal("dcroat", Load(Post(Version1), glyphs: 300).GetGlyphName(257));
        Assert.Null(Load(Post(Version1), glyphs: 300).GetGlyphName(258));
        Assert.Null(Load(Post(0x00030000), glyphs: 2).GetGlyphName(0));
    }

    public static TheoryData<string, byte[]> Damaged =>
        new()
        {
            { "no count", Post(Version2) },
            { "indexes cut short", Post(Version2, Words(3, 0, 0)) },
            { "no string", Post(Version2, Words(1, 258)) },
            { "a string cut short", Post(Version2, [.. Words(1, 258), 3, .. "ab"u8]) },
            { "offsets cut short", Post(Version25, [.. Words(3), 0, 0]) },
            { "an offset before the list", Post(Version25, [.. Words(1), 0xFF]) },
            { "an offset past the list", Post(Version25, [.. Words(200), .. Enumerable.Repeat((byte)127, 200)]) },
        };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void Damaged_names_are_dropped_and_the_header_stays(string reason, byte[] post)
    {
        post[15] = 1;

        FontFace face = Load(post, glyphs: 2);

        Assert.Equal("post", Assert.Single(face.Warnings).Table);
        Assert.Null(face.GetGlyphName(0));
        Assert.True(face.Style.IsMonospaced, reason);
    }

    [Fact]
    public void Overlapping_post_tables_of_a_collection_share_one_budget()
    {
        const int Count = 60_000;
        byte[] post = Post(Version2, [.. Words(Count), .. Words([.. new int[Count - 1], 65_535]), .. new byte[70_000]]);
        byte[] font = new SfntBuilder().Set("post", post).BuildOverlappingCollection(200, "post");
        var options = new FontLoadOptions { Limits = new FontLimits { MaxDecompressedBytes = 16 << 20 } };

        Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font, options, Token));
    }

    // The Adobe Glyph List specification's own example, then names its rules refuse.
    [Theory]
    [InlineData("Lcommaaccent_uni20AC0308_u1040C.alternate", "Ļ€̈\U0001040C")]
    [InlineData("A", "A")]
    [InlineData("zukatakana", "ズ")]
    [InlineData("dalethatafpatah", "דֲ")]
    [InlineData("uni0041", "A")]
    [InlineData("u0041", "A")]
    [InlineData("f_i", "fi")]
    [InlineData("foo_A", "A")]
    [InlineData("foo", "")]
    [InlineData(".notdef", "")]
    [InlineData("", "")]
    [InlineData("uni", "")]
    [InlineData("uni20ac", "")]
    [InlineData("uni20AC0", "")]
    [InlineData("uni0041D801", "")]
    [InlineData("uD800", "")]
    [InlineData("u110000", "")]
    [InlineData("u041", "")]
    [InlineData("Á", "")]
    public void A_glyph_name_gives_its_text(string name, string text)
    {
        Assert.Equal(text, GlyphList.ToUnicode(name));
    }

    // fontTools' Unicode map of each Type1 face follows from its glyph names alone.
    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData("heros-pfb")]
    [InlineData("small-heros-pfa")]
    public void The_names_of_a_type1_face_give_its_unicode_map(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        using JsonDocument reading = FontCorpus.ReadReference(row.Faces[0].Reference);
        var map = new SortedDictionary<int, int>();
        int glyph = 0;
        foreach (JsonElement name in reading.RootElement.GetProperty("glyphNames").EnumerateArray())
        {
            string text = GlyphList.ToUnicode(name.GetString()!);
            if (text.Length > 0 && text.Length == (char.IsHighSurrogate(text[0]) ? 2 : 1))
                map.TryAdd(char.ConvertToUtf32(text, 0), glyph);
            glyph++;
        }

        Assert.Equal(
            reading
                .RootElement.GetProperty("type1")
                .GetProperty("unicodeMap")
                .EnumerateArray()
                .Select(entry => (entry[0].GetInt32(), entry[1].GetInt32())),
            map.Select(entry => (entry.Key, entry.Value))
        );
    }

    private static FontFace Load(byte[] post, int glyphs) =>
        FontFile
            .Load(
                new SfntBuilder()
                    .Set("maxp", Words(1, 0, glyphs))
                    .Set("hmtx", Words([500, .. new int[glyphs]]))
                    .Set("loca", new byte[2 * (glyphs + 1)])
                    .Set("post", post)
                    .Build(),
                cancellationToken: Token
            )
            .Faces[0];

    private static string?[] Names(FontFace face, int count) =>
        [.. Enumerable.Range(0, count).Select(glyph => face.GetGlyphName((ushort)glyph))];
}
