using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class AesCtrTests
{
    // More than the keystream the cipher makes at once, whatever that is, and not a whole number of blocks.
    private const int Long = 20_011;

    // NIST SP 800-38A sections F.5.1, F.5.3 and F.5.5. Decrypting is the same operation.
    [Theory]
    [InlineData(
        "2b7e151628aed2a6abf7158809cf4f3c",
        "874d6191b620e3261bef6864990db6ce9806f66b7970fdff8617187bb9fffdff5ae4df3edbd5d35e5b4f09020db03eab1e031dda2fbe03d1792170a0f3009cee"
    )]
    [InlineData(
        "8e73b0f7da0e6452c810f32b809079e562f8ead2522c6b7b",
        "1abc932417521ca24f2b0459fe7e6e0b090339ec0aa6faefd5ccc2c6f4ce8e941e36b26bd1ebc670d1bd1d665620abf74f78a7f6d29809585a97daec58c6b050"
    )]
    [InlineData(
        "603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4",
        "601ec313775789a5b7a7f504bbf3d228f443e3ca4d62b59aca84e990cacaf5c52b0930daa23de94ce87017ba2d84988ddfc9c58db67aada613c2dd08457941a6"
    )]
    public void Counter_mode_is_the_one_of_nist(string key, string ciphertext)
    {
        const string Counter = "f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff";
        byte[] plaintext = Convert.FromHexString(
            "6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17ad2b417be66c3710"
        );
        byte[] data = [.. plaintext];

        Transform(key, Counter, data);
        Assert.Equal(Convert.FromHexString(ciphertext), data);

        Transform(key, Counter, data);
        Assert.Equal(plaintext, data);
    }

    // FIPS 197 appendix C: the keystream's first block is the cipher of the counter.
    [Theory]
    [InlineData("000102030405060708090a0b0c0d0e0f", "69c4e0d86a7b0430d8cdb78070b4c55a")]
    [InlineData("000102030405060708090a0b0c0d0e0f1011121314151617", "dda97ca4864cdfe06eaf70a0ec0d7191")]
    [InlineData("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f", "8ea2b7ca516745bfeafc49904b496089")]
    public void The_block_cipher_is_the_one_of_fips_197(string key, string ciphertext)
    {
        byte[] data = new byte[AesCtr.BlockSize];

        Transform(key, "00112233445566778899aabbccddeeff", data);

        Assert.Equal(Convert.FromHexString(ciphertext), data);
    }

    // Counters that carry out of each half, wrap to zero, and do neither.
    [Theory]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("000000000000000000000000fffffffe")]
    [InlineData("0123456789abcdeffffffffffffffffd")]
    [InlineData("fffffffffffffffffffffffffffffffe")]
    [InlineData("ffffffffffffffffffffffffffffffff")]
    public void The_keystream_is_the_one_made_block_by_block(string counter)
    {
        foreach (int keySize in new[] { 16, 24, 32 })
        {
            byte[] key = Bytes(keySize, keySize);
            byte[] data = Bytes(38, Long);
            byte[] expected = BlockByBlock(key, Convert.FromHexString(counter), data);

            using var cipher = new AesCtr(key, Convert.FromHexString(counter));
            cipher.Transform(data);

            Assert.True(data.AsSpan().SequenceEqual(expected), $"a key of {keySize} bytes");
        }
    }

    [Fact]
    public void Data_in_two_parts_goes_on_inside_a_block()
    {
        byte[] key = Bytes(1, 32);
        byte[] counter = Bytes(2, AesCtr.BlockSize);
        byte[] source = Bytes(3, 100);
        byte[] expected = BlockByBlock(key, counter, source);
        for (int first = 0; first <= source.Length; first++)
        {
            byte[] data = [.. source];
            using var cipher = new AesCtr(key, counter);

            cipher.Transform(data.AsSpan(0, first));
            cipher.Transform(data.AsSpan(first));

            Assert.True(data.AsSpan().SequenceEqual(expected), $"{first} bytes first");
        }
    }

    [Fact]
    public void Data_in_parts_of_any_length_is_the_data_as_a_whole()
    {
        byte[] key = Bytes(4, 16);
        byte[] counter = Bytes(5, AesCtr.BlockSize);
        byte[] data = Bytes(6, 3 * Long);
        byte[] expected = BlockByBlock(key, counter, data);
        var random = new Random(7);
        using var cipher = new AesCtr(key, counter);

        Span<byte> rest = data;
        while (!rest.IsEmpty)
        {
            int part = Math.Min(random.Next(2) == 0 ? random.Next(70) : random.Next(9000), rest.Length);
            cipher.Transform(rest[..part]);
            rest = rest[part..];
        }

        Assert.True(data.AsSpan().SequenceEqual(expected));
    }

    [Fact]
    public void Transforming_allocates_nothing()
    {
        using var cipher = new AesCtr(Bytes(8, 32), Bytes(9, AesCtr.BlockSize));
        byte[] small = new byte[36];
        byte[] large = new byte[32_788];
        cipher.Transform(large);
        cipher.Transform(small);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            cipher.Transform(small);
            cipher.Transform(large);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_disposed_cipher_works_no_more()
    {
        var cipher = new AesCtr(Bytes(10, 16), Bytes(11, AesCtr.BlockSize));
        byte[] data = new byte[5];
        cipher.Transform(data);

        cipher.Dispose();
        cipher.Dispose();

        Assert.Throws<ObjectDisposedException>(() => cipher.Transform(data));
        Assert.Throws<ObjectDisposedException>(() => cipher.Transform([]));
    }

    // A pinned array counts as the oldest generation from the start; one that a collection may move starts in the youngest.
    [Fact]
    public void The_keystream_is_never_moved_and_Dispose_clears_it()
    {
        var cipher = new AesCtr(Bytes(12, 32), Bytes(13, AesCtr.BlockSize));
        byte[] keystream = KeystreamOf(cipher);
        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(keystream));
        cipher.Transform(new byte[5]);
        Assert.True(keystream.AsSpan().ContainsAnyExcept((byte)0));

        cipher.Dispose();
        Assert.False(keystream.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void A_span_of_a_wrong_length_is_refused()
    {
        foreach (int keySize in new[] { 0, 15, 17, 31, 33, 64 })
        {
            Assert.Throws<ArgumentException>(() => new AesCtr(new byte[keySize], new byte[AesCtr.BlockSize]));
        }

        Assert.Throws<ArgumentException>(() => new AesCtr(new byte[16], new byte[15]));
        Assert.Throws<ArgumentException>(() => new AesCtr(new byte[16], new byte[17]));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_keystream")]
    private static extern ref byte[] KeystreamOf(AesCtr cipher);

    private static void Transform(string key, string counter, byte[] data)
    {
        using var cipher = new AesCtr(Convert.FromHexString(key), Convert.FromHexString(counter));
        cipher.Transform(data);
    }

    // SP 800-38A section 6.5 as it is written: each counter encrypted by itself and raised by one from its last byte on.
    private static byte[] BlockByBlock(byte[] key, byte[] counter, byte[] data)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] next = [.. counter];
        byte[] result = [.. data];
        for (int at = 0; at < result.Length; at += AesCtr.BlockSize)
        {
            byte[] keystream = aes.EncryptEcb(next, PaddingMode.None);
            for (int i = 0; i < AesCtr.BlockSize && at + i < result.Length; i++)
            {
                result[at + i] ^= keystream[i];
            }

            for (int i = AesCtr.BlockSize - 1; i >= 0 && ++next[i] == 0; i--) { }
        }

        return result;
    }

    private static byte[] Bytes(int seed, int length)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}
