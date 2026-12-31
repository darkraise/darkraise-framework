using Darkraise.Inference;
using Darkraise.Inference.Tokenization;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterTokenization(List<Check> checks) =>
        checks.Add(
            new("Inference/Tokenization", "texts become the tokens of sentencepiece, markers stay whole, sentences end", Tokenize)
        );

    private static void Tokenize(CheckContext context)
    {
        MarianTokenizer tokenizer = MarianTokenizer.Open(ReadTokenizerFile, InferenceLimits.Default);
        MarianTokenizer english = MarianTokenizer.Open(
            name => ReadTokenizerFile(name == "source.spm" ? "target.spm" : name),
            InferenceLimits.Default
        );

        // From expected.json of the corpus, which sentencepiece wrote. The second is written with letters and spaces that the
        // character map changes.
        foreach (
            (string text, int[] expected) in new (string, int[])[]
            {
                ("Утром мы пьём чай на кухне.", [313, 1, 273, 264, 484, 302, 504, 304, 310, 226, 543, 490, 478, 6, 0]),
                (
                    "  Утром\u00A0мы пьём\tчай на\u3000кухне．",
                    [313, 1, 273, 264, 484, 302, 504, 304, 310, 226, 543, 490, 478, 6, 0]
                ),
            }
        )
        {
            int[] tokens = tokenizer.Encode(text);
            context.Require(tokens.SequenceEqual(expected), $"'{text}' gave the tokens {string.Join(' ', tokens)}");
        }

        int marker = tokenizer.Markers["⦃V0⦄"];
        context.Require(
            !tokenizer.Encode("⦃V0⦄ </s>")[..^1].Any(token => token == marker || token == tokenizer.EndToken),
            "text became a marker or the end"
        );
        MarianPart[] parts = [new("The cat and"), new("⦃V0⦄", marker), new("the day.")];
        List<MarianPart> written = tokenizer.Decode(english.Encode(parts));
        context.Require(written.SequenceEqual(parts), $"the tokens wrote {string.Join(" | ", written)}");

        const string sentences = "Он видел др. Иванова. ⦃V0⦄ ждёт… Уже?";
        string split = string.Join('|', SentenceSplitter.Split(sentences).Select(range => sentences[range]));
        context.Require(split == "Он видел др. Иванова.|⦃V0⦄ ждёт…|Уже?", $"the sentences are {split}");
    }

    private static byte[]? ReadTokenizerFile(string name)
    {
        using Stream? stream = typeof(InferenceChecks).Assembly.GetManifestResourceStream("marian." + name);
        if (stream is null)
            return null;
        byte[] file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
    }
}
