using System.Buffers.Binary;
using System.Security.Cryptography;
using RemoteCryptoSpike.Cipher;

namespace RemoteCryptoSpike.Vectors;

/// <summary>
/// The RFC 8439 vectors of ChaCha20, Poly1305 and their AEAD, the agreement checks between the ChaCha20 paths,
/// between the Poly1305 candidates and with the platform's AEAD, and the round trip of the OpenSSH construction.
/// </summary>
internal static class CipherVectors
{
    private const int PacketPayload = 32768;

    // RFC 8439 sections 2.3.2 and 2.4.2 share the key; 2.4.2 and 2.8.2 share the plaintext.
    private const string ChaChaKey = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
    private const string BlockNonce = "000000090000004a00000000";
    private const string Block =
        "10f1e7e4d13b5915500fdd1fa32071c4c7d1f4c733c068030422aa9ac3d46c4ed2826446079faa0914c2d705d98b02a2b5129cd1de164eb9cbd083e8a2503c4e";
    private const string CipherNonce = "000000000000004a00000000";
    private const string Sunscreen =
        "4c616469657320616e642047656e746c656d656e206f662074686520636c617373206f66202739393a204966204920636f756c64206f6666657220796f75206f6e6c79206f6e652074697020666f7220746865206675747572652c2073756e73637265656e20776f756c642062652069742e";
    private const string SunscreenCiphertext =
        "6e2e359a2568f98041ba0728dd0d6981e97e7aec1d4360c20a27afccfd9fae0bf91b65c5524733ab8f593dabcd62b3571639d624e65152ab8f530c359f0861d807ca0dbf500d6a6156a38e088a22b65e52bc514d16ccf806818ce91ab77937365af90bbf74a35be6b40b8eedf2785e42874d";

    // Section 2.5.2.
    private const string PolyKey = "85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b";
    private const string PolyMessage = "43727970746f6772617068696320466f72756d2052657365617263682047726f7570";
    private const string PolyTag = "a8061dc1305136c6c22b8baf0c0127a9";

    // Section 2.8.2; the nonce is the 32-bit fixed-common part followed by the IV.
    private const string AeadKey = "808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f";
    private const string AeadNonce = "070000004041424344454647";
    private const string AeadData = "50515253c0c1c2c3c4c5c6c7";
    private const string AeadCiphertext =
        "d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d63dbea45e8ca9671282fafb69da92728b1a71de0a9e060b2905d6a5b67ecd3b3692ddbd7f2d778b8c9803aee328091b58fab324e4fad675945585808b4831d7bc3ff4def08e4b7a9de576d26586cec64b6116";
    private const string AeadTag = "1ae10b594f09e26a7e902ecbd0600691";

    private static readonly (ChaChaPath Path, string Name)[] Paths =
    [
        (ChaChaPath.Scalar, "scalar"),
        (ChaChaPath.V128, "v128"),
        (ChaChaPath.V256, "v256"),
    ];

    private static readonly (Poly1305Candidate Poly, string Name)[] Candidates =
    [
        (Poly1305Candidate.L64, "64"),
        (Poly1305Candidate.L26, "26"),
    ];

    public static void Register()
    {
        foreach ((ChaChaPath path, string name) in Paths)
        {
            VectorRunner.Register($"chacha20-{name}", group => RunChaCha(group, path));
        }

        VectorRunner.Register("chacha20-paths", RunPaths);
        VectorRunner.Register("poly1305-64", RunPoly<Poly1305L64>);
        VectorRunner.Register("poly1305-26", RunPoly<Poly1305L26>);
        VectorRunner.Register("poly1305-agree", RunPolyAgree);
        VectorRunner.Register("poly1305-vec", RunPolyVec);
        VectorRunner.Register("aead", RunAead);
        VectorRunner.Register("aead-platform", RunAeadPlatform);
        VectorRunner.Register("openssh-reject", RunOpenSshReject);
    }

    private static void RunChaCha(VectorGroup group, ChaChaPath path)
    {
        if (!ChaCha20.CanRun(path))
        {
            group.Skip("not accelerated");
            return;
        }

        // Each text is also put at the head of 512 bytes, so that a vector path computes it in a whole run of
        // blocks: alone, the RFC's inputs are shorter than one run and would reach only the scalar tail.
        const int Run = 8 * ChaCha20.BlockSize;
        byte[] key = Hex(ChaChaKey);
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];
        byte[] padded = new byte[Run];
        byte[] output = new byte[Run];

        byte[] block = Hex(Block);
        SetIetf(state, key, 1, Hex(BlockNonce));
        ChaCha20.Xor(state, padded, output, path);
        bool held = group.Equal(block, output.AsSpan(0, block.Length)) && state[12] == 9;
        SetIetf(state, key, 1, Hex(BlockNonce));
        ChaCha20.Block(state, output);
        held &= block.AsSpan().SequenceEqual(output.AsSpan(0, block.Length)) && state[12] == 1;
        group.End("rfc8439-2.3.2", held);

        byte[] plaintext = Hex(Sunscreen);
        byte[] ciphertext = Hex(SunscreenCiphertext);
        SetIetf(state, key, 1, Hex(CipherNonce));
        ChaCha20.Xor(state, plaintext, output, path);
        held = group.Equal(ciphertext, output.AsSpan(0, ciphertext.Length)) && state[12] == 3;
        plaintext.CopyTo(padded, 0);
        SetIetf(state, key, 1, Hex(CipherNonce));
        ChaCha20.Xor(state, padded, output, path);
        held &= ciphertext.AsSpan().SequenceEqual(output.AsSpan(0, ciphertext.Length)) && state[12] == 9;
        group.End("rfc8439-2.4.2", held);
    }

    // The bulk loops: every vector path against the scalar one, at lengths around their runs of 256 and 512 bytes.
    private static void RunPaths(VectorGroup group)
    {
        int[] lengths = [0, 1, 63, 64, 65, 255, 256, 257, 511, 512, 513, 1000, 32768];
        var random = new Random(20);
        byte[] key = Bytes(random, ChaCha20.KeySize);
        byte[] nonce = Bytes(random, 12);
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];

        // The expectation is the scalar path's output, so --corrupt alters the first of those that has a byte.
        bool corrupt = group.TakeCorruption();
        foreach (int length in lengths)
        {
            byte[] source = Bytes(random, length);
            byte[] expected = new byte[length];
            byte[] expectedAtCarry = new byte[length];
            byte[] actual = new byte[length];

            SetIetf(state, key, 7, nonce);
            ChaCha20.Xor(state, source, expected, ChaChaPath.Scalar);
            uint counter = state[12];

            // A second start two blocks below 2^32, where the counter carries into its high word inside a run.
            SetIetf(state, key, uint.MaxValue - 1, nonce);
            ChaCha20.Xor(state, source, expectedAtCarry, ChaChaPath.Scalar);
            uint counterAtCarry = state[12];
            uint highAtCarry = state[13];

            if (corrupt && length > 0)
            {
                expected[0] ^= 1;
                corrupt = false;
            }

            foreach ((ChaChaPath path, string name) in Paths)
            {
                if (path == ChaChaPath.Scalar || !ChaCha20.CanRun(path))
                {
                    continue;
                }

                SetIetf(state, key, 7, nonce);
                ChaCha20.Xor(state, source, actual, path);
                bool held = expected.AsSpan().SequenceEqual(actual) && state[12] == counter;

                SetIetf(state, key, uint.MaxValue - 1, nonce);
                ChaCha20.Xor(state, source, actual, path);
                held &= expectedAtCarry.AsSpan().SequenceEqual(actual);
                held &= state[12] == counterAtCarry && state[13] == highAtCarry;
                group.End($"{name}-{length}", held);
            }
        }
    }

    private static void RunPoly<TPoly>(VectorGroup group)
        where TPoly : struct, IPoly1305
    {
        Span<byte> tag = stackalloc byte[OpenSshChaChaPoly.TagSize];
        TPoly mac = default;
        mac.Init(Hex(PolyKey));
        mac.Update(Hex(PolyMessage));
        mac.Finish(tag);
        group.End("rfc8439-2.5.2", group.Equal(Hex(PolyTag), tag));
    }

    private static void RunPolyAgree(VectorGroup group)
    {
        var random = new Random(1305);
        Span<byte> whole = stackalloc byte[OpenSshChaChaPoly.TagSize];
        Span<byte> pieces = stackalloc byte[OpenSshChaChaPoly.TagSize];
        for (int input = 0; input < 1000; input++)
        {
            byte[] key = Bytes(random, 32);
            byte[] message = Bytes(random, random.Next(40001));

            // Every fourth input is all ones under the largest r, which fills the limbs as random bytes rarely do.
            if (input % 4 == 3)
            {
                key.AsSpan(0, 16).Fill(0xff);
                message.AsSpan().Fill(0xff);
            }

            // One candidate takes the input whole and the other in pieces, in turns, so the pieces' joins are
            // checked as well.
            if (input % 2 == 0)
            {
                InPieces<Poly1305L64>(key, message, [message.Length], whole);
                InPieces<Poly1305L26>(key, message, Cuts(random, message.Length), pieces);
            }
            else
            {
                InPieces<Poly1305L26>(key, message, [message.Length], whole);
                InPieces<Poly1305L64>(key, message, Cuts(random, message.Length), pieces);
            }

            group.End($"input-{input}", group.Equal(whole, pieces));
        }
    }

    // The RFC's tag, then the inputs of poly1305-agree: the vector candidate, whole and in pieces, against the
    // 26-bit one.
    private static void RunPolyVec(VectorGroup group)
    {
        RunPoly<Poly1305Vec>(group);

        var random = new Random(1305);
        Span<byte> expected = stackalloc byte[OpenSshChaChaPoly.TagSize];
        Span<byte> whole = stackalloc byte[OpenSshChaChaPoly.TagSize];
        Span<byte> pieces = stackalloc byte[OpenSshChaChaPoly.TagSize];
        for (int input = 0; input < 1000; input++)
        {
            byte[] key = Bytes(random, 32);
            byte[] message = Bytes(random, random.Next(40001));
            if (input % 4 == 3)
            {
                key.AsSpan(0, 16).Fill(0xff);
                message.AsSpan().Fill(0xff);
            }

            InPieces<Poly1305L26>(key, message, [message.Length], expected);
            InPieces<Poly1305Vec>(key, message, [message.Length], whole);
            InPieces<Poly1305Vec>(key, message, Cuts(random, message.Length), pieces);
            group.End($"input-{input}", group.Equal(expected, whole) && expected.SequenceEqual(pieces));
        }
    }

    private static void RunAead(VectorGroup group)
    {
        byte[] plaintext = Hex(Sunscreen);
        byte[] sealedText = new byte[plaintext.Length + OpenSshChaChaPoly.TagSize];
        byte[] expected = Hex(AeadCiphertext + AeadTag);
        foreach ((Poly1305Candidate poly, string name) in Candidates)
        {
            Aead(poly, Hex(AeadKey), Hex(AeadNonce), Hex(AeadData), plaintext, sealedText, ChaChaPath.Scalar);
            group.End($"rfc8439-2.8.2-{name}", group.Equal(expected, sealedText));
        }
    }

    // The scalar path and the 64-bit candidate against the platform; chacha20-paths and poly1305-agree tie the
    // other paths and the other candidate to these two.
    private static void RunAeadPlatform(VectorGroup group)
    {
        if (!ChaCha20Poly1305.IsSupported)
        {
            group.Skip("unsupported");
            return;
        }

        var random = new Random(8439);
        for (int input = 0; input < 1000; input++)
        {
            byte[] key = Bytes(random, ChaCha20.KeySize);
            byte[] nonce = Bytes(random, 12);
            byte[] data = Bytes(random, random.Next(65));
            byte[] plaintext = Bytes(random, random.Next(40001));
            byte[] expected = new byte[plaintext.Length + OpenSshChaChaPoly.TagSize];
            byte[] actual = new byte[expected.Length];

            using (var platform = new ChaCha20Poly1305(key))
            {
                platform.Encrypt(nonce, plaintext, expected.AsSpan(0, plaintext.Length), expected.AsSpan(plaintext.Length), data);
            }

            Aead(Poly1305Candidate.L64, key, nonce, data, plaintext, actual, ChaChaPath.Scalar);
            group.End($"input-{input}", group.Equal(expected, actual));
        }
    }

    private static void RunOpenSshReject(VectorGroup group)
    {
        const uint SequenceNumber = 0x01020304;
        var random = new Random(22);
        byte[] key = Bytes(random, OpenSshChaChaPoly.KeySize);
        byte[] payload = Bytes(random, PacketPayload);
        byte[] packet = new byte[PacketPayload + OpenSshChaChaPoly.Overhead];
        byte[] opened = new byte[PacketPayload];

        foreach ((ChaChaPath path, string pathName) in Paths)
        {
            if (!ChaCha20.CanRun(path))
            {
                continue;
            }

            foreach ((Poly1305Candidate poly, string polyName) in Candidates)
            {
                string combination = $"{pathName}+{polyName}";
                OpenSshChaChaPoly.Seal(key, SequenceNumber, payload, packet, path, poly);
                opened.AsSpan().Clear();
                bool accepted = OpenSshChaChaPoly.Open(key, SequenceNumber, packet, opened, path, poly);
                group.End($"{combination}-open", accepted && payload.AsSpan().SequenceEqual(opened));

                // With --corrupt the first packet stays unaltered, so it is accepted and the group fails.
                if (!group.TakeCorruption())
                {
                    packet[^OpenSshChaChaPoly.TagSize] ^= 1;
                }

                opened.AsSpan().Clear();
                bool rejected = !OpenSshChaChaPoly.Open(key, SequenceNumber, packet, opened, path, poly);
                group.End($"{combination}-tampered", rejected && opened.AsSpan().IndexOfAnyExcept((byte)0) < 0);
            }
        }
    }

    // RFC 8439 section 2.8: the ciphertext, then the tag over the associated data and the ciphertext, each padded
    // to 16 bytes, and their two lengths.
    private static void Aead(
        Poly1305Candidate poly,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> plaintext,
        Span<byte> sealedText,
        ChaChaPath path
    )
    {
        if (poly == Poly1305Candidate.L64)
        {
            Aead<Poly1305L64>(key, nonce, data, plaintext, sealedText, path);
        }
        else
        {
            Aead<Poly1305L26>(key, nonce, data, plaintext, sealedText, path);
        }
    }

    private static void Aead<TPoly>(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> plaintext,
        Span<byte> sealedText,
        ChaChaPath path
    )
        where TPoly : struct, IPoly1305
    {
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];
        Span<byte> block0 = stackalloc byte[ChaCha20.BlockSize];
        SetIetf(state, key, 0, nonce);
        ChaCha20.Block(state, block0);
        state[12] = 1;
        Span<byte> ciphertext = sealedText[..plaintext.Length];
        ChaCha20.Xor(state, plaintext, ciphertext, path);

        Span<byte> padding = stackalloc byte[16];
        padding.Clear();
        Span<byte> lengths = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(lengths, (ulong)data.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(lengths[8..], (ulong)plaintext.Length);

        TPoly mac = default;
        mac.Init(block0[..32]);
        mac.Update(data);
        mac.Update(padding[..(-data.Length & 15)]);
        mac.Update(ciphertext);
        mac.Update(padding[..(-ciphertext.Length & 15)]);
        mac.Update(lengths);
        mac.Finish(sealedText[plaintext.Length..]);
    }

    private static void InPieces<TPoly>(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, int[] pieces, Span<byte> tag)
        where TPoly : struct, IPoly1305
    {
        TPoly mac = default;
        mac.Init(key);
        foreach (int piece in pieces)
        {
            mac.Update(message[..piece]);
            message = message[piece..];
        }

        mac.Finish(tag);
    }

    // Piece lengths of 0 to 69 bytes that add up to the length, so a piece ends inside, at and across 16-byte blocks.
    private static int[] Cuts(Random random, int length)
    {
        var pieces = new List<int>();
        while (length > 0)
        {
            int piece = Math.Min(random.Next(70), length);
            pieces.Add(piece);
            length -= piece;
        }

        return [.. pieces];
    }

    // RFC 8439's state: a 32-bit counter in word 12 and the 96-bit nonce in words 13 to 15.
    private static void SetIetf(Span<uint> state, ReadOnlySpan<byte> key, uint counter, ReadOnlySpan<byte> nonce)
    {
        ChaCha20.SetKey(state, key);
        state[12] = counter;
        state[13] = BinaryPrimitives.ReadUInt32LittleEndian(nonce);
        state[14] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[4..]);
        state[15] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[8..]);
    }

    private static byte[] Bytes(Random random, int length)
    {
        byte[] bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);
}
