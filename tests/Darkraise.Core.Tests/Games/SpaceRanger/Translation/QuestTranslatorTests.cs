using System.Collections.Concurrent;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Tests.Games.SpaceRanger.Quests;
using Darkraise.Translation;

namespace Darkraise.Tests.Games.SpaceRanger.Translation;

public sealed class QuestTranslatorTests
{
    private const string Sentence = "Возьмите <Money> кредитов.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Quests() => [.. QuestFixtures.QmNames, .. QuestFixtures.Names];

    [Theory]
    [MemberData(nameof(Quests))]
    public async Task A_quest_is_translated_and_reads_back_with_nothing_else_changed(string name)
    {
        byte[] file = QuestFixtures.Load(name);
        byte[] original = name.EndsWith(".qm", StringComparison.Ordinal)
            ? QuestWriter.Write(QmConversion.ToQmm(QmReader.Read(file)))
            : file;
        FakeTranslator translator = new(Translate);

        QuestTranslation translation = await new QuestTranslator(translator).TranslateAsync(file, cancellationToken: Token);

        Assert.Empty(translation.Problems);
        Assert.True(QmmTextPatcher.SameOutsideTexts(original, translation.Data));
        Assert.Equal(
            QmmReader.ReadTexts(original).Select(text => (text.Address, Translate(text.Text))),
            QmmReader.ReadTexts(translation.Data).Select(text => (text.Address, text.Text))
        );
        Assert.Equal(translation.Data, QuestWriter.Write(QuestReader.Read(translation.Data)));
        Assert.NotEmpty(translator.Texts);
        Assert.Equal(translator.Texts.Distinct(), translator.Texts);
    }

    [Fact]
    public async Task Equal_texts_are_sent_once_and_those_without_words_never()
    {
        FakeTranslator translator = new(_ => "Take <Money> credits.");
        byte[] quest = Quest(Sentence, "", " \r\n", "...", "[p1] / <Money>", Sentence);

        QuestTranslation translation = await new QuestTranslator(translator).TranslateAsync(quest, cancellationToken: Token);

        Assert.Equal([Sentence], translator.Texts);
        Assert.Equal(
            ["Take <Money> credits.", "", " \r\n", "...", "[p1] / <Money>", "Take <Money> credits."],
            TextsOf(translation)
        );
        Assert.Empty(translation.Problems);
    }

    [Theory]
    [InlineData(null, "The model is gone.")]
    [InlineData("A part of", "The model is gone.")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    public async Task A_text_that_failed_stays_and_is_listed_at_each_place(string? answer, string? error)
    {
        FakeTranslator translator = new(text => text == Sentence ? answer : "Money", text => text == Sentence ? error : null);
        byte[] quest = Quest(Sentence, "Деньги", Sentence);

        QuestTranslation translation = await new QuestTranslator(translator).TranslateAsync(quest, cancellationToken: Token);

        Assert.Equal([Sentence, "Money", Sentence], TextsOf(translation));
        Assert.Equal(
            [
                (new QmmTextAddress(QmmTextKind.LocationText, 0, 0), Sentence, null),
                (new QmmTextAddress(QmmTextKind.LocationText, 0, 2), Sentence, null),
            ],
            translation.Problems.Select(problem => (problem.Address, problem.Source, problem.Translation))
        );
        Assert.All(translation.Problems, problem =>
            Assert.Equal(error ?? "The translation is empty.", Assert.Single(problem.Reasons))
        );
    }

    [Fact]
    public async Task A_translation_that_looks_wrong_is_written_and_listed()
    {
        FakeTranslator translator = new(text => text == Sentence ? "Take кредитов." : "Money");
        byte[] quest = Quest("Деньги", Sentence);

        QuestTranslation translation = await new QuestTranslator(translator).TranslateAsync(quest, cancellationToken: Token);

        Assert.Equal(["Money", "Take кредитов."], TextsOf(translation));
        QuestTextProblem problem = Assert.Single(translation.Problems);
        Assert.Equal(
            (new QmmTextAddress(QmmTextKind.LocationText, 0, 1), Sentence, "Take кредитов."),
            (problem.Address, problem.Source, problem.Translation)
        );
        Assert.Equal(2, problem.Reasons.Count);
        Assert.Contains("<Money>", problem.Reasons[0]);
        Assert.Contains("Cyrillic", problem.Reasons[1]);
    }

    [Theory]
    [InlineData("<clrEnd>House<clr> [d1:<br>]", 1)]
    [InlineData("[d1:<br>] <clr>House<clrEnd>", 0)]
    public async Task Format_tags_in_another_order_are_listed(string answer, int problems)
    {
        byte[] quest = Quest("<clr>Дом<clrEnd> [d1:<br>]");

        QuestTranslation translation = await new QuestTranslator(new FakeTranslator(_ => answer)).TranslateAsync(
            quest,
            cancellationToken: Token
        );

        Assert.Equal([answer], TextsOf(translation));
        Assert.Equal(problems, translation.Problems.Count);
        Assert.All(translation.Problems, problem => Assert.Contains("another order", Assert.Single(problem.Reasons)));
    }

    [Fact]
    public async Task The_languages_reach_the_translator_and_its_check()
    {
        FakeTranslator translator = new(_ => "Деньги");
        QuestTranslatorOptions options = new() { Source = Languages.English, Target = Languages.Russian };

        QuestTranslation translation = await new QuestTranslator(translator, options).TranslateAsync(
            Quest("Money"),
            cancellationToken: Token
        );

        Assert.Equal((Languages.English, Languages.Russian), translator.Pair);
        Assert.Empty(translation.Problems);
    }

    [Fact]
    public async Task No_more_texts_run_at_a_time_than_allowed_and_progress_counts_all()
    {
        int running = 0,
            most = 0;
        FakeTranslator translator = new(Translate)
        {
            Before = async token =>
            {
                int now = Interlocked.Increment(ref running);
                InterlockedMax(ref most, now);
                await Task.Delay(1, token);
                Interlocked.Decrement(ref running);
            },
        };
        byte[] quest = Quest([Sentence, Sentence, "", .. Enumerable.Range(0, 40).Select(i => $"Место {i}")]);
        Steps steps = new();

        await new QuestTranslator(translator, new QuestTranslatorOptions { MaxParallel = 3 }).TranslateAsync(quest, steps, Token);

        Assert.InRange(most, 1, 3);
        Assert.Equal(42, steps.Values.Count);
        Assert.Equal(steps.Values.Order(), steps.Values);
        Assert.Equal(QmmReader.ReadTexts(quest).Count, steps.Values[^1]);

        static void InterlockedMax(ref int place, int value)
        {
            int seen = Volatile.Read(ref place);
            while (seen < value && Interlocked.CompareExchange(ref place, value, seen) is var now && now != seen)
                seen = now;
        }
    }

    [Fact]
    public async Task Cancelling_ends_the_texts_that_run()
    {
        using CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        FakeTranslator translator = new(Translate)
        {
            Before = async token =>
            {
                await source.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new QuestTranslator(translator).TranslateAsync(Quest(Sentence), cancellationToken: source.Token)
        );
    }

    [Theory]
    [InlineData("test4.qm")]
    [InlineData("test6.qmm")]
    public async Task A_damaged_quest_is_refused_before_a_text_is_sent(string name)
    {
        byte[] file = QuestFixtures.Load(name);
        FakeTranslator translator = new(Translate);
        QuestTranslator quests = new(translator);

        foreach (byte[] damaged in new[] { [], file[..3], file[..^1], [.. file, 0], [0, .. file] })
            await Assert.ThrowsAsync<ResFormatException>(() => quests.TranslateAsync(damaged, cancellationToken: Token));

        Assert.Empty(translator.Texts);
    }

    [Fact]
    public void At_least_one_text_has_to_run_at_a_time() =>
        Assert.Throws<ArgumentException>(() =>
            new QuestTranslator(new FakeTranslator(Translate), new QuestTranslatorOptions { MaxParallel = 0 })
        );

    private static byte[] Quest(params string[] texts)
    {
        QuestLocation location = new() { Id = 1, Type = QuestLocationType.Start };
        location.Texts.AddRange(texts.Select(text => new QuestLocationText { Text = text }));
        QuestDocument quest = new();
        quest.Locations.Add(location);
        return QuestWriter.Write(quest);
    }

    private static List<string> TextsOf(QuestTranslation translation) =>
        [.. QuestReader.Read(translation.Data).Locations[0].Texts.Select(text => text.Text!)];

    // Latin letters of the same number, so that no sign of a bad translation is found.
    private static string Translate(string text) =>
        string.Concat(text.Select(letter => letter is >= '\u0400' and <= '\u052F' ? (char)('a' + letter % 26) : letter));

    private sealed class FakeTranslator(Func<string, string?> translate, Func<string, string?>? fail = null) : ITranslator
    {
        internal ConcurrentQueue<string> Texts { get; } = [];

        internal (Languages Source, Languages Target) Pair { get; private set; }

        internal Func<CancellationToken, Task> Before { get; init; } = _ => Task.CompletedTask;

        public ILanguageCodeMapper LanguageCodeMapper { get; } = new IsoLanguageCodeMapper();

        public async Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default)
        {
            Texts.Enqueue(input.SourceText);
            Pair = (input.SourceLanguage, input.TargetLanguage);
            await Before(cancellationToken);
            return new TranslationResult(
                input.SourceLanguage,
                input.TargetLanguage,
                input.SourceText,
                translate(input.SourceText),
                fail?.Invoke(input.SourceText)
            );
        }
    }

    private sealed class Steps : IProgress<int>
    {
        internal List<int> Values { get; } = [];

        public void Report(int value) => Values.Add(value);
    }
}
