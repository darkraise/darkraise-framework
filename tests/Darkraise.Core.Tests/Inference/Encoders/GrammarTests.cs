using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;

namespace Darkraise.Tests.Inference.Encoders;

public sealed class GrammarTests : IDisposable
{
    private const string Sentence = "Дети играет во дворе, и мне нравиться на них смотреть.";

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-grammar-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sentences_with_an_error_become_what_they_were(bool quantizes)
    {
        using GrammarTagger tagger = GrammarTagger.Load(EncoderCorpus.Folder("gector"), options =>
            (options.Threads, options.QuantizeWeights) = (3, quantizes)
        );
        JsonElement[] cases = [.. EncoderCorpus.Model("gector").List("corrections")];
        string[] texts = [.. cases.Select(entry => entry.Text("text"))];

        IReadOnlyList<IReadOnlyList<TextEdit>> edits = await tagger.CorrectAsync(
            texts,
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Contains(edits, found => found.Count == 0);
        for (int i = 0; i < cases.Length; i++)
        {
            Assert.Equal(cases[i].Text("corrected"), Apply(texts[i], edits[i]));
            Assert.All(edits[i], edit => Assert.InRange(edit.Probability, 0.6f, 1));
        }
    }

    [Fact]
    public async Task Places_are_those_of_the_text_as_it_was_given()
    {
        using GrammarTagger tagger = GrammarTagger.Load(EncoderCorpus.Folder("gector"));
        JsonElement entry = EncoderCorpus
            .Model("gector")
            .List("corrections")
            .First(one => one.Text("text").Contains("атся", StringComparison.Ordinal));
        string text = entry.Text("text"),
            corrected = entry.Text("corrected");
        int place = text.IndexOf("атся", StringComparison.Ordinal);
        // Marks that nobody sees before and in the wrong word, two spaces, and no full stop.
        string hidden = $"\uFEFF  {text[..place]}\u00AD{text[place..].TrimEnd('.')} ";

        IReadOnlyList<TextEdit> edits = (
            await tagger.CorrectAsync([hidden], cancellationToken: TestContext.Current.CancellationToken)
        )[0];

        TextEdit edit = Assert.Single(edits);
        Assert.Contains('\u00AD', hidden.AsSpan(edit.Start, edit.Length).ToArray());
        Assert.Equal($"\uFEFF  {corrected.TrimEnd('.')} ", Apply(hidden, edits));
    }

    [Fact]
    public async Task The_options_decide_how_much_is_corrected()
    {
        using GrammarTagger tagger = GrammarTagger.Load(EncoderCorpus.Folder("gector"));
        string text = EncoderCorpus
            .Model("gector")
            .List("corrections")
            .First(entry => entry.Text("text") != entry.Text("corrected"))
            .Text("text");

        Assert.NotEmpty(await Correct(new GrammarOptions { MaxPasses = 1 }));
        Assert.Empty(await Correct(new GrammarOptions { KeepBonus = 1 }));
        Assert.Empty(await Correct(new GrammarOptions { MinimumProbability = 1 }));
        Assert.Empty(
            (await tagger.CorrectAsync(["", " "], cancellationToken: TestContext.Current.CancellationToken)).SelectMany(e => e)
        );
        foreach (
            GrammarOptions wrong in new GrammarOptions[]
            {
                new() { MaxPasses = 0 },
                new() { MaxPasses = 21 },
                new() { MinimumProbability = 1.5f },
                new() { KeepBonus = float.NaN },
            }
        )
            await Assert.ThrowsAsync<ArgumentException>(() => Correct(wrong));

        async Task<IReadOnlyList<TextEdit>> Correct(GrammarOptions options) =>
            (await tagger.CorrectAsync([text], options, TestContext.Current.CancellationToken))[0];
    }

    [Theory]
    [InlineData("a b", "$KEEP $APPEND_, $KEEP", "a|,|b")]
    [InlineData("a b", "$APPEND_well $KEEP $APPEND_, yes", "well|a|b|,|yes")]
    [InlineData("a b c", "$KEEP $DELETE $REPLACE_x-y $KEEP", "x|-|y|c")]
    [InlineData("a b c", "$KEEP $MERGE_SPACE $DELETE $KEEP", "ac")]
    [InlineData("что то", "$KEEP $MERGE_HYPHEN $KEEP", "что|-|то")]
    [InlineData("a b", "$KEEP $KEEP $MERGE_SPACE", "a|b")]
    [InlineData("не Большой", "$KEEP $MERGE_SPACE $TRANSFORM_CASE_LOWER", "небольшой")]
    [InlineData("дом ёж", "$KEEP $TRANSFORM_CASE_CAPITAL $TRANSFORM_CASE_UPPER", "Дом|ЁЖ")]
    [InlineData("новый дом", "$KEEP $TRANSFORM_SUF_ый_ого $TRANSFORM_SUF__а", "нового|дома")]
    [InlineData("новый дом", "$KEEP $TRANSFORM_SUF_ая_ого $TRANSFORM_SUF_x", "новый|дом")]
    [InlineData("нравиться учится", "$KEEP $TRANSFORM_SWAP_1_ться_тся $TRANSFORM_SWAP_1_тся_ться", "нравится|учиться")]
    [InlineData("банан Банан", "$KEEP $TRANSFORM_SWAP_2_ан_ок $TRANSFORM_SWAP_1_б_к", "банок|Канан")]
    [InlineData("банан банан", "$KEEP $TRANSFORM_SWAP_3_ан_ок $TRANSFORM_SWAP_0_б_к", "банан|банан")]
    [InlineData("строит дом", "$KEEP $TRANSFORM_VERB_sg_pl $TRANSFORM_VERB_sg_pl", "строят|дом")]
    [InlineData("cat cats", "$KEEP $TRANSFORM_AGREEMENT_PLURAL $TRANSFORM_AGREEMENT_SINGULAR", "cats|cat")]
    [InlineData("a b", "$KEEP @@UNKNOWN@@ $TRANSFORM_NOTHING", "a|b")]
    [InlineData("the friend s", "$KEEP $KEEP $APPEND_l' $KEEP", "the|friend|l's")]
    public void A_label_changes_its_word(string words, string labels, string expected)
    {
        GrammarRules rules = ReadRules();
        GrammarWord[] before = [.. words.Split(' ').Select((word, i) => new GrammarWord(word, i + 1))];

        List<GrammarWord> after = rules.Apply(before, [.. SplitLabels(labels)]);

        Assert.Equal(expected, string.Join('|', after.Select(word => word.Text)));

        // A label can have a space in it.
        static IEnumerable<string> SplitLabels(string labels) =>
            labels.Replace(", yes", ",_yes").Split(' ').Select(l => l.Replace(",_yes", ", yes"));
    }

    [Fact]
    public void Words_keep_the_number_of_the_word_they_came_from()
    {
        List<GrammarWord> after = ReadRules()
            .Apply([new("a", 1), new("b", 2), new("c", 4)], ["$KEEP", "$MERGE_SPACE", "$KEEP", "$REPLACE_d, e"]);

        Assert.Equal([new("ab", 1), new("d", 4), new(",", 4), new("e", 4)], after);
    }

    [Fact]
    public void Articles_that_the_model_was_trained_with_apart_are_cut_off()
    {
        GrammarRules rules = ReadRules(
            """{"stripTrailingTerminator":true,"stripTerminators":".","elision":{"nonElidingArticles":["il"]}}"""
        );

        Assert.Equal((".", false), (rules.Terminators, rules.AddsStop));
        Assert.Equal(["il", "uomo", "l'amico", "il'bar", "Il'Angelo"], rules.ShownWords("il'uomo l'amico il'bar Il'Angelo"));
    }

    [Theory]
    [InlineData("d_id2label", "{\"0\":\"$INCORRECT\"}", "1 labels for whether a word is right")]
    [InlineData("incorrect_label", "\"$WRONG\"", "no label '$WRONG'")]
    [InlineData("keep_label", "\"$STAY\"", "no label '$STAY'")]
    public void Labels_that_do_not_fit_are_refused(string name, string value, string message)
    {
        EncoderCorpus.CopyWith("gector", _folder, (name, value));
        Assert.Contains(message, Assert.Throws<MalformedFileException>(() => GrammarTagger.Load(_folder)).Message);
    }

    [Theory]
    [InlineData("gector-meta.json", "{", "gector-meta.json of the model is damaged")]
    [InlineData("gector-meta.json", "{\"defaults\":{\"min_error_prob\":1e99}}", "min_error_prob that is no number")]
    [InlineData("language-rules.json", "[1", "language-rules.json of the model is damaged")]
    [InlineData("language-rules.json", "[1]", "language-rules.json of the model is no JSON object")]
    [InlineData("language-rules.json", """{"nonElidingArticles":["\ud800"]}""", "language-rules.json of the model is damaged")]
    public void Damaged_rules_are_refused(string file, string content, string message)
    {
        EncoderCorpus.CopyWith("gector", _folder);
        File.WriteAllText(Path.Combine(_folder, file), content);
        Assert.Contains(message, Assert.Throws<MalformedFileException>(() => GrammarTagger.Load(_folder)).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "ModelFiles")]
    public async Task The_published_model_corrects_as_its_script_does(bool quantizes)
    {
        string? models = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(models), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        using GrammarTagger tagger = GrammarTagger.Load(Path.Combine(models, "gector-bert-ru"), options =>
            options.QuantizeWeights = quantizes
        );

        IReadOnlyList<TextEdit> edits = (
            await tagger.CorrectAsync([Sentence], cancellationToken: TestContext.Current.CancellationToken)
        )[0];

        Assert.Equal([(5, 6, "играют"), (28, 9, "нравится")], edits.Select(edit => (edit.Start, edit.Length, edit.Replacement)));
        Assert.Equal("Дети играют во дворе, и мне нравится на них смотреть.", Apply(Sentence, edits));
    }

    private static string Apply(string text, IReadOnlyList<TextEdit> edits) =>
        edits.Reverse().Aggregate(text, (now, edit) => now.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Replacement));

    private GrammarRules ReadRules(string? language = null)
    {
        EncoderCorpus.CopyWith("gector", _folder);
        if (language is not null)
            File.WriteAllText(Path.Combine(_folder, "language-rules.json"), language);
        using StoredModel stored = StoredModel.Open(_folder, InferenceLimits.Default, TestContext.Current.CancellationToken);
        return GrammarRules.Read(stored);
    }
}
