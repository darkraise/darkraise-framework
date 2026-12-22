using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

internal sealed class Argon2Tests
{
    private sealed record Row(Argon2Kind Kind, int Parallelism, int MemoryKiB, int Passes, string Tag);

    // Tags of "password" with the salt "somesalt", without a secret or associated data. The first four are in the test
    // suite of the reference implementation; the rest were made with OpenSSL 4.1's Argon2.
    private static readonly Row[] Rows =
    [
        new(Argon2Kind.I, 1, 256, 2, "89e9029f4637b295beb027056a7336c414fadd43f6b208645281cb214a56452f"),
        new(Argon2Kind.I, 2, 256, 2, "4ff5ce2769a1d7f4c8a491df09d41a9fbe90e5eb02155a13e4c01e20cd4eab61"),
        new(Argon2Kind.Id, 1, 256, 2, "9dfeb910e80bad0311fee20f9c0e2b12c17987b4cac90c2ef54d5b3021c68bfe"),
        new(Argon2Kind.Id, 2, 256, 2, "6d093c501fd5999645e0ea3bf620d7b8be7fd2db59c20d9fff9539da2bf57037"),
        // The least memory: two blocks to a segment.
        new(Argon2Kind.D, 1, 8, 1, "c519e603ac603ec1aeb5b71ec44a6179e3f3975b14c0c97e3914c79e6363e178"),
        new(Argon2Kind.I, 1, 8, 1, "cbf2bce47e6d23999626143fabc5db69164743ee000ddd3f8895a6f82cfb9a6e"),
        new(Argon2Kind.Id, 1, 8, 1, "f137f8e186a403a679ccd0606e5ab5dcdafe43c1640855ac8c6e33e9bd63eeb3"),
        // 50 KiB over three lanes is used as 48, but hashed as 50.
        new(Argon2Kind.D, 3, 50, 2, "21eb2631cc87310119eb05100e182e5720c1013e69b9bde72de781278c608c3d"),
        new(Argon2Kind.I, 3, 50, 2, "d1f098425d3f2bd2725158ffd2e2c3a4cc58c0af3b431febc0e48327c29945a1"),
        new(Argon2Kind.Id, 3, 50, 2, "8a20181d48367e4edef46bd67a0ff6c8380834f300e58f2fa258fd5aaf079479"),
        // 130 blocks to a segment, two more than one block of addresses serves.
        new(Argon2Kind.D, 1, 523, 2, "b422fe913f34714344a8ffa314e2b1c10ccbddf6f4403ffb406a7eed86bcd4ea"),
        new(Argon2Kind.I, 1, 523, 2, "d1b0c2b29b376b343a561fb1d64da0ddd40e250267c15c912ed594e1d588a1a2"),
        new(Argon2Kind.Id, 1, 523, 2, "8c701a754ae1dc581155f70e142aaacb4187fa55b804374611c42b004405c27d"),
        // Tags of 4, 64, 65, 80, 96 and 97 bytes: above 64 the tag is a chain of digests, one longer from 97 bytes on. A
        // PuTTY key file takes 80.
        new(Argon2Kind.Id, 1, 8, 1, "6b7a947d"),
        new(
            Argon2Kind.Id,
            1,
            8,
            1,
            "1437f91898f231ac18bc80cbcd32883b34264c2927195fec7a7773226927033688422945a19069302e7e70233131350f89cb8a96daa78cee92f6b8416a5efd6c"
        ),
        new(
            Argon2Kind.Id,
            1,
            8,
            1,
            "8312a1bdee14a6d32536e6431973022d944b1083e293aac8591b4a5efce2e2a31136619e4dca5f7b66c2e276d63493204d058460930f1ab523546bb4d324361ddd"
        ),
        new(
            Argon2Kind.Id,
            1,
            8,
            1,
            "480ffa590fee1d2dcc1ec3edf01d080ca47970cc319d46b9895b8dd0068ae4960ecc8288802384ab8411e7314942761ac95ee0b71514f8024ecbeb4d9af17ee6"
                + "058958b6c65ab521f64400b4d2298f2c"
        ),
        new(
            Argon2Kind.Id,
            1,
            8,
            1,
            "bc6171b9335c4f17fcca090bbbbccaef8e53b648ef45717fc574360b90fd174c8e35e745a8283348643f0707937324f2d2ee9146a024f960e00f7ff428feee5f"
                + "7979906fd494694eb5db638717a0287ee077de26263150017034e217138da1e5"
        ),
        new(
            Argon2Kind.Id,
            1,
            8,
            1,
            "2e7fd9bc96710711d9b230607ac7ce8ce0906921536b6fe10f43463ed9821f2ef7fbf51bbde7e16ccd4726f857f867fa5f0436b5c5f6f05c7b771d89a599514c"
                + "838343d875f6be3f9ccb260439f3d79db15c2a0477a905d60889816128419aa7d2"
        ),
    ];

    // RFC 9106, sections 5.1 to 5.3: four lanes, a secret and associated data.
    [Theory]
    [InlineData(Argon2Kind.D, "512b391b6f1162975371d30919734294f868e3be3984f3c1a13a4db9fabe4acb")]
    [InlineData(Argon2Kind.I, "c814d9d1dc7f37aa13f0d77f2494bda1c8de6b016dd388d29952a4c4672b6ce8")]
    [InlineData(Argon2Kind.Id, "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659")]
    public void Derive_gives_the_tags_of_the_specification(Argon2Kind kind, string expected)
    {
        byte[] tag = new byte[32];
        Argon2.Derive(
            kind,
            password: Repeated(1, 32),
            salt: Repeated(2, 16),
            secret: Repeated(3, 8),
            associatedData: Repeated(4, 12),
            parallelism: 4,
            memoryKiB: 32,
            passes: 3,
            tag,
            CancellationToken.None
        );
        Assert.Equal(expected, Convert.ToHexStringLower(tag));
    }

    [Fact]
    public void Derive_agrees_with_other_implementations()
    {
        List<string> wrong = [];
        foreach (Row row in Rows)
        {
            string tag = Derive(
                row.Kind,
                "password"u8,
                "somesalt"u8,
                row.Parallelism,
                row.MemoryKiB,
                row.Passes,
                row.Tag.Length / 2
            );
            if (tag != row.Tag)
            {
                wrong.Add($"{row} but was {tag}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void An_empty_password_is_a_password()
    {
        // OpenSSL 4.1 gives the same tag.
        Assert.Equal(
            "65eeedf51f4006be43eb26d1214182a97d5087767e3487bfbc849dd328145651",
            Derive(Argon2Kind.Id, [], "somesalt"u8, parallelism: 1, memoryKiB: 8, passes: 1, tagLength: 32)
        );
    }

    // RFC 9106, section 3.1, the shortest salt the reference implementation takes, and the most memory one array holds.
    // Eight times 2^29 lanes is 0 in 32 bits.
    [Theory]
    [InlineData("kind", 3, 1, 8, 1, 8, 4)]
    [InlineData("kind", -1, 1, 8, 1, 8, 4)]
    [InlineData("parallelism", 2, 0, 8, 1, 8, 4)]
    [InlineData("memoryKiB", 2, 1, 7, 1, 8, 4)]
    [InlineData("memoryKiB", 2, 2, 15, 1, 8, 4)]
    [InlineData("memoryKiB", 2, 1 << 29, 1 << 23, 1, 8, 4)]
    [InlineData("memoryKiB", 2, 1, 1 << 24, 1, 8, 4)]
    [InlineData("memoryKiB", 2, 1, int.MaxValue, 1, 8, 4)]
    [InlineData("passes", 2, 1, 8, 0, 8, 4)]
    [InlineData("salt", 2, 1, 8, 1, 7, 4)]
    [InlineData("output", 2, 1, 8, 1, 8, 3)]
    public void Parameters_outside_the_limits_are_refused(
        string refused,
        int kind,
        int parallelism,
        int memoryKiB,
        int passes,
        int saltLength,
        int tagLength
    )
    {
        ArgumentException error = Assert.ThrowsAny<ArgumentException>(() =>
            Derive((Argon2Kind)kind, "password"u8, new byte[saltLength], parallelism, memoryKiB, passes, tagLength)
        );
        Assert.Equal(refused, error.ParamName);
    }

    [Fact]
    public void A_cancelled_token_stops_the_derivation_before_it_starts()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        AssertCancelled(source, passes: 1);
    }

    // At this many passes the derivation ends within the test's limit only if the token is read while it runs.
    [Fact(Timeout = 10_000)]
    public void Cancelling_stops_a_derivation_that_runs()
    {
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        AssertCancelled(source, passes: int.MaxValue);
    }

    private static void AssertCancelled(CancellationTokenSource source, int passes)
    {
        byte[] tag = Repeated(0xA5, 32);
        OperationCanceledException cancelled = Assert.Throws<OperationCanceledException>(() =>
            Argon2.Derive(
                Argon2Kind.Id,
                "password"u8,
                "somesalt"u8,
                secret: [],
                associatedData: [],
                parallelism: 1,
                memoryKiB: 8,
                passes,
                tag,
                source.Token
            )
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);
        Assert.Equal(Repeated(0xA5, 32), tag);
    }

    private static string Derive(
        Argon2Kind kind,
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int parallelism,
        int memoryKiB,
        int passes,
        int tagLength
    )
    {
        byte[] tag = new byte[tagLength];
        Argon2.Derive(
            kind,
            password,
            salt,
            secret: [],
            associatedData: [],
            parallelism,
            memoryKiB,
            passes,
            tag,
            CancellationToken.None
        );
        return Convert.ToHexStringLower(tag);
    }

    private static byte[] Repeated(byte value, int count)
    {
        byte[] bytes = new byte[count];
        Array.Fill(bytes, value);
        return bytes;
    }
}
