using System.Text;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

public sealed class TextNormalizerTests
{
    [Theory]
    [InlineData(NormalizationForm.FormC)]
    [InlineData(NormalizationForm.FormD)]
    public void CanonicalNormalizer_GivesTheFormsOfTheStandard(NormalizationForm form)
    {
        string[] characters =
        [
            "a",
            "й",
            "и",
            "\u0306",
            "\u0301",
            "\u0327",
            "\u0323",
            "e",
            "Å",
            "\u212B",
            "ǖ",
            "가",
            "각",
            "\u1100",
            "\u1161",
            "\u11A8",
            "\u0344",
            "\u0958",
            "か",
            "\u3099",
            "👍",
            "\U0001D15E",
            "\uFB1D",
            " ",
        ];
        CanonicalNormalizer normalizer = new(composes: form == NormalizationForm.FormC);
        Random random = new(1);
        for (int round = 0; round < 5_000; round++)
        {
            string text = string.Concat(
                Enumerable.Range(0, random.Next(1, 8)).Select(_ => characters[random.Next(characters.Length)])
            );

            List<PlacedCharacter> changed = normalizer.Apply(PlacedCharacter.Read(text, 0, text.Length), default);

            Assert.Equal(text.Normalize(form), Text(changed));
            // No character of the text is lost, and none is at a place where there is no text.
            Assert.Equal(
                Enumerable.Range(0, text.Length),
                changed.SelectMany(c => Enumerable.Range(c.Start, c.End - c.Start)).Distinct().Order()
            );
        }
    }

    [Theory]
    [InlineData("aİK", "a:0-1 i:1-2 \u0307:1-2 k:2-3")]
    [InlineData("ЙΣſ", "й:0-1 σ:1-2 ſ:2-3")]
    public void LowercaseNormalizer_ChangesEachCharacterAlone(string text, string changed) =>
        Assert.Equal(changed, Write(new LowercaseNormalizer().Apply(PlacedCharacter.Read(text, 0, text.Length), default)));

    [Fact]
    public void TheOthers_KeepThePlaces()
    {
        Check(new MarkRemover(), "\u0301e\u0301\u0302x", "e:1-4 x:4-5");
        Check(new MarkRemover(), "\u0939\u093F\u094D", "\u0939:0-1 \u093F:1-3");
        Check(new MarkRemover(removesAll: true), "\u0939\u093F\u094De\u20DD", "\u0939:0-3 e:3-5");
        Check(new PrefixNormalizer("▁"), "ab", "▁:0-0 a:0-1 b:1-2");
        Check(new PrefixNormalizer("▁"), "", "");
        Check(new ReplacingNormalizer("ab", "👍c"), "aabb", "a:0-1 👍:1-3 c:1-3 b:3-4");
        Check(new ReplacingNormalizer(" ", "_", replacesRuns: true), " a   b", " :0-1 a:1-2 _:2-5 b:5-6");
        Check(new TrimmingNormalizer(atStart: true, atEnd: true), "\u00A0 a b\n", "a:2-3  :3-4 b:4-5");
        Check(new TrimmingNormalizer(atStart: true, atEnd: true), " \n", "");
        Check(new TrimmingNormalizer(atStart: false, atEnd: true), " a ", " :0-1 a:1-2");
        Check(new BertNormalizer(cleans: true, isolatesIdeographs: true), "\ta\u00AD\0中", " :0-1 a:1-2  :4-4 中:4-5  :5-5");
        Check(new BertNormalizer(cleans: false, isolatesIdeographs: false), "\t中", "\t:0-1 中:1-2");

        static void Check(TextNormalizer normalizer, string text, string changed) =>
            Assert.Equal(changed, Write(normalizer.Apply(PlacedCharacter.Read(text, 0, text.Length), default)));
    }

    private static string Text(List<PlacedCharacter> characters) =>
        string.Concat(characters.Select(c => new Rune(c.CodePoint).ToString()));

    private static string Write(List<PlacedCharacter> characters) =>
        string.Join(' ', characters.Select(c => $"{new Rune(c.CodePoint)}:{c.Start}-{c.End}"));
}
