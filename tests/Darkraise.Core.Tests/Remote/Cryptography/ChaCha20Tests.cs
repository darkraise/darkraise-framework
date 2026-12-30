using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class ChaCha20Tests
{
    internal const string Sunscreen =
        "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.";

    internal const string Submission =
        "Any submission to the IETF intended by the Contributor for publication as all or part of an IETF Internet-Draft or "
        + "RFC and any statement made within the context of an IETF activity is considered an \"IETF Contribution\". Such "
        + "statements include oral statements in IETF sessions, as well as written and electronic communications made at any "
        + "time or place, which are addressed to";

    internal const string Jabberwocky =
        "'Twas brillig, and the slithy toves\nDid gyre and gimble in the wabe:\nAll mimsy were the borogoves,\n"
        + "And the mome raths outgrabe.";

    // The most a path takes at once. A shorter text reaches the scalar path alone, so every known answer is also asked for
    // at the head of a whole run.
    private const int LongestRun = 8 * ChaCha20.BlockSize;

    private delegate void XorPath(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination);

    private static readonly (string Name, XorPath Xor)[] Paths =
    [
        ("scalar", ChaCha20.XorScalar),
        ("128-bit", ChaCha20.XorV128),
        ("256-bit", ChaCha20.XorV256),
        ("detected", ChaCha20.Xor),
    ];

    // Section 2.4.2 and appendix A.2 of RFC 8439.
    public static TheoryData<string, uint, string, string, string> Texts =>
        new()
        {
            {
                "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f",
                1,
                "000000000000004a00000000",
                Sunscreen,
                "6e2e359a2568f98041ba0728dd0d6981e97e7aec1d4360c20a27afccfd9fae0bf91b65c5524733ab8f593dabcd62b3571639d624e65152ab8f530c359f0861d807ca0dbf500d6a6156a38e088a22b65e52bc514d16ccf806818ce91ab77937365af90bbf74a35be6b40b8eedf2785e42874d"
            },
            {
                "0000000000000000000000000000000000000000000000000000000000000000",
                0,
                "000000000000000000000000",
                new string('\0', 64),
                "76b8e0ada0f13d90405d6ae55386bd28bdd219b8a08ded1aa836efcc8b770dc7da41597c5157488d7724e03fb8d84a376a43b8f41518a11cc387b669b2ee6586"
            },
            {
                "0000000000000000000000000000000000000000000000000000000000000001",
                1,
                "000000000000000000000002",
                Submission,
                "a3fbf07df3fa2fde4f376ca23e82737041605d9f4f4f57bd8cff2c1d4b7955ec2a97948bd3722915c8f3d337f7d370050e9e96d647b7c39f56e031ca5eb6250d4042e02785ececfa4b4bb5e8ead0440e20b6e8db09d881a7c6132f420e52795042bdfa7773d8a9051447b3291ce1411c680465552aa6c405b7764d5e87bea85ad00f8449ed8f72d0d662ab052691ca66424bc86d2df80ea41f43abf937d3259dc4b2d0dfb48a6c9139ddd7f76966e928e635553ba76c5c879d7b35d49eb2e62b0871cdac638939e25e8a1e0ef9d5280fa8ca328b351c3c765989cbcf3daa8b6ccc3aaf9f3979c92b3720fc88dc95ed84a1be059c6499b9fda236e7e818b04b0bc39c1e876b193bfe5569753f88128cc08aaa9b63d1a16f80ef2554d7189c411f5869ca52c5b83fa36ff216b9c1d30062bebcfd2dc5bce0911934fda79a86f6e698ced759c3ff9b6477338f3da4f9cd8514ea9982ccafb341b2384dd902f3d1ab7ac61dd29c6f21ba5b862f3730e37cfdc4fd806c22f221"
            },
            {
                "1c9240a5eb55d38af333888604f6b5f0473917c1402b80099dca5cbc207075c0",
                42,
                "000000000000000000000002",
                Jabberwocky,
                "62e6347f95ed87a45ffae7426f27a1df5fb69110044c0d73118effa95b01e5cf166d3df2d721caf9b21e5fb14c616871fd84c54f9d65b283196c7fe4f60553ebf39c6402c42234e32a356b3e764312a61a5532055716ead6962568f87d3f3f7704c6a8d1bcd1bf4d50d6154b6da731b187b58dfd728afa36757a797ac188d1"
            },
        };

    // Section 2.3.2 and appendix A.1 of RFC 8439.
    [Theory]
    [InlineData(
        "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f",
        1u,
        "000000090000004a00000000",
        "10f1e7e4d13b5915500fdd1fa32071c4c7d1f4c733c068030422aa9ac3d46c4ed2826446079faa0914c2d705d98b02a2b5129cd1de164eb9cbd083e8a2503c4e"
    )]
    [InlineData(
        "0000000000000000000000000000000000000000000000000000000000000000",
        0u,
        "000000000000000000000000",
        "76b8e0ada0f13d90405d6ae55386bd28bdd219b8a08ded1aa836efcc8b770dc7da41597c5157488d7724e03fb8d84a376a43b8f41518a11cc387b669b2ee6586"
    )]
    [InlineData(
        "0000000000000000000000000000000000000000000000000000000000000000",
        1u,
        "000000000000000000000000",
        "9f07e7be5551387a98ba977c732d080dcb0f29a048e3656912c6533e32ee7aed29b721769ce64e43d57133b074d839d531ed1f28510afb45ace10a1f4b794d6f"
    )]
    [InlineData(
        "0000000000000000000000000000000000000000000000000000000000000001",
        1u,
        "000000000000000000000000",
        "3aeb5224ecf849929b9d828db1ced4dd832025e8018b8160b82284f3c949aa5a8eca00bbb4a73bdad192b5c42f73f2fd4e273644c8b36125a64addeb006c13a0"
    )]
    [InlineData(
        "00ff000000000000000000000000000000000000000000000000000000000000",
        2u,
        "000000000000000000000000",
        "72d54dfbf12ec44b362692df94137f328fea8da73990265ec1bbbea1ae9af0ca13b25aa26cb4a648cb9b9d1be65b2c0924a66c54d545ec1b7374f4872e99f096"
    )]
    [InlineData(
        "0000000000000000000000000000000000000000000000000000000000000000",
        0u,
        "000000000000000000000002",
        "c2c64d378cd536374ae204b9ef933fcd1a8b2288b3dfa49672ab765b54ee27c78a970e0e955c14f3a88e741b97c286f75f8fc299e8148362fa198a39531bed6d"
    )]
    public void A_block_is_the_one_of_the_rfc(string key, uint counter, string nonce, string keystream)
    {
        byte[] expected = Convert.FromHexString(keystream);
        uint[] state = State(key, counter, nonce);
        byte[] block = new byte[ChaCha20.BlockSize];

        ChaCha20.Block(state, block);

        Assert.Equal(expected, block);
        Assert.Equal(State(key, counter, nonce), state);
        foreach ((string name, XorPath xor) in Paths)
        {
            byte[] stream = new byte[LongestRun];
            xor(state = State(key, counter, nonce), stream, stream);
            Assert.True(stream.AsSpan(0, expected.Length).SequenceEqual(expected), name);
            Assert.True(state[12] == counter + 8, name);
        }
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void A_text_encrypts_as_in_the_rfc_on_every_path(
        string key,
        uint counter,
        string nonce,
        string text,
        string ciphertext
    )
    {
        byte[] plaintext = Encoding.ASCII.GetBytes(text);
        byte[] expected = Convert.FromHexString(ciphertext);
        byte[] padded = new byte[LongestRun];
        plaintext.CopyTo(padded, 0);

        foreach ((string name, XorPath xor) in Paths)
        {
            uint[] state = State(key, counter, nonce);
            byte[] actual = new byte[plaintext.Length];
            xor(state, plaintext, actual);
            Assert.True(actual.AsSpan().SequenceEqual(expected), name);
            Assert.True(state[12] == counter + (uint)((plaintext.Length + 63) / 64), name);

            byte[] run = new byte[LongestRun];
            xor(State(key, counter, nonce), padded, run);
            Assert.True(run.AsSpan(0, expected.Length).SequenceEqual(expected), $"{name}, at the head of a run");
        }
    }

    // The three counters carry from the low word into the high one inside a run, wrap as a whole inside a run, and do
    // neither. The bytes behind each destination prove that no path writes past the source's length.
    [Fact]
    public void Every_path_agrees_on_every_length()
    {
        const int Longest = 1100;
        const byte Untouched = 0xa5;
        byte[] source = Bytes(8439, Longest);
        byte[] actual = new byte[Longest + 64];
        foreach ((uint low, uint high) in new[] { (7u, 0u), (uint.MaxValue - 1, 41u), (uint.MaxValue - 2, uint.MaxValue) })
        {
            for (int length = 0; length <= Longest; length++)
            {
                uint[] expectedState = Numbered(low, high);
                byte[] expected = new byte[length];
                ChaCha20.XorScalar(expectedState, source.AsSpan(0, length), expected);
                foreach ((string name, XorPath xor) in Paths.AsSpan(1))
                {
                    uint[] state = Numbered(low, high);
                    actual.AsSpan().Fill(Untouched);
                    xor(state, source.AsSpan(0, length), actual);
                    Assert.True(actual.AsSpan(0, length).SequenceEqual(expected), $"{name}, {length} bytes from {low}");
                    Assert.False(actual.AsSpan(length).ContainsAnyExcept(Untouched), $"{name} wrote past {length} bytes");
                    Assert.True(state.AsSpan().SequenceEqual(expectedState), $"{name}, the state after {length} bytes");
                }
            }
        }
    }

    // Two of the longest runs, with the low word's wrap in front of each lane of the first in turn.
    [Fact]
    public void The_counter_is_64_bits_wide()
    {
        byte[] expected = new byte[2 * LongestRun];
        for (uint before = 1; before <= LongestRun / ChaCha20.BlockSize; before++)
        {
            ulong first = (1UL << 32) - before;
            for (int at = 0; at < expected.Length; at += ChaCha20.BlockSize)
            {
                ulong counter = first + (uint)(at / ChaCha20.BlockSize);
                ChaCha20.Block(Numbered((uint)counter, (uint)(counter >> 32)), expected.AsSpan(at, ChaCha20.BlockSize));
            }

            foreach ((string name, XorPath xor) in Paths)
            {
                byte[] stream = new byte[expected.Length];
                uint[] state = Numbered((uint)first, 0);
                xor(state, stream, stream);
                Assert.True(stream.AsSpan().SequenceEqual(expected), $"{name}, {before} blocks before the wrap");
                Assert.True(state[12] == 16 - before && state[13] == 1, $"{name}, the state, {before} blocks before the wrap");
            }
        }
    }

    [Fact]
    public void A_text_encrypts_in_place_and_in_parts_that_end_with_a_block()
    {
        byte[] source = Bytes(1, 1100);
        byte[] whole = new byte[source.Length];
        ChaCha20.XorScalar(Numbered(3, 0), source, whole);
        foreach ((string name, XorPath xor) in Paths)
        {
            for (int first = 0; first <= source.Length; first += ChaCha20.BlockSize)
            {
                byte[] data = [.. source];
                uint[] state = Numbered(3, 0);
                xor(state, data.AsSpan(0, first), data.AsSpan(0, first));
                xor(state, data.AsSpan(first), data.AsSpan(first));
                Assert.True(data.AsSpan().SequenceEqual(whole), $"{name}, {first} bytes first");
            }
        }
    }

    [Fact]
    public void A_span_of_a_wrong_length_is_refused()
    {
        uint[] state = new uint[ChaCha20.StateWords];
        Assert.Throws<ArgumentException>(() => ChaCha20.SetKey(state, new byte[31]));
        Assert.Throws<ArgumentException>(() => ChaCha20.SetKey(state, new byte[33]));
        Assert.Throws<ArgumentException>(() => ChaCha20.SetKey(new uint[15], new byte[ChaCha20.KeySize]));
        Assert.Throws<ArgumentException>(() => ChaCha20.Block(state, new byte[63]));
        Assert.Throws<ArgumentException>(() => ChaCha20.Block(new uint[17], new byte[ChaCha20.BlockSize]));
        foreach ((_, XorPath xor) in Paths)
        {
            Assert.Throws<ArgumentException>(() => xor(state, new byte[2 * LongestRun], new byte[(2 * LongestRun) - 1]));
            Assert.Throws<ArgumentException>(() => xor(new uint[15], new byte[LongestRun], new byte[LongestRun]));
        }
    }

    // RFC 8439's layout: a 32-bit counter in word 12 and the nonce in words 13 to 15.
    private static uint[] State(string key, uint counter, string nonce)
    {
        byte[] bytes = Convert.FromHexString(nonce);
        uint[] state = new uint[ChaCha20.StateWords];
        ChaCha20.SetKey(state, Convert.FromHexString(key));
        state[12] = counter;
        for (int i = 0; i < 3; i++)
        {
            state[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4 * i));
        }

        return state;
    }

    // A state in which no two words of the key and the nonce are alike, so that a word in a wrong place shows.
    private static uint[] Numbered(uint low, uint high)
    {
        uint[] state = new uint[ChaCha20.StateWords];
        ChaCha20.SetKey(state, Bytes(20, ChaCha20.KeySize));
        state[12] = low;
        state[13] = high;
        state[14] = 0x9e3779b9;
        state[15] = 0x7f4a7c15;
        return state;
    }

    private static byte[] Bytes(int seed, int length)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}
