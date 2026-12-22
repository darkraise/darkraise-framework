using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class KeccakTests
{
    private delegate void Function(ReadOnlySpan<byte> message, Span<byte> output);

    // The messages of these two tables are 0xA3 bytes, as in NIST's examples for FIPS 202, which hold the rows of 0 and 200.
    // The rows around the end of a function's block were computed with OpenSSL.
    [Theory]
    [InlineData(256, 0, "a7ffc6f8bf1ed76651c14756a061d662f580ff4de43b49fa82d80a4b80f8434a")]
    [InlineData(256, 135, "d51927265ca4bf0cc8b4453387700918c03f8894e395ad437d4573f3be4d2c34")]
    [InlineData(256, 136, "0adf6bfb359ae40019b67d8c49c361574b70242a6b752de6f9e0d426ca177f7a")]
    [InlineData(256, 137, "e2fa06eaa22fe60106af67d5f6ea093fe58f07d2dcfb06d51057953f114849a7")]
    [InlineData(256, 200, "79f38adec5c20307a98ef76e8324afbfd46cfd81b22e3973c65fa1bd9de31787")]
    [InlineData(
        512,
        0,
        "a69f73cca23a9ac5c8b567dc185a756e97c982164fe25859e0d1dcc1475c80a615b2123af1f5f94c11e3e9402c3ac558f500199d95b6d3e301758586281dcd26"
    )]
    [InlineData(
        512,
        71,
        "3179c85b18c790518b1ddb02e6953b01b2d01ff72409b1ce0b38828c710ab7c0bd98f0a5c5861692c3954d8ce4fb02da42560be129c4dd5b3eadcb02908676e0"
    )]
    [InlineData(
        512,
        72,
        "d24ce75b87c7be36e3fedbaa285f563d3efcc13663f5eb2fdd0c60033dab04e894d343b3971bc0c9ba30e0dde18106cbaaa955c8c3c0bf1ec3490aafcae15788"
    )]
    [InlineData(
        512,
        73,
        "b5d2e4263c9ee9c66993a29db88c04a479df53ad69fb6742dffb0789a14e35fe46bc0f3a8bac7a2b83335b9b4ebb05b07fce2960a790e628a1dde08eb6bb22e0"
    )]
    [InlineData(
        512,
        200,
        "e76dfad22084a8b1467fcf2ffa58361bec7628edf5f3fdc0e4805dc48caeeca81b7c13c30adf52a3659584739a2df46be589c51ca1a4a8416df6545a1ce8ba00"
    )]
    public void Sha3_of_fips_202(int bits, int length, string expected)
    {
        Function function = bits == 256 ? Keccak.Sha3_256 : Keccak.Sha3_512;
        byte[] hash = new byte[bits / 8];
        function(Enumerable.Repeat((byte)0xA3, length).ToArray(), hash);
        Assert.Equal(expected, Convert.ToHexStringLower(hash));
    }

    // The first and the last 32 of 512 bytes, which take four blocks of either function.
    [Theory]
    [InlineData(
        128,
        0,
        "7f9c2ba4e88f827d616045507605853ed73b8093f6efbc88eb1a6eacfa66ef26",
        "43e41b45a653f2a5c4492c1add544512dda2529833462b71a41a45be97290b6f"
    )]
    [InlineData(
        128,
        167,
        "e783d770f81839ef4c1584c25275d85110fae5d7cb94ae5dbeebefb328c8034d",
        "95570eb02954e6ef7fe3b0d33f9b74568ca3f094cf411b0986d75f8e68914bb4"
    )]
    [InlineData(
        128,
        168,
        "4d24ec06f7d2b3a71ca0a1b0f3ac5ce970beebd83008e7497dd72cfc34c967aa",
        "b2621b1de6288480bbd6f722e247f202b29a013f04b96750c77b8e5d5b79ca6c"
    )]
    [InlineData(
        128,
        169,
        "ce80283ed531d1b216a242bf6352921104a4b1b5e41c25adf13573b106146045",
        "f516ad8196ad44e7f067b861a562101a6437e3963638b84dd3ce3a6c1902ba0a"
    )]
    [InlineData(
        128,
        200,
        "131ab8d2b594946b9c81333f9bb6e0ce75c3b93104fa3469d3917457385da037",
        "44c9fb359fd56ac0a9a75a743cff6862f17d7259ab075216c0699511643b6439"
    )]
    [InlineData(
        256,
        0,
        "46b9dd2b0ba88d13233b3feb743eeb243fcd52ea62b81b82b50c27646ed5762f",
        "ab0bae316339894304e35877b0c28a9b1fd166c796b9cc258a064a8f57e27f2a"
    )]
    [InlineData(
        256,
        135,
        "36acdc8ec09dad14523122174245fb10f297998ec08d524d65c90fe57ac0d006",
        "b4a6ff9b232946427fb9f4550eb40db6cb35d428900ac86a31720d355496bf0b"
    )]
    [InlineData(
        256,
        136,
        "ed6a19aeeec3d80f588cc95d705e6c3244a0586d2b15fb0f27070f3002e864e0",
        "6f29a5d1f183f1e0f20343883c1210bde2afbf35959cc405798449d261ab258a"
    )]
    [InlineData(
        256,
        137,
        "fb3cb4ff0b116bbe00040673d4767ef51798acaf30c24f66c73a79421954d698",
        "7c0ba996b61c39668746c2333535a91b5991f5c6057d31f49d90a454a4f95530"
    )]
    [InlineData(
        256,
        200,
        "cd8a920ed141aa0407a22d59288652e9d9f1a7ee0c1e7c1ca699424da84a904d",
        "6a1a9d7846436e4dca5728b6f760eef0ca92bf0be5615e96959d767197a0beeb"
    )]
    public void Shake_of_fips_202(int bits, int length, string first, string last)
    {
        Function function = bits == 128 ? Shake128InOnePiece : Keccak.Shake256;
        byte[] output = new byte[512];
        function(Enumerable.Repeat((byte)0xA3, length).ToArray(), output);
        Assert.Equal(first, Convert.ToHexStringLower(output.AsSpan(0, 32)));
        Assert.Equal(last, Convert.ToHexStringLower(output.AsSpan(480)));
    }

    [Fact]
    public void Sha3_256_equals_the_platforms() =>
        AssertEqualOnEveryLength(
            SHA3_256.IsSupported,
            Keccak.Sha3_256,
            static (message, output) => SHA3_256.HashData(message, output),
            Keccak.Sha3_256Size
        );

    [Fact]
    public void Sha3_512_equals_the_platforms() =>
        AssertEqualOnEveryLength(
            SHA3_512.IsSupported,
            Keccak.Sha3_512,
            static (message, output) => SHA3_512.HashData(message, output),
            Keccak.Sha3_512Size
        );

    [Fact]
    public void Shake128_equals_the_platforms() =>
        AssertEqualOnEveryLength(Shake128.IsSupported, Shake128InOnePiece, Shake128.HashData, outputLength: null);

    [Fact]
    public void Shake256_equals_the_platforms() =>
        AssertEqualOnEveryLength(Shake256.IsSupported, Keccak.Shake256, Shake256.HashData, outputLength: null);

    [Fact]
    public void Shake128_reads_the_same_bytes_in_pieces_of_any_length()
    {
        byte[] message = [1, 2, 3];
        int[] pieces = [1, 0, 7, 8, 9, 143, 1, 168, 167, 2, 336, 3, 5, 340, 16];
        byte[] whole = new byte[pieces.Sum()];
        Shake128InOnePiece(message, whole);

        byte[] pieced = new byte[whole.Length];
        Keccak.Reader reader = Keccak.Shake128(message);
        int at = 0;
        foreach (int piece in pieces)
        {
            reader.Read(pieced.AsSpan(at, piece));
            at += piece;
        }

        Assert.Equal(whole, pieced);
    }

    [Fact]
    public void Clear_leaves_nothing_of_the_state()
    {
        Keccak.Reader reader = Keccak.Shake128([1, 2, 3]);
        byte[] rest = new byte[Keccak.Shake128Rate];
        reader.Read(rest.AsSpan(0, 8));
        reader.Clear();
        reader.Read(rest.AsSpan(8));
        Assert.Equal(new byte[Keccak.Shake128Rate - 8], rest[8..]);

        // The next block shows the lanes that no read reaches: it is the permutation of the zero state.
        byte[] next = new byte[32];
        reader.Read(next);
        Assert.Equal("e7dde140798f25f18a47c033f9ccd584eea95aa61e2698d54d49806f304715bd", Convert.ToHexStringLower(next));
    }

    [Fact]
    public void A_hash_of_another_length_is_refused()
    {
        foreach (int length in new[] { 0, 31, 33, 64 })
        {
            Assert.Throws<ArgumentException>(() => Keccak.Sha3_256([], new byte[length]));
        }

        foreach (int length in new[] { 0, 32, 63, 65 })
        {
            Assert.Throws<ArgumentException>(() => Keccak.Sha3_512([], new byte[length]));
        }
    }

    [Fact]
    public void No_function_allocates()
    {
        Assert.SkipWhen(
            typeof(Keccak).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "an unoptimized build allocates to read a constant table"
        );
        byte[] message = new byte[400];
        byte[] output = new byte[400];
        long before = 0;
        for (int round = 0; round < 3; round++)
        {
            before = GC.GetAllocatedBytesForCurrentThread();
            Keccak.Sha3_256(message, output.AsSpan(0, Keccak.Sha3_256Size));
            Keccak.Sha3_512(message, output.AsSpan(0, Keccak.Sha3_512Size));
            Keccak.Shake256(message, output);
            Shake128InOnePiece(message, output);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static void Shake128InOnePiece(ReadOnlySpan<byte> message, Span<byte> output)
    {
        Keccak.Reader reader = Keccak.Shake128(message);
        reader.Read(output);
    }

    // Without a length of its own the output grows as the message shrinks, so both cross the ends of blocks.
    private static void AssertEqualOnEveryLength(bool isSupported, Function kernel, Function platform, int? outputLength)
    {
        Assert.SkipUnless(isSupported, "the platform does not have the function");
        byte[] message = new byte[400];
        new Random(202).NextBytes(message);
        List<int> failing = [];
        for (int length = 0; length <= message.Length; length++)
        {
            byte[] expected = new byte[outputLength ?? message.Length - length + 1];
            byte[] actual = new byte[expected.Length];
            platform(message.AsSpan(0, length), expected);
            kernel(message.AsSpan(0, length), actual);
            if (!actual.AsSpan().SequenceEqual(expected))
            {
                failing.Add(length);
            }
        }

        Assert.True(failing.Count == 0, "failing lengths: " + string.Join(", ", failing));
    }
}
