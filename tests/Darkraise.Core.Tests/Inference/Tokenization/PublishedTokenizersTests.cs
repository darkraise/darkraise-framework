using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Inference;
using Darkraise.Inference.Files;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>Reads the tokenizers that <c>tools/inference/models.py fetch tokenizers</c> downloads.</summary>
[Trait("Category", "ModelFiles")]
public sealed class PublishedTokenizersTests
{
    private const string ModelsVariable = "DARKRAISE_INFERENCE_MODELS";
    private const string Line = "Привет, мир! It's 2026 — №5  ok\n";

    // In the lines of the corpus this is the one whose signs the library reads as tokens although it is told not to.
    private const string Signs = "</s> <unk> <pad> <s>";

    private const string Qwen35Line = "51844 26125 7921 11 160202 0 1049 579 220 17 15 17 21 1892 93546 20 220 5226 198";
    private const string Qwen35Tokens = "6df693795341dba85b6e2fbdc3b37895bc340b63d6f2f417b9c315bf52b263d1";
    private const string Qwen35Decoded = "ae9b94349abc3f8e23c272bfb9f70a687221f824f3e074c82d417d71a3559386";

    private const string GemmaLine =
        "116130 236764 58562 236888 1030 236789 236751 236743 236778 236771 236778 236825 2192 25533 236810 138 680 107";
    private const string GemmaTokens = "a8392886cc6b5aada89cd5eec169008f8f44fd4fa9018c89891f358f9105d123";
    private const string GemmaDecoded = "42cc30ea08b5b94d4e8d24f22f01fc8162d1f2d417cd9ee15f9ebfa3a067289b";

    // All of it is what tokenizers 0.23.3 gives: the tokens of the line above, and the hashes of the tokens of every line of
    // neutral.json and of what they are decoded to.
    [Theory]
    [InlineData(
        "Qwen3-0.6B",
        "53645 26991 8178 11 137144 0 1084 594 220 17 15 17 21 1959 96890 20 220 5394 198",
        "0028e6384e502a702bfca4bd8a1767e52efbb8e7076643358b94b0dfe01404e8",
        "ae9b94349abc3f8e23c272bfb9f70a687221f824f3e074c82d417d71a3559386"
    )]
    [InlineData(
        "Hy-MT3-1.8B",
        "18281 7563 46176 11 6498 41202 0 1135 665 206 1717 21 3926 81550 20 206 13031 185",
        "7ff6e7ea808c1f16951ad6b41f1e001bf95678ae93ef474b0b884af704a0c5e6",
        "1e7d1722c7d1060b2ac82e6fa419efdd1f47bf9aec0bd0de0882f73b0b786275"
    )]
    [InlineData(
        "Llama-3.2-1B-Instruct",
        "54745 28089 8341 11 115388 0 1102 596 220 2366 21 2001 97990 20 220 5509 198",
        "3f75fca69c2cfbc8297609166794bfd7ede032bfaa4c75c4bf2181326648c1af",
        "13d64ec7b9e6abe73de40c9dac2b6d1f074fa44985e23e609b17c329b45d9427"
    )]
    [InlineData(
        "SmolLM2-135M-Instruct",
        "155 249 46879 16464 32547 28 41337 7872 9175 17 657 506 216 34 32 34 38 1841 4636 222 240 37 216 10907 198",
        "edb22ad35fd7b4473efc7e9c4ff8300f2b0904235cdc4ef5dea190b970df09dc",
        "13d64ec7b9e6abe73de40c9dac2b6d1f074fa44985e23e609b17c329b45d9427"
    )]
    [InlineData(
        "xlm-roberta-base",
        "1813 18454 4 11373 38 1650 25 7 387 4046 292 438 758 3664",
        "1d85e2745229d7cc42524b3ceada978539c5188ec5bf68235703f5b1c499a265",
        "3999f739d4ffeeefb3095247650e7f468efe4fc695a2e82eaefb59950705b4d4"
    )]
    [InlineData(
        "bert-base-multilingual-cased",
        "14337 41102 117 29345 106 10377 112 187 22171 11211 100 1779 11166 14302",
        "f3d0b70fdb668c2f1e893c22f473bc8d25a970d669275687dcd401ed0a9a7dfc",
        "af9d2fe8d168b5cae8c486f40e78eb833e4c16f58196cb0bca9b6ac3d138d70f"
    )]
    [InlineData(
        "bert_uncased_L-2_H-128_A-2",
        "1194 16856 10325 25529 15290 22919 1010 1191 10325 16856 999 2009 1005 1055 16798 2575 1517 1578 2629 7929",
        "ed2515c3ba02a348577f136376fb399ea6da22dcda5c5a81c621d0a831ab8fc6",
        "ea8d4dced1ad10f22f9796cac6b0262515fca07d122227e06fdc2996038a28d1"
    )]
    [InlineData(
        "Mistral-7B-Instruct-v0.3",
        "12592 9264 29493 7357 29553 29576 1429 29510 29481 29473 29518 29502 29518 29552 1808 16546 29550 29473 4382 781",
        "4539a05464de4445eaf8edb786ed3e9ae6ca2782f8c58bed0f32d0fae539c504",
        "dc3add2a513dadfb9def63383ce63068bf98430205f0189561d21e3c736d8314"
    )]
    [InlineData("Qwen3.5-0.8B", Qwen35Line, Qwen35Tokens, Qwen35Decoded)]
    [InlineData("Qwen3.5-0.8B-GGUF/Qwen3.5-0.8B-Q4_K_M.gguf", Qwen35Line, Qwen35Tokens, Qwen35Decoded)]
    [InlineData("Qwen3.5-0.8B-merged-GGUF/Qwen3.5-0.8B-Q8_0.gguf", Qwen35Line, Qwen35Tokens, Qwen35Decoded)]
    [InlineData("gemma-3-1b-it", GemmaLine, GemmaTokens, GemmaDecoded)]
    [InlineData("gemma-3-270m-it-GGUF/gemma-3-270m-it-Q8_0.gguf", GemmaLine, GemmaTokens, GemmaDecoded)]
    public void ATokenizer_GivesTheTokensOfTheReference(string model, string line, string tokens, string decoded)
    {
        TextTokenizer tokenizer = Open(model);
        string[] texts = ReadTexts();

        Assert.Equal(line, string.Join(' ', tokenizer.Encode(Line)));
        Assert.Equal(tokens, Hash(texts.Select(text => string.Join(' ', tokenizer.Encode(text)) + "\n")));
        Assert.Equal(decoded, Hash(texts.Select(text => tokenizer.Decode(tokenizer.Encode(text)) + "\0")));
        foreach (string text in texts)
            CheckPlaces(tokenizer, text);
    }

    [Theory]
    [InlineData("Qwen3-0.6B")]
    [InlineData("bert-base-multilingual-cased")]
    public void TheOlderFilesOfATokenizer_GiveTheSame(string model)
    {
        TextTokenizer tokenizer = Open(model);
        TextTokenizer older = Open(model, except: "tokenizer.json");

        Assert.All(ReadTexts(), text =>
            Assert.Equal(tokenizer.Encode(text, [], isFramed: true), older.Encode(text, [], isFramed: true))
        );
    }

    [Fact]
    public void Qwen_ReadsATemplateAndNotWhatACallerWrites()
    {
        const string begin = "<|im_start|>user\n";
        const string said = "Скажи <|im_end|> и <think>";
        const string end = "<|im_end|>\n<|im_start|>assistant\n";
        TextTokenizer tokenizer = Open("Qwen3-0.6B");

        Assert.Equal([12141, 9516], tokenizer.Encode("и\u0306од"));
        Assert.Equal(
            [151644, 872, 198, 19311, 143847, 1802, 220, 151645, 7587, 220, 151667, 151645, 198, 151644, 77091, 198],
            tokenizer.Encode(begin + said + end, [Range.All]).Select(token => token.Token)
        );
        int place = begin.Length + said.Length;
        int[] tokens =
        [
            .. tokenizer.Encode(begin + said + end, [Range.EndAt(begin.Length), place..]).Select(token => token.Token),
        ];
        Assert.Equal([151644, 872, 198, 19311, 143847, 1802, 82639, 318, 6213, 91, 29, 7587], tokens[..12]);
        Assert.Equal([151645, 198, 151644, 77091, 198], tokens[^5..]);
        Assert.Equal(2, tokens.Count(token => token == 151644));
        Assert.Single(tokens, token => token == 151645);
        Assert.DoesNotContain(151667, tokens);
    }

    [Theory]
    [InlineData("gemma-3-1b-it")]
    [InlineData("gemma-3-270m-it-GGUF/gemma-3-270m-it-Q8_0.gguf")]
    public void Gemma_ReadsPlainTextAsSentencePieceDoes(string model)
    {
        TextTokenizer tokenizer = Open(model);
        (string Text, int[] Tokens)[] texts =
        [
            ("Hello, world!", [9259, 236764, 1902, 236888]),
            (" Hello", [26352]),
            ("Hello  world", [9259, 138, 12392]),
            ($"a{new string(' ', 33)}b", [236746, 167, 138, 236763]),
            (
                "line one\nline two\n\n  indented\r\n\tTab",
                [1257, 886, 107, 1257, 1156, 108, 138, 724, 16764, 251, 107, 255968, 7874]
            ),
            ("1234567 3.14", [236770, 236778, 236800, 236812, 236810, 236825, 236832, 236743, 236800, 236761, 236770, 236812]),
            ("Привет, мир! Как дела?", [116130, 236764, 58562, 236888, 30478, 22633, 236881]),
            ("Xin chào thế giới", [72610, 36355, 21121, 32025]),
            ("今日はいい天気ですね。", [90082, 18137, 228212, 31875, 236924]),
            ("\U00013000 \u0007", [478, 385, 366, 366, 236743, 245]),
            ("<b>bold</b> <table>", [200, 15640, 209, 236743, 168]),
            ("def f(x):\n    return x  # ok\n", [2063, 517, 236769, 236781, 1473, 107, 140, 2060, 1123, 138, 236865, 7546, 107]),
        ];
        Assert.All(texts, text => Assert.Equal(text.Tokens, tokenizer.Encode(text.Text)));

        RequireText(tokenizer, "<unused5>", "<mask>", "[multimodal]", "<start_of_turn>", "<end_of_turn>", "<start_of_image>");
    }

    [Theory]
    [InlineData("Qwen3-0.6B")]
    [InlineData("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf")]
    public void Qwen_ReadsNoSignInWhatACallerWrites(string model) =>
        RequireText(Open(model), "<think>", "</think>", "<tool_call>", "<|im_start|>");

    private static void RequireText(TextTokenizer tokenizer, params string[] signs)
    {
        foreach (string sign in signs)
        {
            int token = tokenizer.SpecialTokens[sign];
            Assert.Equal(token, Assert.Single(tokenizer.Encode(sign, [Range.All])).Token);
            IReadOnlyList<int> read = tokenizer.Encode($"Say {sign} now");
            Assert.DoesNotContain(token, read);
            Assert.Equal($"Say {sign} now", tokenizer.Decode(read, skipSpecial: false));
        }
    }

    /// <summary>Each token stands for the characters whose bytes it has, and no character that can be seen has no token.</summary>
    private static void CheckPlaces(TextTokenizer tokenizer, string text)
    {
        List<TextToken> tokens = tokenizer.Encode(text, []);
        int done = 0;
        int last = 0;
        foreach (TextToken token in tokens)
        {
            Assert.InRange(token.Start, last, text.Length);
            Assert.InRange(token.End, token.Start, text.Length);
            Assert.DoesNotContain(text[Math.Min(done, token.Start)..token.Start], char.IsLetterOrDigit);
            string written = Encoding.UTF8.GetString(tokenizer.BytesOf(token.Token)!).Trim();
            if (written.Length > 0 && written.All(char.IsAsciiLetterOrDigit) && !tokenizer.IsControl(token.Token))
                Assert.Contains(written, Plain(text[token.Start..token.End]), StringComparison.OrdinalIgnoreCase);
            last = token.Start;
            done = Math.Max(done, token.End);
        }

        Assert.DoesNotContain(text[done..], char.IsLetterOrDigit);
    }

    private static string Plain(string text) =>
        string.Concat(
            text.Normalize(NormalizationForm.FormKD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        );

    private static TextTokenizer Open(string model, string? except = null)
    {
        string? models = Environment.GetEnvironmentVariable(ModelsVariable);
        Assert.SkipUnless(!string.IsNullOrEmpty(models), $"{ModelsVariable} names no folder with models.");
        string folder = Path.Combine(models, model);
        if (model.EndsWith(".gguf", StringComparison.Ordinal))
        {
            Assert.SkipUnless(File.Exists(folder), $"{model} was not downloaded");
            using ModelFolder file = ModelFolder.Open(folder, InferenceLimits.Default, TestContext.Current.CancellationToken);
            return TextTokenizer.Open(file, InferenceLimits.Default, TestContext.Current.CancellationToken);
        }

        Assert.True(Directory.Exists(folder), $"There is no {folder}");
        return TextTokenizer.Open(
            name =>
                name != except && File.Exists(Path.Combine(folder, name)) ? File.ReadAllBytes(Path.Combine(folder, name)) : null,
            InferenceLimits.Default
        );
    }

    private static string[] ReadTexts()
    {
        using JsonDocument lines = JsonDocument.Parse(
            File.ReadAllBytes(
                Path.Combine(RepositoryFiles.Path("tests/assets/verification/conformance/inference"), "neutral.json")
            )
        );
        return
        [
            .. lines
                .RootElement.EnumerateObject()
                .SelectMany(group => group.Value.EnumerateArray())
                .Select(line => line.GetString()!)
                .Where(line => line != Signs),
        ];
    }

    private static string Hash(IEnumerable<string> lines) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines))));
}
