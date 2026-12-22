using System.Globalization;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>Eight threads that use one face and its instances at once each get what one thread gets.</summary>
[Trait("Category", "Conformance")]
public sealed class FontThreadingTests
{
    private const int Threads = 8;

    [Theory]
    [InlineData("small-flex")]
    [InlineData("small-jp-cff2")]
    [InlineData("small-jp-cid")]
    [InlineData("small-sans-cff-bare")]
    [InlineData("small-sans-woff2")]
    [InlineData("small-heros-pfa")]
    [InlineData("synth-cmap-unicode")]
    public void A_face_answers_every_thread_alike(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        CancellationToken token = TestContext.Current.CancellationToken;
        FontFace face = FontCorpus.LoadFont(row, token).Faces[0];
        FontInstance varied = face.CreateInstance([
            .. face.Axes.Select(axis => new FontVariation(axis.Tag, (axis.Default + axis.Maximum) / 2)),
        ]);
        string expected = Read(face, varied, 0, token);
        Assert.NotEqual("", expected);
        string[] actual = new string[Threads];
        using var start = new Barrier(Threads);

        Thread[] threads =
        [
            .. Enumerable
                .Range(0, Threads)
                .Select(i => new Thread(() =>
                {
                    start.SignalAndWait(token);
                    for (int round = 0; round < 5; round++)
                        actual[i] = Read(face, varied, i, token);
                })),
        ];
        Array.ForEach(threads, thread => thread.Start());
        Array.ForEach(threads, thread => thread.Join());

        Assert.All(actual, read => Assert.Equal(expected, read));
    }

    // Every answer of the face, from a glyph of its own for each thread on, put in the order of the glyphs.
    private static string Read(FontFace face, FontInstance varied, int first, CancellationToken token)
    {
        int glyphs = Math.Min(face.GlyphCount, 64);
        var answers = new string[glyphs];
        for (int i = 0; i < glyphs; i++)
        {
            int glyph = ((first * glyphs / Threads) + i) % glyphs;
            answers[glyph] = string.Join(
                '|',
                ((FontInstance[])[face.DefaultInstance, varied]).Select(instance =>
                {
                    var sink = new OutlineRecorder();
                    FontBounds? box = instance.GetOutline((ushort)glyph, sink, token);
                    float width = instance.GetAdvanceWidth((ushort)glyph);
                    float left = instance.GetLeftSideBearing((ushort)glyph);
                    float? origin = instance.GetVerticalOrigin((ushort)glyph);
                    return string.Create(CultureInfo.InvariantCulture, $"{glyph} {sink} {box} {width} {left} {origin}");
                })
            );
        }

        int mapped = face.CharacterMaps.Sum(map => map.EnumerateMappings(token).Sum(mapping => mapping.Code ^ mapping.GlyphId));
        string names = string.Join(',', Enumerable.Range(0, glyphs).Select(glyph => face.GetGlyphName((ushort)glyph)));
        return string.Join('\n', [.. answers, names, $"{mapped} {face.Names.GetName(1)} {varied.Metrics}"]);
    }
}
