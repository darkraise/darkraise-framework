using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.Tokenization;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    // Cut down from the files that models are published with. The numbers that the check expects are what tokenizers 0.23.3
    // gives for them.
    private const string BytePairs = """
        {
          "added_tokens": [{"id": 21, "content": "<|im_start|>", "special": true}],
          "normalizer": {"type": "NFC"},
          "pre_tokenizer": {"type": "Sequence", "pretokenizers": [
            {"type": "Split", "pattern": {"Regex": "(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\\r\\n\\p{L}\\p{N}]?\\p{L}+|\\p{N}| ?[^\\s\\p{L}\\p{N}]+[\\r\\n]*|\\s*[\\r\\n]+|\\s+(?!\\S)|\\s+"},
             "behavior": "Isolated", "invert": false},
            {"type": "ByteLevel", "add_prefix_space": false, "trim_offsets": false, "use_regex": false}]},
          "decoder": {"type": "ByteLevel", "add_prefix_space": false, "trim_offsets": false, "use_regex": false},
          "model": {"type": "BPE",
            "vocab": {"Ð": 0, "¹": 1, "¾": 2, "´": 3, "Ġ": 4, "<": 5, "|": 6, "i": 7, "m": 8, "_": 9, "start": 10, ">": 11,
              "Ð¹": 12, "ĠÐ¹": 13, "s": 14, "t": 15, "a": 16, "r": 17, "st": 18, "ar": 19, "art": 20},
            "merges": ["Ð ¹", "Ġ Ð¹", "s t", "a r", "ar t", "st art"]}
        }
        """;

    private const string Unigram = """
        {
          "added_tokens": [],
          "pre_tokenizer": {"type": "Metaspace", "replacement": "▁", "prepend_scheme": "always", "split": true},
          "decoder": {"type": "Metaspace", "replacement": "▁", "prepend_scheme": "always", "split": true},
          "model": {"type": "Unigram", "unk_id": 0,
            "vocab": [["<unk>", 0], ["▁", -3], ["й", -2], ["о", -2.5], ["йо", -4], ["▁йо", -6], ["д", -3]]}
        }
        """;

    private static void RegisterTokenization(List<Check> checks)
    {
        checks.Add(
            new("Inference/Tokenization", "texts become the tokens of sentencepiece, markers stay whole, sentences end", Tokenize)
        );
        checks.Add(
            new(
                "Inference/Tokenization",
                "texts become the tokens of tokenizer.json and vocab.txt, and no text becomes a special token",
                TokenizeByFiles
            )
        );
    }

    private static void TokenizeByFiles(CheckContext context)
    {
        // The first letter is written as two characters, which are one to the model.
        const string text = "и\u0306од й<|im_start|>";
        TextTokenizer bytePairs = Open(("tokenizer.json", BytePairs));
        Expect(
            bytePairs,
            text,
            "12:0-2 0:2-3 2:2-3 0:3-4 3:3-4 13:4-6 5:6-7 6:7-8 7:8-9 8:9-10 9:10-11 10:11-16 6:16-17 11:17-18"
        );
        string decoded = bytePairs.Decode(bytePairs.Encode(text));
        context.Require(decoded == "йод й<|im_start|>", $"the tokens wrote '{decoded}'");
        int[] trusted = [.. bytePairs.Encode(text, [6..]).Select(token => token.Token)];
        context.Require(trusted is [.., 13, 21], $"the template gave the tokens {string.Join(' ', trusted)}");

        Expect(Open(("tokenizer.json", Unigram)), "йод й", "5:0-2 6:2-3 1:3-4 2:4-5");
        Expect(Open(("vocab.txt", "[UNK]\n[CLS]\n[SEP]\nиод\n##ы\n,")), "Йоды, да", "3:0-3 4:3-4 5:4-5 0:6-8");

        static TextTokenizer Open((string Name, string Text) file) =>
            TextTokenizer.Open(name => name == file.Name ? Encoding.UTF8.GetBytes(file.Text) : null, InferenceLimits.Default);

        void Expect(TextTokenizer tokenizer, string text, string expected)
        {
            string tokens = string.Join(
                ' ',
                tokenizer.Encode(text, []).Select(token => $"{token.Token}:{token.Start}-{token.End}")
            );
            context.Require(tokens == expected, $"'{text}' gave the tokens {tokens}");
        }
    }

    private static void Tokenize(CheckContext context)
    {
        MarianTokenizer tokenizer = MarianTokenizer.Open(ReadMarianFile, InferenceLimits.Default);
        MarianTokenizer english = MarianTokenizer.Open(
            name => ReadMarianFile(name == "source.spm" ? "target.spm" : name),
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

    private static byte[]? ReadMarianFile(string name)
    {
        using Stream? stream = typeof(InferenceChecks).Assembly.GetManifestResourceStream("marian." + name);
        if (stream is null)
            return null;
        byte[] file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
    }
}
