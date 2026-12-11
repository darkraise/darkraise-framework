using System.Buffers.Binary;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// Acceptance tests for the game format and project defects spec (fuzz target statements), written from the spec's statements.
public sealed class GameFormatProjectDefectsFuzzAcceptanceTests
{
    private const long MiB = 1024 * 1024;

    private static readonly string[] Ids =
    [
        "games-ktex-decode",
        "games-ktex-file",
        "games-zl-unpack",
        "games-zl01",
        "games-zl-chunks",
    ];

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no target {id}");

    private static FuzzVerdict Evaluate(string id, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Target(id), input, FuzzOracle.TheoryDeadline);
    }

    private static void AssertPass(string id, string what, byte[] input)
    {
        var verdict = Evaluate(id, input);
        Assert.True(
            verdict.Kind == FuzzKind.Pass,
            $"{id} {what}: {verdict.Kind} {verdict.Message} {verdict.ExceptionType}\n{verdict.StackTrace}"
        );
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] ChunksInput(int chunkHeaderSelector, long expectedSize, byte[] chunks)
    {
        var input = new byte[5 + chunks.Length];
        input[0] = (byte)chunkHeaderSelector;
        BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(1), (uint)expectedSize);
        chunks.CopyTo(input, 5);
        return input;
    }

    private static byte[] KtexFileBytes(uint header, int w, int h, int pitch, byte[] data)
    {
        var file = new KtexFile { Header = header };
        file.Mips.Add(new KtexMip(w, h, pitch, data));
        return file.ToBytes();
    }

    // A valid input per target, written by the framework's own writers.
    private static byte[] Valid(string id) =>
        id switch
        {
            "games-ktex-decode" or "games-ktex-file" => KtexEncoder.Encode(Pattern(16 * 16 * 4), 16, 16, KtexPixelFormat.Dxt5, 3),
            "games-zl-unpack" => Zlib.PackZL01(Pattern(3_000)),
            "games-zl01" => Zl01Stream.Compress(Pattern(3_000)),
            "games-zl-chunks" => ChunksInput(1, 3_000, ZlibChunkStream.Compress(Pattern(3_000), 1_000)),
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };

    // ---------- A36 ----------

    [Fact]
    public void a36_the_five_targets_are_listed_and_each_has_a_committed_corpus_input_that_passes()
    {
        foreach (var id in Ids)
        {
            var target = Target(id);
            Assert.False(target.SelfTest);
            Assert.Single(FuzzTargets.All, t => t.Id == id);

            var corpus = Path.Combine(VerificationAssets.Path("fuzz"), id, "corpus");
            Assert.True(Directory.Exists(corpus), $"{id}: no corpus directory");
            var inputs = Directory.EnumerateFiles(corpus).Where(p => !Path.GetFileName(p).StartsWith('.')).ToArray();
            Assert.True(inputs.Length >= 1, $"{id}: no committed corpus input");
            AssertPass(id, "corpus input " + Path.GetFileName(inputs[0]), File.ReadAllBytes(inputs[0]));
        }
    }

    // ---------- A37 ----------

    private static byte[] PeakInput(string id)
    {
        switch (id)
        {
            case "games-ktex-decode":
            case "games-ktex-file":
                // The largest level a file under 1,048,576 bytes can hold with just over half of its data: 1,208 x 3,472 pixels
                // are 302 x 868 blocks of 8 bytes, 262,136 blocks; half of the 2,097,088 bytes is 1,048,544, and 8 more are held.
                return KtexFileBytes(0, 1208, 3472, 302 * 8, new byte[1_048_544 + 8]);
            case "games-zl-unpack":
                return Zlib.PackZL01(new byte[33_554_432]);
            case "games-zl01":
                return Zl01Stream.Compress(new byte[33_554_432]);
            default:
                return ChunksInput(1, 33_554_432, ZlibChunkStream.Compress(new byte[33_554_432]));
        }
    }

    [Theory]
    [InlineData(
        "games-ktex-decode",
        Skip = "register row 15 of docs/dforge/registers/2026-12-08-game-format-project-defects.md: an input under 1,048,576 bytes decodes to at most 16,776,904 bytes, 312 under 16 MiB"
    )]
    [InlineData("games-ktex-file")]
    [InlineData("games-zl-unpack")]
    [InlineData("games-zl01")]
    [InlineData("games-zl-chunks")]
    public void a37_the_peak_input_passes_within_the_heap_ceiling(string id)
    {
        var input = PeakInput(id);
        Assert.True(input.Length < 1_048_576, $"peak input is {input.Length} bytes");

        var verdict = Evaluate(id, input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind} {verdict.Message} {verdict.ExceptionType}");
        Assert.Null(verdict.ExceptionType);
        Assert.Equal(0, verdict.MaxRequestBytes);
        Assert.Equal(0, verdict.IdentifyBytes);
        Assert.Equal(0, verdict.BufferBytes);
        Assert.True(verdict.HeapBytes >= 16 * MiB, $"heap {verdict.HeapBytes}");
        Assert.True(
            verdict.HeapBytes <= Target(id).Budgets.HeapCeiling,
            $"heap {verdict.HeapBytes} over {Target(id).Budgets.HeapCeiling}"
        );
    }

    // ---------- A38 ----------

    private static byte[] Changed(byte[] valid)
    {
        var copy = (byte[])valid.Clone();
        copy[^5] ^= 0x5A;
        return copy;
    }

    private static byte[] OverDeclared(string id)
    {
        switch (id)
        {
            case "games-ktex-decode":
            case "games-ktex-file":
                // 4,097 wide is one over the targets' MaxWidth of 4,096.
                return KtexFileBytes(0, 4097, 16, 1025 * 8, new byte[1025 * 4 * 8]);
            case "games-zl-unpack":
            {
                var packed = Zlib.PackZL01(Pattern(100));
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(4), 33_554_433);
                return packed;
            }
            case "games-zl01":
            {
                var packed = Zl01Stream.Compress(Pattern(100));
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(4), 33_554_433);
                return packed;
            }
            default:
                return ChunksInput(1, 33_554_433, ZlibChunkStream.Compress(Pattern(100)));
        }
    }

    [Theory]
    [InlineData("games-ktex-decode")]
    [InlineData("games-ktex-file")]
    [InlineData("games-zl-unpack")]
    [InlineData("games-zl01")]
    [InlineData("games-zl-chunks")]
    public void a38_malformed_inputs_end_as_pass_and_never_as_a_finding(string id)
    {
        Assert.Null(Target(id).Expected);
        var valid = Valid(id);
        AssertPass(id, "valid", valid);
        AssertPass(id, "empty", []);
        AssertPass(id, "header cut short (3 bytes)", valid[..3]);
        AssertPass(id, "header cut short (6 bytes)", valid[..6]);
        AssertPass(id, "half the input", valid[..(valid.Length / 2)]);
        AssertPass(id, "one payload byte changed", Changed(valid));
        AssertPass(id, "declared size over the limits", OverDeclared(id));
        AssertPass(id, "1,048,577 bytes", new byte[1_048_577]);
        AssertPass(id, "1,048,577 bytes of a valid prefix", [.. valid, .. new byte[1_048_577 - valid.Length]]);
    }

    [Theory]
    [InlineData("games-ktex-decode")]
    [InlineData("games-ktex-file")]
    public void a38_a_texture_whose_format_number_is_3_passes(string id)
    {
        AssertPass(id, "format 3", KtexFileBytes(3u << 4, 8, 8, 0, new byte[64]));
        AssertPass(id, "format 3, 65535 square", KtexFileBytes(3u << 4, 65535, 65535, 0, new byte[8]));
    }
}
