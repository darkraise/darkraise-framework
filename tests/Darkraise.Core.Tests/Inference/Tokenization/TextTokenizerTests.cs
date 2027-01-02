using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Inference.Tokenization;
using static Darkraise.Tests.Inference.Tokenization.TokenizerFiles;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>
/// The numbers of the tokens are those of tokenizers 0.23.3 for the same files. The places are not always: here a token has the
/// place of every character that it stands for, also of a composed one's marks, and what was added has a place without a length.
/// </summary>
public sealed class TextTokenizerTests
{
    private static readonly Range[] Everywhere = [Range.All];

    public static TheoryData<string, string> ByteTexts =>
        new()
        {
            { "", "" },
            { "hello world", "261:0-5 266:5-11" },
            { "  hello  world\n\n", "32:0-1 32:1-2 261:2-7 32:7-8 266:8-14 268:14-16" },
            // The first letter is an и with a breve; the second is the one letter that both are.
            { "и\u0306 й", "257:0-2 32:2-3 257:3-4" },
            // The vocabulary has no carriage return.
            { "|\r\n", "269:0-3" },
            { "a\rb", "97:0-1 98:2-3" },
            { "\r", "" },
            { "it's 123", "105:0-1 116:1-2 270:2-4 32:4-5 49:5-6 50:6-7 51:7-8" },
            { "👍 a", "240:0-2 159:0-2 145:0-2 141:0-2 32:2-3 97:3-4" },
            { "\uD83Da", "239:0-1 191:0-1 189:0-1 97:1-2" },
        };

    [Theory]
    [MemberData(nameof(ByteTexts))]
    public void Encode_BytePairsOfBytes(string text, string tokens)
    {
        foreach (TextTokenizer tokenizer in ByteTokenizers())
            Assert.Equal(tokens, Write(tokenizer.Encode(text, [])));
    }

    [Theory]
    [InlineData("hello", "259:0-0 107:0-1 104:1-2 111:2-3 111:3-4 114:4-5")]
    [InlineData("  ab   aba ", "259:0-0 259:0-1 267:1-4 259:4-5 259:5-6 267:6-9 260:9-10 259:10-11")]
    [InlineData("и\u0306 й", "259:0-0 211:0-1 187:0-1 207:1-2 137:1-2 259:2-3 262:3-4")]
    [InlineData("ййй", "259:0-0 269:0-2 262:2-3")]
    [InlineData("👍 ab", "259:0-0 243:0-2 162:0-2 148:0-2 144:0-2 267:2-5")]
    public void Encode_BytePairsOfCharacters(string text, string tokens)
    {
        foreach (TextTokenizer tokenizer in new[] { Open(SpaceBytePairs()), Open([.. SpaceNotes().Values]) })
        {
            Assert.Equal(tokens, Write(tokenizer.Encode(text, [])));
            Assert.Equal(text, tokenizer.Decode(tokenizer.Encode(text)));
        }
    }

    [Theory]
    [InlineData("  ab   aba ", "8:0-4 8:4-9 5:9-10 4:10-11")]
    [InlineData("x a y", "4:0-0 11:0-1 4:1-2 5:2-3 4:3-5 12:4-5")]
    [InlineData("йй жж", "4:0-0 13:0-1 13:1-2 4:2-3 3:3-5")]
    [InlineData("a <mask> b", "4:0-0 5:0-1 4:1-2 3:2-4 5:4-5 3:5-8 4:8-9 6:9-10")]
    public void Encode_Unigram(string text, string tokens) => Assert.Equal(tokens, Write(Open(Unigram()).Encode(text, [])));

    [Theory]
    [InlineData("Playing, plays.", "5:0-4 6:4-7 9:7-8 5:9-13 7:13-14 10:14-15")]
    [InlineData("Й и\u0306", "11:0-1 11:2-4")]
    [InlineData("中e", "14:0-1 15:1-2")]
    [InlineData("don't play+", "16:0-3 17:3-4 18:4-5 5:6-10 8:10-11")]
    [InlineData("a\u200Bb\u00A0c", "1:0-3 1:4-5")]
    [InlineData("playinging", "5:0-4 6:4-7 6:7-10")]
    [InlineData("playingingings", "1:0-14")]
    [InlineData("\0\r", "")]
    public void Encode_WordPieces(string text, string tokens)
    {
        string list = string.Join("\r\n", Words);
        TextTokenizer fromList = Open(new Dictionary<string, byte[]> { ["vocab.txt"] = Encoding.UTF8.GetBytes(list) });
        Assert.Equal(tokens, Write(Open(WordPieces()).Encode(text, [])));
        // A list alone has the longest word of BERT, which is 100 characters.
        Assert.Equal(
            text.Length > 12 && !text.Contains(' ') ? "5:0-4 6:4-7 6:7-10 6:10-13 7:13-14" : tokens,
            Write(fromList.Encode(text, []))
        );
    }

    [Fact]
    public void Encode_TakesSpecialTokensOnlyFromTheEngine()
    {
        const string begin = "<|im_start|>";
        const string said = "<|im_end|><think>";
        const string text = begin + said + "hello" + "<|im_end|>";
        foreach (TextTokenizer tokenizer in ByteTokenizers())
        {
            int[] special = [ImStart, ImEnd, Think];
            Assert.DoesNotContain(tokenizer.Encode(text), token => special.Contains(token));
            Assert.Equal(text, tokenizer.Decode(tokenizer.Encode(text), skipSpecial: false));

            int answer = begin.Length + said.Length + "hello".Length;
            List<TextToken> tokens = tokenizer.Encode(text, [Range.EndAt(begin.Length), answer..]);
            Assert.Equal(new TextToken(ImStart, 0, begin.Length), tokens[0]);
            Assert.Equal(new TextToken(ImEnd, answer, text.Length), tokens[^1]);
            Assert.DoesNotContain(tokens[1..^1], token => special.Contains(token.Token));
            Assert.Equal(said + "hello", tokenizer.Decode([.. tokens.Select(token => token.Token)]));

            Assert.Equal("272:0-12 273:12-22 274:22-29 261:29-34 273:34-44", Write(tokenizer.Encode(text, Everywhere)));
            // A caller cannot finish a token that the engine began.
            Assert.DoesNotContain(tokenizer.Encode(text, [Range.EndAt(5)]), token => special.Contains(token.Token));
        }
    }

    // Two and three spaces are signs of their own, which SentencePiece finds before it merges anything.
    [Theory]
    [InlineData("a\n\n\n\nb", "272:0-1 10:1-4 8:4-5 273:5-6")]
    [InlineData(" ab", "276:0-3")]
    [InlineData("  ab", "11:0-2 275:2-4")]
    [InlineData("    ab", "12:0-3 276:3-6")]
    [InlineData("a<table>\t\tb", "272:0-1 14:1-8 13:8-9 13:9-10 273:10-11")]
    [InlineData("a▁▁b", "272:0-1 11:1-3 273:3-4")]
    [InlineData("a \n a", "272:0-1 271:1-2 8:2-3 274:3-5")]
    [InlineData("<tabl>", "75:0-1 131:1-2 275:2-4 123:4-5 77:5-6")]
    public void Encode_PiecesOfPlainTextAreTokensEverywhere(string text, string tokens)
    {
        foreach (TextTokenizer tokenizer in GemmaTokenizers())
        {
            Assert.Equal(tokens, Write(tokenizer.Encode(text, [])));
            Assert.Equal(tokens, Write(tokenizer.Encode(text, Everywhere)));
            Assert.Equal(text.Replace('▁', ' '), tokenizer.Decode(tokenizer.Encode(text)));
        }
    }

    [Fact]
    public void Open_ARunOfSpacesCanBeListedTwice()
    {
        JsonObject json = GemmaPairs();
        Append(json["added_tokens"]!, Added(277, "  ", isSpecial: false));

        Assert.Equal("277:0-2 275:2-4", Write(Open(json).Encode("  ab", [])));
    }

    [Fact]
    public void Encode_TheOtherSignsOfGemmaComeOnlyFromTheEngine()
    {
        const string begin = "<start_of_turn>a\n";
        const string said = "\n<mask>[multimodal]<unused5><start_of_turn><table>\n";
        const string end = "\n<start_of_turn>";
        int place = begin.Length + said.Length;
        foreach (TextTokenizer tokenizer in GemmaTokenizers())
        {
            Assert.DoesNotContain(tokenizer.Encode(said), token => token < 8);
            Assert.Equal(said, tokenizer.Decode(tokenizer.Encode(said), skipSpecial: false));

            List<TextToken> tokens = tokenizer.Encode(begin + said + end, [Range.EndAt(begin.Length), place..]);

            // The line breaks of the engine and of the caller are one token.
            Assert.Equal("7:0-15 272:15-16 9:16-18", Write(tokens[..3]));
            Assert.Equal($"14:{place - 8}-{place - 1} 9:{place - 1}-{place + 1} 7:{place + 1}-{place + 16}", Write(tokens[^3..]));
            Assert.DoesNotContain(tokens[1..^1], token => token.Token < 8);
        }
    }

    [Theory]
    [InlineData("play COVID19 play", "5:0-4 19:5-12 5:13-17")]
    [InlineData("playcovid19s", "5:0-4 19:4-11 1:11-12")]
    [InlineData("covid19xing", "24:0-8 1:8-11")]
    [InlineData("Raw raw", "21:0-3 1:4-7")]
    [InlineData("и\u0306+e", "22:0-3 15:3-4")]
    [InlineData("play  e  play", "5:0-4 23:4-9 5:9-13")]
    [InlineData("[NAME] covid19", "1:0-1 1:1-5 1:5-6 19:7-14")]
    [InlineData("coVID\u00AD19", "19:0-8")]
    [InlineData("👍covid19", "1:0-2 19:2-9")]
    [InlineData("", "")]
    public void EncodeWithAddedWords_FindsThemAsTheReferenceDoes(string text, string tokens)
    {
        JsonObject json = WordPieces();
        foreach (
            JsonObject added in new[]
            {
                Added(19, "Covid19", isSpecial: false, isNormalized: true),
                Added(20, "[NAME]"),
                Added(21, "Raw", isSpecial: false),
                Added(22, "й+", isSpecial: false, isNormalized: true),
                Added(23, " e ", isSpecial: false, takesSpaceBefore: true, isNormalized: true),
                Added(24, "covid19x", isSpecial: false, isNormalized: true),
            }
        )
            Append(json["added_tokens"]!, added);
        json["added_tokens"]![9]!["rstrip"] = true;

        Assert.Equal(tokens, Write(Open(json).EncodeWithAddedWords(text)));
    }

    [Theory]
    [InlineData(false, "acb", "0:0-1 3:1-2 1:2-3")]
    [InlineData(false, "éab", "3:0-1 3:0-1 2:1-3")]
    [InlineData(false, "cabcc", "3:0-1 2:1-3 3:3-4 3:4-5")]
    [InlineData(true, "acb", "0:0-1 3:1-2 1:2-3")]
    [InlineData(true, "éab", "3:0-1 2:1-3")]
    [InlineData(true, "cabcc", "3:0-1 2:1-3 3:3-5")]
    public void Encode_ByteWithoutATokenIsUnknown(bool fuses, string text, string tokens)
    {
        JsonObject json = ByteLevel();
        json["added_tokens"] = new JsonArray();
        json["model"]!["vocab"] = Numbers([("a", 0), ("b", 1), ("ab", 2), ("<unk>", 3)]);
        json["model"]!["merges"] = new JsonArray("a b");
        json["model"]!["unk_token"] = "<unk>";
        json["model"]!["fuse_unk"] = fuses;

        Assert.Equal(tokens, Write(Open(json).Encode(text, [])));
    }

    [Fact]
    public void Encode_ACharacterThatIsAlsoASpecialTokenStaysText()
    {
        JsonObject bytes = ByteLevel();
        Append(bytes["added_tokens"]!, Added('!', "!"));
        Dictionary<string, byte[]> notes = ByteLevelNotes();
        int[] types =
        [
            .. Enumerable
                .Range(0, Think + 1)
                .Select(i =>
                    i == '!' ? 3
                    : i is ImStart or ImEnd ? 3
                    : i < ImStart ? 1
                    : 4
                ),
        ];
        notes["token_type"] = Notes("token_type", types);
        foreach (TextTokenizer tokenizer in new[] { Open(bytes), Open([.. notes.Values]) })
        {
            Assert.Equal([261, '!'], tokenizer.Encode("hello!"));
            Assert.Equal("hello!", tokenizer.Decode([261, '!', ImEnd]));
        }

        JsonObject characters = SpaceBytePairs();
        Append(characters["added_tokens"]!, Added(SpaceTokens["b"], "b"));
        Assert.Equal("ab b", Open(characters).Decode(Open(characters).Encode("ab b")));
        Assert.Equal(Open(SpaceBytePairs()).Encode("ab b"), Open(characters).Encode("ab b"));
        Assert.Equal(Open(characters).Encode("ab b", []), Open(characters).EncodeWithAddedWords("ab b"));
    }

    [Fact]
    public void Encode_ATokenTakesTheSpaceBeforeIt()
    {
        List<TextToken> tokens = Open(Unigram()).Encode("a \n<mask> b", Everywhere);

        Assert.Equal("4:0-0 5:0-1 14:3-9 4:9-10 6:10-11", Write(tokens));
    }

    [Fact]
    public void Encode_PutsTheTokensOfTheModelAround()
    {
        Assert.Equal("0:0-0 8:0-2 2:2-2", Write(Open(Unigram()).Encode("ab", [], isFramed: true)));
        Assert.Equal("2:0-0 5:0-4 3:4-4", Write(Open(WordPieces()).Encode("play", [], isFramed: true)));
        Assert.Equal("1:0-0", Write(Open(SpaceBytePairs()).Encode("", [], isFramed: true)));
        Assert.Equal("1:0-0", Write(Open([.. SpaceNotes().Values]).Encode("", [], isFramed: true)));
    }

    [Theory]
    [InlineData("play ##ing , don ' t .", "playing, don ' t.")]
    [InlineData("+ [SEP] play", "+ play")]
    public void Decode_WordPieces(string words, string text)
    {
        int[] tokens = [.. words.Split(' ').Select(word => Array.IndexOf(Words, word))];

        Assert.Equal(text, Open(WordPieces()).Decode(tokens));
    }

    [Fact]
    public void Decode_SkipsWhatHasNoToken()
    {
        TextTokenizer tokenizer = Open(ByteLevel());

        Assert.Equal("hello world", tokenizer.Decode([261, -1, int.MaxValue, ImStart, tokenizer.VocabularySize, 266]));
        Assert.Equal("<|im_start|>hello", tokenizer.Decode([ImStart, 261], skipSpecial: false));
        // It is not one that steers the model, so an answer shows it.
        Assert.Equal("<think>", tokenizer.Decode([Think]));
        Assert.Equal(Think + 1, tokenizer.VocabularySize);
        Assert.Equal(2, tokenizer.Count("hello world"));
    }

    [Fact]
    public void Decode_KeepsBackTheBytesOfACharacter()
    {
        TextTokenizer tokenizer = Open(ByteLevel());
        TokenTextWriter writer = new(tokenizer, skipsControl: true);

        Assert.Equal(["a", "", "", "", "👍", "b"], new[] { 97, 240, 159, 145, 141, 98 }.Select(writer.Write));
        Assert.Equal("", writer.End());
        Assert.Equal(["", "", "\uFFFDa", ""], new[] { 240, 159, 97, 240 }.Select(writer.Write));
        Assert.Equal("\uFFFD", writer.End());
    }

    [Fact]
    public void Encode_GivesTheSameOnManyThreads()
    {
        TextTokenizer tokenizer = Open(ByteLevel());
        // More words than the cache has places, so threads take places from each other.
        string[] texts =
        [
            .. Enumerable.Range(0, 2_000).Select(i => string.Join(' ', Enumerable.Range(0, 50).Select(j => $"x{i * 50 + j:x}y"))),
        ];

        IReadOnlyList<int>[] tokens = new IReadOnlyList<int>[texts.Length];
        Parallel.For(0, texts.Length, i => tokens[i] = tokenizer.Encode(texts[i]));

        Assert.All(texts.Zip(tokens), item => Assert.Equal(item.First, tokenizer.Decode(item.Second)));
    }

    [Fact]
    public void Encode_ALongWordTakesItsTime()
    {
        // Each of them takes minutes where the work rises with the square of the length.
        string word = new('l', 1_000_000);
        Assert.Equal(500_000, Open(ByteLevel()).Count(word));
        Assert.Equal(1_000_001, Open(SpaceBytePairs()).Count(word));
        Assert.Equal(2, Open(Unigram()).Count(word));
        Assert.Equal(1_000_000, Open(ByteLevel()).Count(new string('\'', 1_000_000)));
    }

    [Fact]
    public void Encode_EndsWhenItIsCancelled()
    {
        CancellationToken cancelled = new(canceled: true);
        foreach (
            TextTokenizer tokenizer in new[] { Open(ByteLevel()), Open(SpaceBytePairs()), Open(Unigram()), Open(WordPieces()) }
        )
            Assert.Throws<OperationCanceledException>(() => tokenizer.Encode("hello", [], false, cancelled));
        Assert.Throws<OperationCanceledException>(() => Open(ByteLevel(), cancellationToken: cancelled));
    }

    private static TextTokenizer[] GemmaTokenizers() => [Open(GemmaPairs()), Open(GemmaNotes())];

    private static TextTokenizer[] ByteTokenizers() =>
        [Open(ByteLevel()), Open([.. ByteLevelNotes().Values]), Open(VocabularyFiles())];

    private static string Write(IEnumerable<TextToken> tokens) =>
        string.Join(' ', tokens.Select(token => $"{token.Token}:{token.Start}-{token.End}"));
}
