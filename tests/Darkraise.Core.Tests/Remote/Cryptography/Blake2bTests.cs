using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class Blake2bTests
{
    // RFC 7693, section 2.6. The kernel has its own copy, so a wrong word in either breaks the self-test.
    private static readonly ulong[] InitializationVector =
    [
        0x6A09E667F3BCC908,
        0xBB67AE8584CAA73B,
        0x3C6EF372FE94F82B,
        0xA54FF53A5F1D36F1,
        0x510E527FADE682D1,
        0x9B05688C2B3E6C1F,
        0x1F83D9ABFB41BD6B,
        0x5BE0CD19137E2179,
    ];

    [Fact]
    public void Hash_of_abc_is_the_example_of_the_specification()
    {
        // RFC 7693, Appendix A.
        Assert.Equal(
            "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d1"
                + "7d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            Hash("abc"u8, 64)
        );
    }

    // RFC 7693, Appendix E: 48 hashes of generated messages, every second one keyed, and one hash over all of them.
    [Fact]
    public void The_self_test_of_the_specification_passes()
    {
        Blake2b all = default;
        all.Init(32);
        foreach (int size in (int[])[20, 32, 48, 64])
        {
            foreach (int length in (int[])[0, 3, 128, 129, 255, 1024])
            {
                byte[] message = SelfTestSequence(length);
                byte[] digest = new byte[size];
                Blake2b.Hash(message, digest);
                all.Update(digest);
                all.Update(KeyedHash(SelfTestSequence(size), message, size));
            }
        }

        byte[] result = new byte[32];
        all.Finish(result);
        Assert.Equal("c23a7800d98123bd10f506c61e29da5603d763b8bbad2e737f5e765a7bccd475", Convert.ToHexStringLower(result));
    }

    // The messages are the bytes 0, 1, 2 and so on; the digests are those of CPython's hashlib.
    [Theory]
    [InlineData(0, "0e5751c026e543b2e8ab2eb06099daa1d1e5df47778f7787faab45cdf12fe3a8")]
    [InlineData(1, "03170a2e7597b7b7e3d84c05391d139a62b157e78786d8c082f29dcf4c111314")]
    [InlineData(127, "f2fe67ff342e21b8f45e8f2e0bcd1d9243245d50ee6c78042e9c491388791c72")]
    [InlineData(128, "c3582f71ebb2be66fa5dd750f80baae97554f3b015663c8be377cfcb2488c1d1")]
    [InlineData(129, "f7f3c46ba2564ff4c4c162da1f5b605f9f1c4aa6a20652a9f9a337c1a2f5b9c9")]
    [InlineData(255, "1d0850ee9bca0abc9601e9deabe1418fedec2fb6ac4150bd5302d2430f9be943")]
    [InlineData(256, "39a7eb9fedc19aabc83425c6755dd90e6f9d0c804964a1f4aaeea3b9fb599835")]
    [InlineData(257, "45f7f084c30bac7cbae2e1963bc6e6b0d8cb227a12927e97fb941d288fb1f9a3")]
    public void Hash_agrees_with_another_implementation_around_a_block(int length, string expected) =>
        Assert.Equal(expected, Hash(Counting(length), 32));

    // One hash, made by CPython's hashlib too, over the digests of every size from 1 to 64 bytes of ten messages each.
    [Fact]
    public void Every_digest_size_agrees_with_another_implementation()
    {
        Blake2b all = default;
        all.Init(32);
        for (int size = 1; size <= Blake2b.MaxDigestSize; size++)
        {
            foreach (int length in (int[])[0, 1, 127, 128, 129, 255, 256, 257, 384, 385])
            {
                byte[] digest = new byte[size];
                Blake2b.Hash(Counting(length), digest);
                all.Update(digest);
            }
        }

        byte[] result = new byte[32];
        all.Finish(result);
        Assert.Equal("9eee039813fed10a92b28085fd857e76a0665efbc0bca3146ef4061217c82926", Convert.ToHexStringLower(result));
    }

    // The digest of the bytes from 0 to 256, by CPython's hashlib, whatever the pieces they come in.
    [Fact]
    public void A_message_in_pieces_hashes_like_the_whole()
    {
        const string expected =
            "d8bfe068de0b4f9fa876a3f8024eb9f7b0029fd5dcf251199e065cee89e1a282"
            + "c8dbf0442f2ade7294ac1c6be19b388dc990c34d8cb79f5f10c54fa813834fda";
        byte[] message = Counting(257);
        Assert.Equal(expected, Hash(message, 64));

        byte[] digest = new byte[64];
        List<int> wrong = [];
        for (int split = 0; split <= message.Length; split++)
        {
            Blake2b hash = default;
            hash.Init(64);
            hash.Update(message.AsSpan(0, split));
            hash.Update(message.AsSpan(split));
            hash.Finish(digest);
            if (Convert.ToHexStringLower(digest) != expected)
            {
                wrong.Add(split);
            }
        }

        Assert.Empty(wrong);

        Blake2b bytewise = default;
        bytewise.Init(64);
        for (int i = 0; i < message.Length; i++)
        {
            bytewise.Update(message.AsSpan(i, 1));
        }

        bytewise.Finish(digest);
        Assert.Equal(expected, Convert.ToHexStringLower(digest));
    }

    // The bytes from 0 to 127 as the last block of a message of 2^32 + 128 bytes. The word comes from a Python implementation
    // of the function F that agrees with hashlib.
    [Fact]
    public void The_count_is_wider_than_32_bits()
    {
        ulong[] state = [.. InitializationVector];
        state[0] ^= 0x01010040;
        Blake2b.Compress(state, Counting(Blake2b.BlockSize), (1UL << 32) + Blake2b.BlockSize, last: true);
        Assert.Equal(0x6E95BF97CD474F4AUL, state[0]);
    }

    [Fact]
    public void Init_drops_an_unfinished_message()
    {
        Blake2b hash = default;
        hash.Init(64);
        hash.Update(Counting(200));
        hash.Init(64);
        hash.Update("abc"u8);
        byte[] digest = new byte[64];
        hash.Finish(digest);
        Assert.Equal(Hash("abc"u8, 64), Convert.ToHexStringLower(digest));
    }

    [Fact]
    public void A_digest_outside_1_to_64_bytes_is_refused()
    {
        Assert.Equal("digestSize", Assert.Throws<ArgumentOutOfRangeException>(() => Blake2b.Hash("abc"u8, [])).ParamName);
        Assert.Equal(
            "digestSize",
            Assert.Throws<ArgumentOutOfRangeException>(() => Blake2b.Hash("abc"u8, new byte[65])).ParamName
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Finish_refuses_a_digest_of_another_size_than_Init_was_given(int size)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
        {
            Blake2b hash = default;
            hash.Init(32);
            hash.Finish(new byte[size]);
        });
        Assert.Equal("digest", error.ParamName);
    }

    [Fact]
    public void Hashing_allocates_nothing()
    {
        Assert.SkipWhen(
            typeof(Blake2b).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "Unoptimized code allocates each time it reads a constant table: run this in Release."
        );
        byte[] message = Counting(300);
        byte[] digest = new byte[64];
        Blake2b.Hash(message, digest);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Blake2b.Hash(message, digest);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Finish_leaves_nothing_of_the_message_behind()
    {
        Blake2b hash = default;
        hash.Init(32);
        hash.Update(Counting(200));
        Assert.True(MemoryMarshal.AsBytes(new Span<Blake2b>(ref hash)).ContainsAnyExcept((byte)0));

        hash.Finish(new byte[32]);
        Assert.False(MemoryMarshal.AsBytes(new Span<Blake2b>(ref hash)).ContainsAnyExcept((byte)0));
    }

    private static string Hash(ReadOnlySpan<byte> message, int size)
    {
        byte[] digest = new byte[size];
        Blake2b.Hash(message, digest);
        return Convert.ToHexStringLower(digest);
    }

    private static byte[] Counting(int length)
    {
        byte[] bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)i;
        }

        return bytes;
    }

    // Appendix E's Fibonacci generator, seeded with the length it is asked for.
    private static byte[] SelfTestSequence(int length)
    {
        byte[] bytes = new byte[length];
        uint a = 0xDEAD4BAD * (uint)length;
        uint b = 1;
        for (int i = 0; i < length; i++)
        {
            uint t = a + b;
            a = b;
            b = t;
            bytes[i] = (byte)(t >> 24);
        }

        return bytes;
    }

    // The module needs no keyed hash and the kernel offers none, so the self-test's are built from its compression
    // function: the key's length goes into the first state word, and the padded key is the first block.
    private static byte[] KeyedHash(byte[] key, byte[] message, int size)
    {
        ulong[] state = [.. InitializationVector];
        state[0] ^= 0x01010000 ^ ((ulong)key.Length << 8) ^ (ulong)size;
        byte[] padded = new byte[Blake2b.BlockSize];
        key.CopyTo(padded, 0);
        byte[] input = [.. padded, .. message];
        for (int at = 0; at < input.Length; at += Blake2b.BlockSize)
        {
            byte[] block = new byte[Blake2b.BlockSize];
            int count = Math.Min(Blake2b.BlockSize, input.Length - at);
            input.AsSpan(at, count).CopyTo(block);
            Blake2b.Compress(state, block, (ulong)(at + count), last: at + count == input.Length);
        }

        byte[] digest = new byte[64];
        for (int i = 0; i < state.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(digest.AsSpan(8 * i), state[i]);
        }

        return digest[..size];
    }
}
