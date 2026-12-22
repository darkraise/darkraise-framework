using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class Poly1305Tests
{
    private delegate void BlocksPath(ref Poly1305 mac, ReadOnlySpan<byte> blocks);

    private delegate void XorPath(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination);

    private static readonly (string Name, BlocksPath Blocks)[] Paths =
    [
        ("scalar", static (ref Poly1305 mac, ReadOnlySpan<byte> blocks) => mac.BlocksScalar(blocks)),
        ("128-bit", static (ref Poly1305 mac, ReadOnlySpan<byte> blocks) => mac.BlocksV128(blocks)),
        ("detected", static (ref Poly1305 mac, ReadOnlySpan<byte> blocks) => mac.Blocks(blocks)),
    ];

    // The kernels as the AEAD of RFC 8439 section 2.8 uses them, each ChaCha20 width beside a Poly1305 one.
    private static readonly (string Name, XorPath Xor, BlocksPath Blocks)[] Pairs =
    [
        ("scalar", ChaCha20.XorScalar, Paths[0].Blocks),
        ("128-bit", ChaCha20.XorV128, Paths[1].Blocks),
        ("256-bit", ChaCha20.XorV256, Paths[1].Blocks),
        ("detected", ChaCha20.Xor, Paths[2].Blocks),
    ];

    private static readonly BigInteger Modulus = (BigInteger.One << 130) - 5;
    private static readonly BigInteger HighBit = BigInteger.One << 128;
    private static readonly BigInteger Clamp = new UInt128(0x0ffffffc0ffffffc, 0x0ffffffc0fffffff);

    // Section 2.5.2 and appendix A.3 of RFC 8439.
    public static TheoryData<string, string, string> Answers =>
        new()
        {
            {
                "85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b",
                Hex("Cryptographic Forum Research Group"),
                "a8061dc1305136c6c22b8baf0c0127a9"
            },
            {
                "0000000000000000000000000000000000000000000000000000000000000000",
                new string('0', 128),
                "00000000000000000000000000000000"
            },
            {
                "0000000000000000000000000000000036e5f6b5c5e06070f0efca96227a863e",
                Hex(ChaCha20Tests.Submission),
                "36e5f6b5c5e06070f0efca96227a863e"
            },
            {
                "36e5f6b5c5e06070f0efca96227a863e00000000000000000000000000000000",
                Hex(ChaCha20Tests.Submission),
                "f3477e7cd95417af89a6b8794c310cf0"
            },
            {
                "1c9240a5eb55d38af333888604f6b5f0473917c1402b80099dca5cbc207075c0",
                Hex(ChaCha20Tests.Jabberwocky),
                "4541669a7eaaee61e708dc7cbcc5eb62"
            },
            {
                "0200000000000000000000000000000000000000000000000000000000000000",
                "ffffffffffffffffffffffffffffffff",
                "03000000000000000000000000000000"
            },
            {
                "02000000000000000000000000000000ffffffffffffffffffffffffffffffff",
                "02000000000000000000000000000000",
                "03000000000000000000000000000000"
            },
            {
                "0100000000000000000000000000000000000000000000000000000000000000",
                "fffffffffffffffffffffffffffffffff0ffffffffffffffffffffffffffffff11000000000000000000000000000000",
                "05000000000000000000000000000000"
            },
            {
                "0100000000000000000000000000000000000000000000000000000000000000",
                "fffffffffffffffffffffffffffffffffbfefefefefefefefefefefefefefefe01010101010101010101010101010101",
                "00000000000000000000000000000000"
            },
            {
                "0200000000000000000000000000000000000000000000000000000000000000",
                "fdffffffffffffffffffffffffffffff",
                "faffffffffffffffffffffffffffffff"
            },
            {
                "0100000000000000040000000000000000000000000000000000000000000000",
                "e33594d7505e43b900000000000000003394d7505e4379cd01000000000000000000000000000000000000000000000001000000000000000000000000000000",
                "14000000000000005500000000000000"
            },
            {
                "0100000000000000040000000000000000000000000000000000000000000000",
                "e33594d7505e43b900000000000000003394d7505e4379cd010000000000000000000000000000000000000000000000",
                "13000000000000000000000000000000"
            },
        };

    [Theory]
    [MemberData(nameof(Answers))]
    public void A_tag_is_the_one_of_the_rfc_on_every_path(string key, string message, string tag)
    {
        byte[] keyBytes = Convert.FromHexString(key);
        byte[] messageBytes = Convert.FromHexString(message);
        byte[] expected = Convert.FromHexString(tag);

        Assert.Equal(expected, Definition(keyBytes, messageBytes));
        foreach ((string name, BlocksPath blocks) in Paths)
        {
            Assert.True(Tag(blocks, keyBytes, messageBytes).AsSpan().SequenceEqual(expected), name);
        }
    }

    [Fact]
    public void Every_path_agrees_with_the_definition_on_every_length()
    {
        byte[] message = Bytes(1305, 1100);
        byte[] key = Bytes(20, Poly1305.KeySize);
        for (int length = 0; length <= message.Length; length++)
        {
            byte[] expected = Definition(key, message.AsSpan(0, length));
            foreach ((string name, BlocksPath blocks) in Paths)
            {
                byte[] actual = Tag(blocks, key, message.AsSpan(0, length));
                Assert.True(actual.AsSpan().SequenceEqual(expected), $"{name}, {length} bytes");
            }
        }
    }

    // The last block is chosen so that the accumulator ends at the modulus plus the distance: from 0 to 4 that is a value
    // the final reduction still has to subtract the modulus from, when the path has not done so, and beside them one it must
    // leave alone. With r = 1 the accumulator is the sum of the blocks and gets there unreduced; two blocks are too few for
    // that, and four would have to be all ones. At 2^27 a path that left the modulus in hands over 2^130 + 2^27 - 5, whose
    // carry goes all the way round and out of the lowest limb again.
    [Fact]
    public void An_accumulator_around_the_modulus_is_reduced_once()
    {
        var random = new Random(130);
        byte[] key = new byte[Poly1305.KeySize];
        for (int round = 0; round < 6; round++)
        {
            random.NextBytes(key);
            if (round < 3)
            {
                key.AsSpan(0, 16).Clear();
                key[0] = (byte)(1 << round);
            }

            BigInteger inverse = BigInteger.ModPow(Multiplier(key), Modulus - 2, Modulus);
            foreach (int blockCount in new[] { 3, 5, 6, 7, 8, 9 })
            {
                foreach (int distance in Enumerable.Range(-6, 15).Append(1 << 27))
                {
                    byte[] message = new byte[blockCount * Poly1305.BlockSize];
                    Span<byte> lastBlock = message.AsSpan(message.Length - Poly1305.BlockSize);
                    BigInteger last;
                    do
                    {
                        random.NextBytes(message);
                        BigInteger before = Accumulate(key, message.AsSpan(0, message.Length - Poly1305.BlockSize));
                        last = (((Modulus + distance) * inverse) - before - HighBit) % Modulus;
                        last += last.Sign < 0 ? Modulus : 0;
                    } while (last >= HighBit);

                    lastBlock.Clear();
                    last.TryWriteBytes(lastBlock, out _, isUnsigned: true);
                    Assert.Equal((distance + Modulus) % Modulus, Accumulate(key, message));
                    foreach ((string name, BlocksPath blocks) in Paths)
                    {
                        Assert.True(
                            Tag(blocks, key, message).AsSpan().SequenceEqual(Definition(key, message)),
                            $"{name}, key {round}, {blockCount} blocks, {distance}"
                        );
                    }
                }
            }
        }
    }

    // Full limbs everywhere: the largest r the clamp allows, blocks of ones, and a pad that carries out of the tag.
    [Fact]
    public void Blocks_of_ones_under_the_largest_key_carry_as_defined()
    {
        byte[] key = new byte[Poly1305.KeySize];
        key.AsSpan().Fill(0xff);
        byte[] message = new byte[40 * 16];
        message.AsSpan().Fill(0xff);
        for (int length = 0; length <= message.Length; length++)
        {
            byte[] expected = Definition(key, message.AsSpan(0, length));
            foreach ((string name, BlocksPath blocks) in Paths)
            {
                byte[] actual = Tag(blocks, key, message.AsSpan(0, length));
                Assert.True(actual.AsSpan().SequenceEqual(expected), $"{name}, {length} bytes");
            }
        }
    }

    [Fact]
    public void The_clamp_drops_the_bits_of_r_that_the_rfc_names_and_no_others()
    {
        byte[] message = Bytes(3, 100);
        byte[] key = Bytes(4, Poly1305.KeySize);
        byte[] tag = Tag(Paths[0].Blocks, key, message);
        for (int bit = 0; bit < 128; bit++)
        {
            byte[] altered = [.. key];
            altered[bit / 8] ^= (byte)(1 << (bit % 8));
            bool kept = !(Clamp >> bit).IsEven;
            Assert.True(Tag(Paths[0].Blocks, altered, message).AsSpan().SequenceEqual(tag) != kept, $"bit {bit}");
        }
    }

    [Fact]
    public void A_message_in_parts_has_the_tag_of_the_whole()
    {
        byte[] key = Bytes(5, Poly1305.KeySize);
        byte[] message = Bytes(6, 200);
        byte[] expected = Definition(key, message);
        for (int first = 0; first <= message.Length; first++)
        {
            Poly1305 mac = default;
            mac.Init(key);
            mac.Update(message.AsSpan(0, first));
            mac.Update(message.AsSpan(first));
            byte[] tag = new byte[Poly1305.TagSize];
            mac.Finish(tag);
            Assert.True(tag.AsSpan().SequenceEqual(expected), $"{first} bytes first");
        }

        Poly1305 single = default;
        single.Init(key);
        for (int i = 0; i < message.Length; i++)
        {
            single.Update(message.AsSpan(i, 1));
        }

        byte[] singleTag = new byte[Poly1305.TagSize];
        single.Finish(singleTag);
        Assert.Equal(expected, singleTag);
    }

    [Fact]
    public void Finish_clears_the_key_and_the_accumulator()
    {
        Poly1305 mac = default;
        mac.Init(Bytes(7, Poly1305.KeySize));
        mac.Update(Bytes(8, 45));
        Assert.True(MemoryMarshal.AsBytes(new Span<Poly1305>(ref mac)).ContainsAnyExcept((byte)0));

        mac.Finish(new byte[Poly1305.TagSize]);

        Assert.False(MemoryMarshal.AsBytes(new Span<Poly1305>(ref mac)).ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void A_span_of_a_wrong_length_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Tag(Paths[0].Blocks, new byte[31], []));
        Assert.Throws<ArgumentException>(() => Tag(Paths[0].Blocks, new byte[33], []));
        Assert.Throws<ArgumentException>(() => Finish(15));
        Assert.Throws<ArgumentException>(() => Finish(17));
        foreach ((_, BlocksPath blocks) in Paths)
        {
            Assert.Throws<ArgumentException>(() => Absorb(blocks, 33));
        }

        static void Finish(int length)
        {
            Poly1305 mac = default;
            mac.Init(new byte[Poly1305.KeySize]);
            mac.Finish(new byte[length]);
        }

        static void Absorb(BlocksPath blocks, int length)
        {
            Poly1305 mac = default;
            mac.Init(new byte[Poly1305.KeySize]);
            blocks(ref mac, new byte[length]);
        }
    }

    // Section 2.8.2 and appendix A.5 of RFC 8439.
    [Theory]
    [InlineData(
        "808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f",
        "070000004041424344454647",
        "50515253c0c1c2c3c4c5c6c7",
        "4c616469657320616e642047656e746c656d656e206f662074686520636c617373206f66202739393a204966204920636f756c64206f6666657220796f75206f6e6c79206f6e652074697020666f7220746865206675747572652c2073756e73637265656e20776f756c642062652069742e",
        "d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d63dbea45e8ca9671282fafb69da92728b1a71de0a9e060b2905d6a5b67ecd3b3692ddbd7f2d778b8c9803aee328091b58fab324e4fad675945585808b4831d7bc3ff4def08e4b7a9de576d26586cec64b6116",
        "1ae10b594f09e26a7e902ecbd0600691"
    )]
    [InlineData(
        "1c9240a5eb55d38af333888604f6b5f0473917c1402b80099dca5cbc207075c0",
        "000000000102030405060708",
        "f33388860000000000004e91",
        "496e7465726e65742d4472616674732061726520647261667420646f63756d656e74732076616c696420666f722061206d6178696d756d206f6620736978206d6f6e74687320616e64206d617920626520757064617465642c207265706c616365642c206f72206f62736f6c65746564206279206f7468657220646f63756d656e747320617420616e792074696d652e20497420697320696e617070726f70726961746520746f2075736520496e7465726e65742d447261667473206173207265666572656e6365206d6174657269616c206f7220746f2063697465207468656d206f74686572207468616e206173202fe2809c776f726b20696e2070726f67726573732e2fe2809d",
        "64a0861575861af460f062c79be643bd5e805cfd345cf389f108670ac76c8cb24c6cfc18755d43eea09ee94e382d26b0bdb7b73c321b0100d4f03b7f355894cf332f830e710b97ce98c8a84abd0b948114ad176e008d33bd60f982b1ff37c8559797a06ef4f0ef61c186324e2b3506383606907b6a7c02b0f9f6157b53c867e4b9166c767b804d46a59b5216cde7a4e99040c5a40433225ee282a1b0a06c523eaf4534d7f83fa1155b0047718cbc546a0d072b04b3564eea1b422273f548271a0bb2316053fa76991955ebd63159434ecebb4e466dae5a1073a6727627097a1049e617d91d361094fa68f0ff77987130305beaba2eda04df997b714d6c6f2c29a6ad5cb4022b02709b",
        "eead9d67890cbb22392336fea1851f38"
    )]
    public void The_kernels_compose_to_the_aead_of_the_rfc(
        string key,
        string nonce,
        string associatedData,
        string plaintext,
        string ciphertext,
        string tag
    )
    {
        foreach ((string name, XorPath xor, BlocksPath blocks) in Pairs)
        {
            (byte[] actual, byte[] actualTag) = Seal(
                xor,
                blocks,
                Convert.FromHexString(key),
                Convert.FromHexString(nonce),
                Convert.FromHexString(associatedData),
                Convert.FromHexString(plaintext)
            );
            Assert.True(actual.AsSpan().SequenceEqual(Convert.FromHexString(ciphertext)), name);
            Assert.True(actualTag.AsSpan().SequenceEqual(Convert.FromHexString(tag)), name);
        }
    }

    [Fact]
    public void The_kernels_compose_to_the_platforms_aead()
    {
        Assert.SkipUnless(ChaCha20Poly1305.IsSupported, "This platform has no ChaCha20-Poly1305.");
        var random = new Random(2026);
        foreach (int length in Enumerable.Range(0, 301).Concat([511, 512, 513, 1023, 1500, 4097, 20000, 40001]))
        {
            byte[] key = new byte[ChaCha20.KeySize];
            byte[] nonce = new byte[12];
            byte[] associatedData = new byte[random.Next(70)];
            byte[] plaintext = new byte[length];
            random.NextBytes(key);
            random.NextBytes(nonce);
            random.NextBytes(associatedData);
            random.NextBytes(plaintext);
            byte[] ciphertext = new byte[length];
            byte[] tag = new byte[Poly1305.TagSize];
            using (var platform = new ChaCha20Poly1305(key))
            {
                platform.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
            }

            foreach ((string name, XorPath xor, BlocksPath blocks) in Pairs)
            {
                (byte[] actual, byte[] actualTag) = Seal(xor, blocks, key, nonce, associatedData, plaintext);
                Assert.True(actual.AsSpan().SequenceEqual(ciphertext), $"{name}, {length} bytes: the ciphertext");
                Assert.True(actualTag.AsSpan().SequenceEqual(tag), $"{name}, {length} bytes: the tag");
            }
        }
    }

    // A modified case has the right ciphertext and a wrong tag, so its tag is the one thing that must differ. The nine cases
    // whose nonce is not 96 bits long are outside the construction, which has no other nonce.
    [Fact]
    public void The_kernels_compose_to_the_aead_of_wycheproof()
    {
        string path = RepositoryFiles.Path("tests/assets/verification/remote-vectors/chacha20-poly1305.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        var failures = new List<string>();
        int valid = 0;
        int modified = 0;
        int refused = 0;
        foreach (JsonElement test in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = $"case {test.GetProperty("id").GetInt32()}";
            bool isValid = test.GetProperty("result").GetString() == "valid";
            byte[] nonce = Field(test, "iv");
            if (nonce.Length != 12)
            {
                refused++;
                if (isValid)
                {
                    failures.Add($"{id}: a nonce of {nonce.Length} bytes is valid");
                }

                continue;
            }

            valid += isValid ? 1 : 0;
            modified += isValid ? 0 : 1;
            foreach ((string name, XorPath xor, BlocksPath blocks) in Pairs)
            {
                (byte[] ciphertext, byte[] tag) = Seal(
                    xor,
                    blocks,
                    Field(test, "key"),
                    nonce,
                    Field(test, "aad"),
                    Field(test, "message")
                );
                if (!ciphertext.AsSpan().SequenceEqual(Field(test, "ciphertext")))
                {
                    failures.Add($"{id}, {name}: the ciphertext");
                }

                if (tag.AsSpan().SequenceEqual(Field(test, "tag")) != isValid)
                {
                    failures.Add($"{id}, {name}: the tag");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal((256, 60, 9), (valid, modified, refused));

        static byte[] Field(JsonElement test, string name) => Convert.FromHexString(test.GetProperty(name).GetString()!);
    }

    // RFC 8439 section 2.8: the text is encrypted from block 1 on, block 0 makes the one-time key, and the tag covers the
    // associated data and the ciphertext, each filled up to whole blocks, and their two lengths.
    private static (byte[] Ciphertext, byte[] Tag) Seal(
        XorPath xor,
        BlocksPath blocks,
        byte[] key,
        byte[] nonce,
        byte[] associatedData,
        byte[] plaintext
    )
    {
        uint[] state = new uint[ChaCha20.StateWords];
        ChaCha20.SetKey(state, key);
        for (int i = 0; i < 3; i++)
        {
            state[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.AsSpan(4 * i));
        }

        byte[] first = new byte[ChaCha20.BlockSize];
        ChaCha20.Block(state, first);
        state[12] = 1;
        byte[] ciphertext = new byte[plaintext.Length];
        xor(state, plaintext, ciphertext);

        int padded = (associatedData.Length + 15) & ~15;
        byte[] authenticated = new byte[padded + ((ciphertext.Length + 15) & ~15) + 16];
        associatedData.CopyTo(authenticated, 0);
        ciphertext.CopyTo(authenticated, padded);
        BinaryPrimitives.WriteInt64LittleEndian(authenticated.AsSpan(authenticated.Length - 16), associatedData.Length);
        BinaryPrimitives.WriteInt64LittleEndian(authenticated.AsSpan(authenticated.Length - 8), ciphertext.Length);
        return (ciphertext, Tag(blocks, first.AsSpan(0, Poly1305.KeySize), authenticated));
    }

    // The whole blocks through one path, and what is left of the message through Update.
    private static byte[] Tag(BlocksPath blocks, ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        Poly1305 mac = default;
        mac.Init(key);
        int whole = message.Length & ~(Poly1305.BlockSize - 1);
        blocks(ref mac, message[..whole]);
        mac.Update(message[whole..]);
        byte[] tag = new byte[Poly1305.TagSize];
        mac.Finish(tag);
        return tag;
    }

    // RFC 8439 section 2.5 as it is written, in whole numbers.
    private static byte[] Definition(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        BigInteger sum = Accumulate(key, message) + new BigInteger(key[16..], isUnsigned: true);
        byte[] tag = new byte[Poly1305.TagSize];
        (sum % HighBit).TryWriteBytes(tag, out _, isUnsigned: true);
        return tag;
    }

    private static BigInteger Accumulate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        BigInteger r = Multiplier(key);
        BigInteger accumulator = 0;
        while (!message.IsEmpty)
        {
            ReadOnlySpan<byte> block = message[..Math.Min(16, message.Length)];
            BigInteger number = new BigInteger(block, isUnsigned: true) + (BigInteger.One << (8 * block.Length));
            accumulator = (accumulator + number) * r % Modulus;
            message = message[block.Length..];
        }

        return accumulator;
    }

    private static BigInteger Multiplier(ReadOnlySpan<byte> key) => new BigInteger(key[..16], isUnsigned: true) & Clamp;

    private static string Hex(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text));

    private static byte[] Bytes(int seed, int length)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}
