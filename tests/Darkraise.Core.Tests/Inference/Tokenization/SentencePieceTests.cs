using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Tokenization;
using static Darkraise.Tests.Inference.Tokenization.SentencePieceFile;

namespace Darkraise.Tests.Inference.Tokenization;

public sealed class SentencePieceTests
{
    // The expected values are what sentencepiece 0.2.3 gives for the same file.
    [Theory]
    [InlineData(false, false, "  ab   aba ", "▁ab▁aba", "7 7 4")]
    [InlineData(false, false, "abaabc", "▁abaabc", "7 4 6 0")]
    [InlineData(false, false, "x a y", "▁z▁a▁q", "3 12 3 4 3 13")]
    [InlineData(false, false, "xyxy xy", "▁xyx▁▁q▁z▁▁q", "3 10 3 3 13 3 12 3 3 13")]
    [InlineData(false, false, "▁a▁ de fg", "▁▁a▁▁de▁fg", "3 3 4 3 3 0 3 0")]
    [InlineData(false, false, "a\0bb", "▁a\0bb", "3 4 0 11")]
    [InlineData(false, false, "   ", "", "")]
    [InlineData(false, false, "", "", "")]
    [InlineData(true, false, "  ab   aba ", "ab▁aba", "6 7 4")]
    [InlineData(true, false, "▁a▁ de fg", "▁a▁▁de▁fg", "3 4 3 3 0 3 0")]
    [InlineData(false, true, "  ab   aba ", "▁▁▁ab▁▁▁aba▁", "3 3 7 3 3 7 4 3")]
    [InlineData(false, true, "x a y", "▁z▁a▁▁▁q", "3 12 3 4 3 3 3 13")]
    [InlineData(false, true, "   ", "▁▁▁▁", "3 3 3 3")]
    [InlineData(true, true, "x a y", "z▁a▁▁▁q", "12 3 4 3 3 3 13")]
    [InlineData(true, true, "   ", "▁▁▁", "3 3 3")]
    public void Encode_GivesThePiecesOfSentencePiece(
        bool noLeadingSpace,
        bool keepSpaces,
        string text,
        string normalized,
        string pieces
    )
    {
        SentencePieceModel model = Read(
            Write(
                normalizer:
                [
                    .. Bytes(2, SentencePieceFile.CharacterMap),
                    .. noLeadingSpace ? NoLeadingSpace : [],
                    .. keepSpaces ? KeepSpaces : [],
                ]
            )
        );
        ReadOnlySpan<byte> written = new SentencePieceNormalizer(model).Normalize(text);
        List<TokenPiece> found = [];
        new UnigramModel(model).Encode(written, found, default);

        Assert.Equal(normalized, Encoding.UTF8.GetString(written));
        Assert.Equal(pieces, string.Join(' ', found.Select(piece => piece.Token)));
        Assert.Equal(written.Length, found.Sum(piece => piece.Length));
    }

    [Fact]
    public void Encode_HalfASurrogatePairIsAnUnknownCharacter()
    {
        SentencePieceModel model = Read(Write());
        List<TokenPiece> found = [];

        new UnigramModel(model).Encode(new SentencePieceNormalizer(model).Normalize("a\uD83Db"), found, default);

        Assert.Equal([3, 4, 0, 5], found.Select(piece => piece.Token));
    }

    [Fact]
    public void Encode_EndsWhenItIsCancelled()
    {
        SentencePieceModel model = Read(Write());
        SentencePieceNormalizer normalizer = new(model);
        string text = new('a', 10_000);
        byte[] normalized = normalizer.Normalize(text).ToArray();
        CancellationToken cancelled = new(canceled: true);

        Assert.Throws<OperationCanceledException>(() => normalizer.Normalize(text, cancelled).Length);
        Assert.Throws<OperationCanceledException>(() => new UnigramModel(model).Encode(normalized, [], cancelled));
    }

    public static TheoryData<string, byte[]> DamagedModels =>
        new()
        {
            { "it has no piece for what is unknown", Piece("a", -1) },
            { "it has two pieces", [.. Pieces, .. Piece("<unk2>", 0, SentencePieceType.Unknown)] },
            { "it has no pieces", Piece("<unk>", 0, SentencePieceType.Unknown) },
            { "piece 14 is empty", [.. Pieces, .. Piece("", -1)] },
            { "piece 14 is empty or too long", [.. Pieces, .. Piece(new string('a', 8000), -1)] },
            { "the score of piece 14", [.. Pieces, .. Piece("d", float.NaN)] },
            { "the score of piece 14", [.. Pieces, .. Piece("d", float.NegativeInfinity)] },
            { "piece 14 has the type 9", [.. Pieces, .. Piece("d", -1, (SentencePieceType)9)] },
            { "the same token twice", [.. Pieces, .. Piece("ab", -1)] },
            { "its type is 7", Write(trainer: Number(3, 7)) },
            { "longer than the bytes that are left", Write()[..^1] },
            { "it has no size", Write(normalizer: Bytes(2, [0, 4, 0, 0])) },
            { "its table has 1000 bytes", Write(normalizer: Bytes(2, SentencePieceFile.CharacterMapOf(new uint[250], "\0"u8))) },
            {
                "its table has 1024 bytes, and 1024",
                Write(normalizer: Bytes(2, SentencePieceFile.CharacterMapOf(new uint[256], ""u8)))
            },
            {
                "a replacement has 257 bytes",
                Write(
                    normalizer: Bytes(
                        2,
                        SentencePieceFile.CharacterMapOf(
                            new uint[256],
                            Encoding.ASCII.GetBytes("a\0" + new string('b', 257) + "\0")
                        )
                    )
                )
            },
        };

    [Theory]
    [MemberData(nameof(DamagedModels))]
    public void Read_RefusesADamagedModel(string reason, byte[] file)
    {
        MalformedFileException e = Assert.Throws<MalformedFileException>(() => new UnigramModel(Read(file)));

        Assert.Contains(reason, e.Message);
    }

    public static TheoryData<string, byte[]> UnsupportedModels =>
        new()
        {
            { "BPE", Write(trainer: Number(3, 2)) },
            { "treat_whitespace_as_suffix", Write(trainer: Number(24, 1)) },
            { "byte_fallback", Write(trainer: Number(35, 1)) },
            { "byte_fallback", [.. Pieces, .. Piece("<0x0A>", 0, SentencePieceType.Byte)] },
            { "escape_whitespaces", Write(normalizer: Number(5, 0)) },
            { "denormalizer_spec", [.. Write(), .. Bytes(5, Bytes(2, SentencePieceFile.CharacterMap))] },
        };

    [Theory]
    [MemberData(nameof(UnsupportedModels))]
    public void Read_NamesWhatIsNotSupported(string feature, byte[] file)
    {
        UnsupportedFormatException e = Assert.Throws<UnsupportedFormatException>(() => new UnigramModel(Read(file)));

        Assert.Contains(feature, e.Message);
    }

    [Fact]
    public void Read_RefusesMorePiecesThanTheLimit()
    {
        Assert.Equal(14, SentencePieceModel.Read(Pieces, new InferenceLimits { MaxVocabulary = 14 }).Pieces.Count);
        Assert.Throws<InferenceLimitExceededException>(() =>
            SentencePieceModel.Read(Pieces, new InferenceLimits { MaxVocabulary = 13 })
        );
    }

    [Fact]
    public void CharacterMap_FindsNothingWhereATableLeadsOutOfItself()
    {
        Random random = new(7);
        for (int round = 0; round < 200; round++)
        {
            uint[] units = new uint[256];
            for (int i = 0; i < units.Length; i++)
                units[i] =
                    round % 2 == 0 ? (uint)random.NextInt64(1L << 32) : (uint)(i ^ 1) | 0x100 | ((uint)random.Next(512) << 10);
            units[0] = 1 << 10;
            var map = Darkraise.Inference.Tokenization.CharacterMap.Read(CharacterMapOf(units, "abc"u8));
            for (int c = 0; c < 256; c++)
            {
                byte[] text = [(byte)c, (byte)random.Next(256), (byte)random.Next(256)];
                int length = map.LongestPrefix(text, out ReadOnlySpan<byte> replacement);
                Assert.InRange(length, 0, text.Length);
                Assert.True("abc"u8.EndsWith(replacement));
            }
        }
    }

    [Fact]
    public void ByteTrie_FindsEveryEntryAndNothingElse()
    {
        Random random = new(3);
        Dictionary<string, int> entries = [];
        while (entries.Count < 500)
            entries.TryAdd(
                string.Concat(Enumerable.Range(0, random.Next(1, 6)).Select(_ => "abcdй"[random.Next(5)])),
                entries.Count
            );
        ByteTrie trie = ByteTrie.Create([.. entries.Select(e => (Encoding.UTF8.GetBytes(e.Key), e.Value))], default);

        for (int round = 0; round < 2000; round++)
        {
            string text = string.Concat(Enumerable.Range(0, 8).Select(_ => "abcdй"[random.Next(5)]));
            string longest = Enumerable.Range(0, 9).Select(n => text[..n]).LastOrDefault(entries.ContainsKey, "");
            Assert.Equal(Encoding.UTF8.GetByteCount(longest), trie.LongestPrefix(Encoding.UTF8.GetBytes(text)));
            int node = ByteTrie.Root;
            foreach (byte b in Encoding.UTF8.GetBytes(longest))
                node = trie.Next(node, b);
            Assert.Equal(entries.GetValueOrDefault(longest, -1), trie.Value(node));
        }
    }
}
