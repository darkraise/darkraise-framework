using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Translation;

namespace Darkraise.Tests.Inference.Translation;

public sealed class PassageCutterTests
{
    private static readonly MarkerProtection Protection = new(
        SpaceRangerText.Placeholders,
        SpaceRangerText.FormatTags,
        SpaceRangerText.Formulas,
        new Dictionary<string, int>()
    );

    [Fact]
    public void Each_way_cuts_smaller_parts_and_none_cuts_a_token()
    {
        const string text = "Стой! Кто идёт: <Старый друг. Он> 1 > 0, <a b=c. D, e> - я. ";

        Assert.Equal(["Стой!", "Кто идёт: <Старый друг.", "Он> 1 > 0, <a b=c. D, e> - я."], Cut(0, text));
        Assert.Equal(["Стой! Кто идёт:", "<Старый друг. Он> 1 > 0,", "<a b=c. D, e>", "- я."], Cut(1, text));
        Assert.Equal(["мы", "<a b=c. D, e>", "<br>тут"], Cut(2, "мы  <a b=c. D, e> <br>тут"));
        Assert.Equal(["м", "ы", "<a b>", "<br>", "😀", "я"], Cut(3, "мы<a b><br>😀 я"));
        Assert.Empty(Cut(3, ""));
    }

    [Theory]
    [InlineData("Имя: <1><br>Вес: <2>  <BR> <clr>Дом<clrEnd>.", "Имя: <1>|Вес: <2>||Дом|.")]
    [InlineData("<br><br>Дом<br>", "Дом")]
    [InlineData("Дом <1>", "Дом <1>")]
    [InlineData("<br>", "")]
    [InlineData("", "")]
    public void Between_tags_are_parts_without_them(string text, string parts)
    {
        Passage whole = new(text, 0, text.Length, Protection.Find(text));

        Assert.Equal(parts, string.Join('|', PassageCutter.BetweenTags(whole)));
    }

    [Fact]
    public void A_part_of_a_text_has_the_tokens_in_it()
    {
        const string text = " <A> раз <B> два ";
        Passage whole = new(text, 0, text.Length, Protection.Find(text));

        Passage part = whole.Slice(4, text.Length).Trim();

        Assert.Equal("раз <B> два", part.ToString());
        Assert.Equal(9, Assert.Single(part.Tokens).Start);
        Assert.True(part.HasLetters);
        Assert.False(whole.Slice(0, 5).HasLetters);
        Assert.Equal("", whole.Slice(4, 5).Trim().ToString());
    }

    private static IEnumerable<string> Cut(int way, string text) =>
        PassageCutter.Ways[way](new Passage(text, 0, text.Length, Protection.Find(text))).Select(part => part.ToString());
}
