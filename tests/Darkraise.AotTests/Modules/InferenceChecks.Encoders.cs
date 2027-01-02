using System.Reflection;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Evaluation;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterEncoders(List<Check> checks)
    {
        checks.Add(new("Inference", "texts and words get the labels of transformers", LabelTexts));
        checks.Add(new("Inference", "the grammar of a sentence is corrected by a model in ONNX", CorrectGrammar));
        checks.Add(new("Inference/Evaluation", "translations and labels are measured", Measure));
    }

    private static void LabelTexts(CheckContext context)
    {
        const string text = "Библиотека закрыта по понедельникам.";
        using TextClassifier classifier = TextClassifier.Load(WriteModel(context, "bert-texts"), options =>
            (options.Threads, options.QuantizeWeights) = (2, false)
        );
        Classification label = classifier.ClassifyAsync([text]).GetAwaiter().GetResult()[0];
        context.Require(
            label.Label == "angry" && MathF.Abs(label.Probability - 0.9322463f) < 1e-3f,
            $"the text is {label.Label} with {label.Probability}"
        );

        string folder = WriteModel(context, "xlm-roberta-words");
        using TokenTagger tagger = TokenTagger.Load(folder, options => (options.Threads, options.QuantizeWeights) = (2, false));
        string words = string.Join(' ', tagger.TagAsync([text]).GetAwaiter().GetResult()[0].Select(word => word.Label));
        context.Require(words == "I-LOC I-LOC I-LOC I-LOC I-LOC", $"the words are {words}");

        string? message = null;
        try
        {
            TextClassifier.Load(folder).Dispose();
        }
        catch (UnsupportedFormatException e)
        {
            message = e.Message;
        }

        context.Require(message?.Contains(nameof(TokenTagger)) == true, $"a model for words as one for texts: {message}");
    }

    private static void CorrectGrammar(CheckContext context)
    {
        using GrammarTagger tagger = GrammarTagger.Load(WriteModel(context, "gector"), options => options.Threads = 2);
        // A soft hyphen in the wrong word, and a letter whose accent is a character of its own.
        const string text = "В этои\u0306 реке водится рыба, но купа\u00ADтся здесь нельзя.";

        IReadOnlyList<TextEdit> edits = tagger.CorrectAsync([text]).GetAwaiter().GetResult()[0];

        context.Require(
            edits is [{ Start: 30, Length: 8, Replacement: "купаться", Probability: > 0.6f }],
            $"the edits are {string.Join(", ", edits)}"
        );
    }

    private static void Measure(CheckContext context)
    {
        double same = TranslationScores.Chrf(["The cat sat."], ["The cat sat."]),
            other = TranslationScores.Chrf(["The cat sat."], ["A dog ran."]);
        context.Require(same == 100 && other is > 0 and < 50, $"chrF is {same} and {other}");

        IReadOnlyList<LabelledSpan> spans = TaggingScores.FromTags([
            new TaggedWord(0, 4, "B-PER", 1),
            new TaggedWord(5, 3, "I-PER", 1),
            new TaggedWord(9, 2, "O", 1),
            new TaggedWord(12, 6, "B-LOC", 1),
        ]);
        SpanScore score = TaggingScores.Spans(
            [spans],
            [
                [new LabelledSpan(0, 8, "PER")],
            ]
        );
        context.Require(score is { Precision: 0.5, Recall: 1, Correct: 1 }, $"the score is {score}");
    }

    private static string WriteModel(CheckContext context, string id)
    {
        string folder = context.CreateTempDirectory();
        Assembly assembly = typeof(InferenceChecks).Assembly;
        foreach (
            string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(id + ".", StringComparison.Ordinal))
        )
        {
            using Stream stream = assembly.GetManifestResourceStream(name)!;
            byte[] file = new byte[stream.Length];
            stream.ReadExactly(file);
            context.WriteFile(folder, name[(id.Length + 1)..], file);
        }

        return folder;
    }
}
