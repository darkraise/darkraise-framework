using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Translation;

namespace Darkraise.Tests.Translation.Checks;

public sealed class TranslationChecksTests
{
    [Theory]
    [InlineData("У вас [p3] кредитов", "You have [p3] credits", null)]
    [InlineData("С <A> на <B>", "To <B> from <A>", null)]
    [InlineData("У вас [p3] кредитов", "You have some credits", "Missing: [p3].")]
    [InlineData("<A> и <A>", "Both are <A>", "Missing: <A>.")]
    [InlineData("У вас [p3]", "You have [p4]<br>", "Missing: [p3]. Not in the text: [p4], <br>.")]
    public void Protected_parts_stay(string text, string translation, string? difference) =>
        Assert.Equal(
            difference is null ? [] : [$"The tags and placeholders differ from those of the text. {difference}"],
            Find(text, translation)
        );

    [Theory]
    [InlineData("Ещё 59 дней", "39 days more", "Missing: 59. Not in the text: 39.")]
    [InlineData("Ещё 2 и 2", "Another 2", "Missing: 2.")]
    [InlineData("Пять дней", "5 days", "Not in the text: 5.")]
    [InlineData("10 000 кр., 1.500 т и 2,5 %", "2.5 %, 1,500 t and 10,000 cr", null)]
    [InlineData("Рейс 007 в 10:45", "At 10:45 flight 7", null)]
    [InlineData("2026 100", "100 2026", null)]
    [InlineData("У вас 5 [p3]", "You have [p3] 5", null)]
    public void Numbers_stay(string text, string translation, string? difference) =>
        Assert.Equal(
            difference is null ? [] : [$"The numbers differ from those of the text. {difference}"],
            Find(text, translation)
        );

    [Theory]
    [InlineData("Дом\r\nи сад\r\n", "House\nand garden\n", null)]
    [InlineData("Дом\r\nи сад", "House and garden", "0 instead of 1")]
    [InlineData("Дом", "House\r\n\r\n", "2 instead of 0")]
    public void Line_breaks_stay(string text, string translation, string? difference) =>
        Assert.Equal(
            difference is null ? [] : [$"The line breaks differ from those of the text: {difference}."],
            Find(text, translation)
        );

    [Theory]
    [InlineData("Дом", "House", Languages.English, false)]
    [InlineData("Дом", "Dом", Languages.English, true)]
    [InlineData("Ѣ", "Ѣ", Languages.English, true)]
    [InlineData("Дом [d1:[p1]] {я}", "House [d1:[p1]] {я}", Languages.English, false)]
    [InlineData("Дом", "Дом", Languages.Russian, false)]
    public void Cyrillic_letters_are_a_sign_in_English(string text, string translation, Languages target, bool isFound)
    {
        var found = TranslationChecks.Find(new(Languages.Russian, target, text), translation, SpaceRangerText.ProtectedText);

        Assert.Equal(isFound ? ["Cyrillic letters are left."] : [], found);
    }

    [Theory]
    [InlineData(21, 7, null)]
    [InlineData(21, 6, "The translation is shorter than a third of the text.")]
    [InlineData(21, 63, null)]
    [InlineData(21, 64, "The translation is longer than three times the text.")]
    [InlineData(20, 1, null)]
    [InlineData(20, 100, null)]
    public void A_length_far_from_that_of_the_text_is_a_sign(int sourceLength, int translationLength, string? sign) =>
        Assert.Equal(sign is null ? [] : [sign], Find(new string('я', sourceLength), new string('a', translationLength)));

    [Fact]
    public void Protected_parts_do_not_count_for_the_length()
    {
        const string formula = "[d1:([p1]+[p2]+[p3]+[p4]+[p5])*2]";

        Assert.Empty(Find($"Да {formula}", $"Yes {formula}"));
        Assert.Equal(
            ["The translation is shorter than a third of the text."],
            Find($"Длинное предложение без перевода {formula}", $"Long {formula}")
        );
    }

    [Fact]
    public void A_translation_from_Chinese_may_be_three_times_as_long()
    {
        const string text = "图书馆每天早上九点开门，晚上六点关门，请不要迟到。";
        const string translation =
            "The library opens at nine o'clock every morning and closes at six in the evening, so please do not be late.";

        Assert.Empty(TranslationChecks.Find(new(Languages.Chinese, Languages.English, text), translation));
        Assert.Empty(TranslationChecks.Find(new(Languages.English, Languages.Chinese, translation), text));
    }

    [Theory]
    [InlineData("Тихо", "very very very very quiet", null)]
    [InlineData("Тихо", "very very very very very quiet", "very")]
    [InlineData("Тихо", "So quiet, so quiet. So quiet, so quiet: SO quiet", "SO quiet")]
    [InlineData("Ха-ха-ха-ха-ха-ха", "Ha-ha-ha-ha-ha-ha", null)]
    [InlineData(
        "[p1] рубль, [p2] рубля, [p3] рублей, [p4] рублям, [p5] рублями",
        "[p1] rub, [p2] rub, [p3] rub, [p4] rub, [p5] rub",
        null
    )]
    [InlineData("Тихо, тихо, тихо", "the quiet and the loud and the slow and the fast and the end", null)]
    public void A_group_of_words_that_repeats_itself_is_a_sign(string text, string translation, string? group) =>
        Assert.Equal(group is null ? [] : [$"The translation repeats itself: {group}."], Find(text, translation));

    [Fact]
    public void A_term_without_its_translation_is_a_sign()
    {
        GlossaryTerm[] glossary =
        [
            new("садовая тележка", "garden cart") { Stem = "садов" },
            new("лейка", "watering can"),
            new("Player", "Gamer"),
        ];

        Assert.Empty(Find("Две САДОВЫЕ тележки для <Player>", "Two Garden Carts for <Player>", glossary));
        Assert.Equal(
            [
                "The translation of a term is missing: садовая тележка = garden cart.",
                "The translation of a term is missing: лейка = watering can.",
            ],
            Find("Садовые тележки и лейка", "Wheelbarrows and a pot", glossary)
        );
    }

    [Fact]
    public void All_signs_are_listed() => Assert.Equal(4, Find("Сад [p1]", "Сад сад сад сад сад", [new("сад", "garden")]).Count);

    [Fact]
    public void Without_a_pattern_no_part_is_protected()
    {
        Assert.Empty(TranslationChecks.Find(new(Languages.Russian, Languages.English, "Дом [p]"), "House"));
        Assert.Empty(TranslationChecks.Find(new(Languages.Russian, Languages.English, "Дом 1"), "House 1", new Regex("[0-9]*")));
    }

    [Theory]
    [InlineData(" ", "garden", null)]
    [InlineData("сад", "garden", "")]
    [InlineData("сад", " ", null)]
    public void An_empty_term_is_refused(string source, string target, string? stem) =>
        Assert.Throws<ArgumentException>(() => Find("Сад", "Garden", [new(source, target) { Stem = stem }]));

    private static IReadOnlyList<string> Find(string text, string translation, IReadOnlyList<GlossaryTerm>? glossary = null) =>
        TranslationChecks.Find(
            new(Languages.Russian, Languages.English, text),
            translation,
            SpaceRangerText.ProtectedText,
            glossary
        );
}
