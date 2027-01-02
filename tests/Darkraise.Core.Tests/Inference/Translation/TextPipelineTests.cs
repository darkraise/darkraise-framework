using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Running;
using Darkraise.Inference.Translation;
using Darkraise.Translation;

namespace Darkraise.Tests.Inference.Translation;

public sealed class TextPipelineTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tokens_go_through_the_model_as_markers()
    {
        ScriptedModel model = new(_ => "The⦃T0⦄house⦃T1⦄of⦃V1⦄and⦃V0⦄.");
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);

        MarianTranslation result = await pipeline.TranslateAsync(" <clr>Дом<clrEnd> для <Player> и <Player>. ", Token);

        Assert.Equal(" The <clr>house<clrEnd> of <Player> and <Player>. ", result.Text);
        Assert.Equal((null, -0.5, false), (result.Error, result.Score, result.WasSplit));
        Assert.Equal("⦃T0⦄Дом⦃T1⦄для⦃V0⦄и⦃V1⦄.", Assert.Single(model.Texts));
        SearchRequest request = Assert.Single(model.Requests);
        Assert.Equal([549, 550], request.Tags);
        Assert.Equal([553, 554], request.Values);
        Assert.Equal(ScriptedModel.Sizes.LimitFor(request.Source.Length), request.Limit);
        Assert.False(request.BansRepetition);
    }

    [Fact]
    public async Task Lines_are_translated_alone_and_what_has_no_letters_stays()
    {
        ScriptedModel model = new(text => text.Length > 4 ? "house" : "day");
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);

        MarianTranslation lines = await pipeline.TranslateAsync("\tДом стоит.\r\n\r\n 12 <Player> …\nДом\n", Token);
        MarianTranslation[] others =
        [
            .. await pipeline.TranslateManyAsync(["", "  ", "<Player>", "100 % {[p1] + 2}"], null, Token),
        ];

        Assert.Equal("\thouse\r\n\r\n 12 <Player> …\nday\n", lines.Text);
        Assert.False(lines.WasSplit);
        Assert.Equal(["", "  ", "<Player>", "100 % {[p1] + 2}"], others.Select(result => result.Text));
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task A_line_break_inside_a_token_cuts_nothing()
    {
        ScriptedModel model = new(_ => "house⦃V0⦄");

        MarianTranslation result = await model.Pipeline(SpaceRangerText.Configure).TranslateAsync("Дом {[p1] +\n2}\n", Token);

        Assert.Equal("house {[p1] +\n2}\n", result.Text);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task A_term_as_a_whole_needs_no_model()
    {
        ScriptedModel model = new(_ => "The house.");
        TextPipeline pipeline = model.Pipeline(o => o.Glossary = [new("Рейнджер", "Ranger"), new(" 7\nдней ", "7 days")]);

        IReadOnlyList<MarianTranslation> results = await pipeline.TranslateManyAsync(
            [" Рейнджер ", "Рейнджер\nДом.", "7\nдней", "рейнджер"],
            null,
            Token
        );

        Assert.Equal([" Ranger ", "Ranger\nThe house.", "7 days", "The house."], results.Select(result => result.Text));
        Assert.Equal(0, results[0].Score);
        Assert.Equal(-0.5, results[1].Score);
        Assert.Equal(2, model.Requests.Count);
        foreach (GlossaryTerm empty in new GlossaryTerm[] { new(" ", "x"), new("Дом", "") })
            Assert.Throws<ArgumentException>(() => model.Pipeline(o => o.Glossary = [empty]));
    }

    [Fact]
    public async Task A_category_stands_before_every_text()
    {
        ScriptedModel model = new(_ => "The house.");

        MarianTranslation result = await model.Pipeline(o => o.Category = "dialog").TranslateAsync("Дом.", Token);

        Assert.Equal("The house.", result.Text);
        Assert.StartsWith("⦃#dialog⦄", Assert.Single(model.Texts));
        Assert.Empty(Assert.Single(model.Requests).Values);
        ArgumentException e = Assert.Throws<ArgumentException>(() => model.Pipeline(o => o.Category = "quest"));
        Assert.Contains("'quest', only dialog, ui.", e.Message);
        Assert.Throws<ArgumentException>(() => new ScriptedModel(_ => "", "base").Pipeline(o => o.Category = "ui"));
    }

    [Fact]
    public async Task A_text_can_have_a_category_of_its_own()
    {
        ScriptedModel model = new(_ => "The house.");
        TextPipeline pipeline = model.Pipeline(o => o.Category = "dialog");

        await pipeline.TranslateManyAsync([new("Дом."), new MarianText("Дом.") { Category = "ui" }], null, Token);

        Assert.Equal(["⦃#dialog⦄", "⦃#ui⦄"], model.Texts.Select(text => text[..(text.IndexOf('⦄') + 1)]));
        Assert.Throws<ArgumentException>(() => pipeline.Validate(new("Дом.") { Category = "quest" }));
    }

    [Fact]
    public async Task Parts_with_a_known_translation_go_through_the_model_as_values()
    {
        ScriptedModel model = new(_ => "The⦃V1⦄of⦃V0⦄.");
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);
        MarianText text = new("<Player> и дом ждут.") { Known = [new(11, 3, "old house")] };

        MarianTranslation result = Assert.Single(await pipeline.TranslateManyAsync([text], null, Token));

        Assert.Equal("The old house of <Player>.", result.Text);
        Assert.Equal("⦃V0⦄и⦃V1⦄ждут.", Assert.Single(model.Texts));
    }

    [Theory]
    [InlineData("markers")]
    [InlineData("base")]
    public async Task Known_translations_also_stand_where_the_model_reads_nothing(string id)
    {
        ScriptedModel model = new(_ => "house⦃V0⦄", id);
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);
        MarianText text = new("Дом - <0>\nДом") { Known = [new(0, 3, "House"), new(10, 3, "Home")] };

        MarianTranslation result = Assert.Single(await pipeline.TranslateManyAsync([text], null, Token));

        Assert.Equal("House - <0>\nHome", result.Text);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task A_model_without_markers_gets_known_translations_between_its_parts()
    {
        ScriptedModel model = new(_ => "day", "base");
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);
        MarianText text = new("День и дом, день.") { Known = [new(7, 3, "house")] };
        MarianText edges = new("День (дом), <0>: день!<br>День") { Known = [new(6, 3, "house")] };

        MarianTranslation[] results = [.. await pipeline.TranslateManyAsync([text, edges], null, Token)];

        Assert.Equal("day house day", results[0].Text);
        Assert.Equal("day house), <0> day<br>day", results[1].Text);
    }

    [Fact]
    public async Task Known_parts_lie_in_the_text_and_alone()
    {
        TextPipeline pipeline = new ScriptedModel(_ => "house").Pipeline(SpaceRangerText.Configure);

        foreach ((int start, int length) in new[] { (-1, 2), (0, 0), (2, 2), (3, 1), (1, int.MaxValue) })
            Assert.Throws<ArgumentException>(() => pipeline.Validate(new("Дом") { Known = [new(start, length, "x")] }));
        Assert.Throws<ArgumentException>(() => pipeline.Validate(new("Дом") { Known = [new(1, 2, "x"), new(0, 2, "y")] }));
        MarianText onTag = new("Дом <Player>") { Known = [new(0, 6, "x")] };
        pipeline.Validate(onTag);
        MarianTranslation result = Assert.Single(await pipeline.TranslateManyAsync([onTag], null, Token));
        Assert.Contains("tag or value", result.Error);
    }

    [Theory]
    [InlineData("Ещё 59 дней.", "The day.", "⦃V0⦄day.", "59 day.")]
    [InlineData("Ещё 59 дней.", "The day.", "day.", "The day.")]
    [InlineData("<Player>, 7 и 10 000.", "⦃V0⦄, and.", "⦃V0⦄, ⦃V1⦄and⦃V2⦄.", "<Player>, 7 and 10 000.")]
    [InlineData("Ещё 5-й день.", "day.", null, "day.")]
    public async Task A_number_that_the_model_lost_is_repaired(string text, string first, string? second, string expected)
    {
        int calls = 0;
        ScriptedModel model = new(_ => calls++ == 0 ? first : second);

        MarianTranslation result = await model.Pipeline(SpaceRangerText.Configure).TranslateAsync(text, Token);

        Assert.Equal(expected, result.Text);
        Assert.Equal(second is null ? 1 : 2, calls);
    }

    [Fact]
    public async Task A_number_of_a_known_translation_is_not_one_that_the_model_wrote()
    {
        int calls = 0;
        ScriptedModel model = new(_ => calls++ == 0 ? "⦃V0⦄day" : "⦃V0⦄⦃V1⦄day");
        MarianText text = new("Ещё 59 дом") { Known = [new(7, 3, "House 59")] };

        MarianTranslation result = Assert.Single(await model.Pipeline().TranslateManyAsync([text], null, Token));

        Assert.Equal("59 House 59 day", result.Text);
    }

    [Theory]
    [InlineData("День 😀 ★ € .", "⦃V0⦄⦃V1⦄⦃V2⦄day", "😀 ★ € day")]
    [InlineData("День 👍🏽👩‍🚀❤️.", "day⦃V0⦄.", "day 👍🏽👩‍🚀❤️.")]
    [InlineData("День 😀.", "day.", "The day.")]
    [InlineData("День 59 😀 ★ € ©.", "day 59⦃V0⦄.", "The day.")]
    [InlineData("Де\u0301нь.", "day.", "The day.")]
    public async Task Signs_that_the_vocabulary_lacks_go_through_the_model_as_values(string text, string second, string expected)
    {
        int calls = 0;
        ScriptedModel model = new(_ => calls++ == 0 ? "The day." : second);

        MarianTranslation result = await model.Pipeline().TranslateAsync(text, Token);

        Assert.Equal(expected, result.Text);
    }

    [Fact]
    public void A_long_text_is_prepared_on_another_thread()
    {
        long shortOne = AllocatedByCaller(150);
        long longOne = AllocatedByCaller(1000);

        Assert.InRange(longOne, 0, shortOne / 4);

        // What the caller's thread allocates before the search. The search itself may run there after either text.
        static long AllocatedByCaller(int sentences)
        {
            ScriptedModel model = new(_ => "house");
            Thread? caller = null;
            long before = 0,
                allocated = -1;
            TextPipeline pipeline = model.Pipeline(requests =>
            {
                allocated = Thread.CurrentThread == caller ? GC.GetAllocatedBytesForCurrentThread() - before : 0;
                return [.. requests.Select(request => Task.FromResult(model.Answer(request)))];
            });
            string text = string.Concat(Enumerable.Repeat("Дом. ", sentences));
            caller = new Thread(() =>
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                pipeline.TranslateAsync(text, Token).GetAwaiter().GetResult();
            });

            caller.Start();
            caller.Join();
            return allocated;
        }
    }

    [Fact]
    public async Task A_long_text_is_cut_at_sentences()
    {
        ScriptedModel model = new(text => string.Join(' ', Enumerable.Repeat("house.", text.Count(c => c == '.'))));
        string source = string.Join("  ", Enumerable.Repeat("Дети строят дом из песка.", 40));

        MarianTranslation result = await model.Pipeline().TranslateAsync(source, Token);

        Assert.Equal(40, Regex.Count(result.Text!, "house\\."));
        Assert.True(result.WasSplit);
        Assert.InRange(model.Requests.Count, 2, 39);
        Assert.All(model.Requests, request => Assert.InRange(request.Source.Length, 60, 120));
        Assert.All(model.Texts, text => Assert.EndsWith("песка.", text));
    }

    [Theory]
    [InlineData("слово, ", 200)]
    [InlineData("слово ", 200)]
    [InlineData("слово", 200)]
    [InlineData("<Player>и", 30)]
    [InlineData("<br><Player>и", 30)]
    [InlineData("ﷺ", 40)]
    public async Task A_text_without_sentences_is_cut_too(string piece, int count)
    {
        ScriptedModel model = new(text => "The house" + string.Concat(Regex.Matches(text, "⦃..⦄").Select(match => match.Value)));
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);
        string source = string.Concat(Enumerable.Repeat(piece, count));

        MarianTranslation result = await pipeline.TranslateAsync(source, Token);

        Assert.Null(result.Error);
        Assert.True(result.WasSplit);
        Assert.Equal(model.Requests.Count, Regex.Count(result.Text!, "The house"));
        Assert.Equal(Regex.Count(source, "<Player>"), Regex.Count(result.Text!, "<Player>"));
        Assert.All(model.Requests, request =>
        {
            Assert.InRange(request.Source.Length, 2, 120);
            Assert.InRange(request.Tags.Count, 0, 4);
            Assert.InRange(request.Values.Count, 0, 4);
        });
    }

    [Theory]
    [InlineData("I see ⦃T0⦄ the ⦃T1⦄ house")]
    [InlineData("I see ⦃T0⦄ the ⦃T1⦄ house ⦃V0⦄ ⦃V0⦄")]
    [InlineData("I see ⦃T1⦄ the ⦃T0⦄ house ⦃V0⦄")]
    [InlineData("I see ⦃T0⦄ the ⦃T1⦄ house ⦃V0⦄ ⦃V1⦄")]
    [InlineData("⦃T0⦄⦃T1⦄⦃V0⦄")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_model_that_changes_markers_or_never_ends_gives_an_error(string? answer)
    {
        ScriptedModel model = new(_ => answer);

        MarianTranslation result = await model
            .Pipeline(SpaceRangerText.Configure)
            .TranslateAsync("Вижу <clr>дом<clrEnd> <Player>", Token);

        Assert.Null(result.Text);
        Assert.NotNull(result.Error);
        // The second try bans repetition, and the third one reads what stands between the tags.
        Assert.Equal([false, true, true, true], model.Requests.Select(request => request.BansRepetition));
    }

    [Fact]
    public async Task A_token_that_the_model_writes_as_text_is_one_too_many()
    {
        ScriptedModel model = new(text => text.Contains('⦃') ? "the house⦃V0⦄" : "the house");
        TextPipeline pipeline = model.Pipeline(o => o.Placeholders = new Regex("<Player>|house"));

        MarianTranslation[] results = [.. await pipeline.TranslateManyAsync(["Дом <Player>", "Дом"], null, Token)];

        Assert.All(results, result => Assert.Contains("did not keep the tags and values", result.Error));
    }

    [Fact]
    public async Task No_success_has_other_tokens_than_its_text()
    {
        Random random = new(7);
        string[] marks = ["⦃T0⦄", "⦃T1⦄", "⦃V0⦄", "⦃V1⦄", "⦃V2⦄"];
        // Copies what it reads, and now and then drops, doubles, exchanges or invents a marker.
        ScriptedModel model = new(text =>
        {
            List<string> parts = [.. Regex.Split(text, "(⦃..⦄)")];
            int at = random.Next(parts.Count),
                other = random.Next(parts.Count);
            switch (random.Next(6))
            {
                case 0:
                    parts.RemoveAt(at);
                    break;
                case 1:
                    parts.Insert(other, parts[at]);
                    break;
                case 2:
                    (parts[at], parts[other]) = (parts[other], parts[at]);
                    break;
                case 3:
                    parts.Insert(at, random.GetItems(marks, 1)[0]);
                    break;
            }

            return string.Concat(parts);
        });
        string[] tokens = ["<clr>", "<clrEnd>", "<br>", "<Player>", "<Ranger>", "[p1]", "[d1:<clr>]"];
        string[] words = ["house. ", "the day ", "and", ", "];
        string[] texts =
        [
            .. Enumerable.Range(0, 400).Select(_ => "The house " + string.Concat(random.GetItems([.. tokens, .. words], 9))),
        ];

        IReadOnlyList<MarianTranslation> results = await model
            .Pipeline(SpaceRangerText.Configure)
            .TranslateManyAsync(texts, null, Token);

        Assert.InRange(results.Count(result => result.Text is not null), 50, 399);
        foreach ((string text, MarianTranslation result) in texts.Zip(results).Where(pair => pair.Second.Text is not null))
        {
            string[] wanted = [.. SpaceRangerText.ProtectedText.Matches(text).Select(match => match.Value)],
                written = [.. SpaceRangerText.ProtectedText.Matches(result.Text!).Select(match => match.Value)];
            Assert.Equal(wanted.Order(StringComparer.Ordinal), written.Order(StringComparer.Ordinal));
            Assert.Equal(wanted.Where(tokens[..3].Contains), written.Where(tokens[..3].Contains));
        }
    }

    [Fact]
    public async Task A_text_that_failed_is_translated_by_sentences()
    {
        ScriptedModel model = new(text =>
            text.Contains("дом", StringComparison.Ordinal) && text.Contains("день", StringComparison.Ordinal) ? null
            : text.Contains('⦃') ? "The house⦃V0⦄."
            : "The day."
        );

        MarianTranslation result = await model
            .Pipeline(SpaceRangerText.Configure)
            .TranslateAsync("Это дом <Player>.  100 %. Это день.", Token);

        Assert.Equal(("The house <Player>.  100 %. The day.", null, true), (result.Text, result.Error, result.WasSplit));
        Assert.Equal([false, true, true], model.Requests.Select(request => request.BansRepetition));
    }

    [Fact]
    public async Task Lines_that_end_with_tags_are_translated_alone_when_their_sentence_failed()
    {
        ScriptedModel model = new(text =>
            text.Contains("⦃T", StringComparison.Ordinal) ? null
            : text.Contains('⦃') ? "The house⦃V0⦄"
            : "The day."
        );

        MarianTranslation result = await model
            .Pipeline(SpaceRangerText.Configure)
            .TranslateAsync("Это день. Дом <1><br> Дом: <2> <BR>-----<br>Дом <3><br>", Token);

        Assert.Equal(
            ("The day. The house <1><br> The house <2> <BR>-----<br>The house <3><br>", null, true),
            (result.Text, result.Error, result.WasSplit)
        );
        // The sentence that succeeded in the second try is not read again.
        Assert.Equal([false, true, true, true, true, true], model.Requests.Select(request => request.BansRepetition));
    }

    [Fact]
    public async Task A_sentence_without_tags_that_failed_twice_is_not_read_a_third_time()
    {
        ScriptedModel model = new(text => text.Contains("ень", StringComparison.Ordinal) ? null : "The⦃T0⦄house.");

        MarianTranslation result = await model
            .Pipeline(SpaceRangerText.Configure)
            .TranslateAsync("Это <br>день. Это день.", Token);

        Assert.NotNull(result.Error);
        Assert.Equal(3, model.Requests.Count);
    }

    [Fact]
    public async Task A_failure_of_the_model_or_of_a_pattern_is_an_error_of_the_text()
    {
        ScriptedModel model = new(_ => "x");
        int calls = 0;
        TextPipeline broken = model.Pipeline(requests =>
        {
            calls++;
            return [.. requests.Select(_ => Task.FromResult(new SearchResult([], "The model failed: lost")))];
        });
        TextPipeline slow = model.Pipeline(o =>
            o.Placeholders = new Regex("(а+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(20))
        );

        MarianTranslation failed = await broken.TranslateAsync("Дом.", Token);
        IReadOnlyList<MarianTranslation> late = await slow.TranslateManyAsync([new string('а', 60) + "б", "Дом."], null, Token);

        Assert.Equal((null, "The model failed: lost"), (failed.Text, failed.Error));
        Assert.Equal(1, calls);
        Assert.NotNull(late[0].Error);
        Assert.Equal("x", late[1].Text);
    }

    [Fact]
    public async Task A_model_without_markers_gets_the_text_between_the_tokens()
    {
        ScriptedModel model = new(text => text.Contains("дом", StringComparison.Ordinal) ? "the house" : "the day", "base");
        TextPipeline pipeline = model.Pipeline(SpaceRangerText.Configure);

        MarianTranslation result = await pipeline.TranslateAsync("<clr>Это дом<clrEnd>, <Player> и день", Token);

        Assert.False(pipeline.KnowsMarkers);
        Assert.Equal("<clr>the house<clrEnd>, <Player> the day", result.Text);
        Assert.False(result.WasSplit);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task Calls_at_the_same_time_share_batches()
    {
        ScriptedModel model = new(_ => "The house.");
        using ManualResetEventSlim go = new();
        int batches = 0;
        using BatchQueue queue = new(
            (work, stop) =>
            {
                batches++;
                IReadOnlyList<WorkItem<SearchRequest, SearchResult>> first = work.Take(_ => true);
                go.Wait(TimeSpan.FromSeconds(60), stop);
                foreach (WorkItem<SearchRequest, SearchResult> item in first.Concat(work.Take(_ => true)))
                    item.Finish(model.Answer(item.Request));
            },
            ScriptedModel.Sizes
        );
        TextPipeline pipeline = model.Pipeline(queue.Add);

        Task<MarianTranslation>[] calls =
        [
            .. Enumerable.Range(1, 32).Select(i => pipeline.TranslateAsync($"Дом{new string('!', i)}", Token)),
        ];
        go.Set();
        MarianTranslation[] results = await Task.WhenAll(calls);

        Assert.All(results, result => Assert.Equal("The house.", result.Text));
        Assert.Equal(1, batches);
    }

    [Fact]
    public async Task Many_texts_keep_their_order_and_report_each_one()
    {
        ScriptedModel model = new(text => text.Contains("ень") ? null : "The house.");
        Reports reports = new();

        IReadOnlyList<MarianTranslation> results = await model
            .Pipeline()
            .TranslateManyAsync(["День", "Дом", "3", "День и дом"], reports, Token);

        Assert.Equal([null, "The house.", "3", null], results.Select(result => result.Text));
        Assert.Equal([1, 2, 3, 4], reports.Values);
        Assert.Empty(await model.Pipeline().TranslateManyAsync([], reports, Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.Pipeline().TranslateManyAsync(["Дом"], null, new CancellationToken(canceled: true))
        );
    }

    private sealed class Reports : IProgress<int>
    {
        internal List<int> Values { get; } = [];

        public void Report(int value) => Values.Add(value);
    }
}
