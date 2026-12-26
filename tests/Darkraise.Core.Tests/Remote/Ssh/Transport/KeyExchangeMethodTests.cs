using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// The other side of each exchange is made here from the protocol's text, over the platform's ECDH and the module's kernels, and
// shares nothing with the methods but those. The methods in a finite field have tests of their own.
public sealed class KeyExchangeMethodTests
{
    private const byte KexReply = 31;

    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    // The sizes of Q_C and Q_S: draft-ietf-sshm-mlkem-hybrid-kex section 2.1, RFC 8731 section 3 and RFC 5656 section 4, whose
    // points are 04, x and y.
    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.MLKem768X25519Sha256, 1184 + 32, 1088 + 32, "SHA256")]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256, 32, 32, "SHA256")]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh, 32, 32, "SHA256")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP256, 65, 65, "SHA256")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP384, 97, 97, "SHA384")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP521, 133, 133, "SHA512")]
    public void Both_sides_reach_one_secret(SshKeyExchangeAlgorithm algorithm, int clientLength, int serverLength, string hash)
    {
        using KeyExchangeMethod method = KeyExchangeMethod.Create(algorithm);
        byte[] clientValue = Start(method);
        (byte[] serverValue, byte[] secret) = Answer(algorithm, clientValue);
        using var output = new WireBuffer();

        bool isDone = method.Receive(Reply(serverValue), output, Endpoint);

        Assert.True(isDone);
        Assert.Equal(0, output.Length);
        Assert.Equal(clientLength, clientValue.Length);
        Assert.Equal(serverLength, serverValue.Length);
        Assert.Equal("the host key"u8, method.HostKey.ToArray());
        Assert.Equal("the signature"u8, method.Signature.ToArray());
        Assert.Equal(new HashAlgorithmName(hash), method.Hash);
        byte[] hashFields = [.. Prefixed(clientValue), .. Prefixed(serverValue)];
        Assert.Equal(hashFields, method.HashFields.ToArray());
        Assert.Equal(secret, method.Secret.ToArray());
    }

    // K is an mpint: a zero byte in front is dropped, and a top bit that is set gets one before it. A secret that starts with a
    // zero byte therefore loses it only where the top bit of the next one is clear. One secret in 512 is of each of these kinds.
    [Fact]
    public void A_secret_is_an_mpint_whatever_it_starts_with()
    {
        Predicate<byte[]>[] kinds =
        [
            secret => secret[0] == 0 && secret[1] < 0x80,
            secret => secret[0] == 0 && secret[1] >= 0x80,
            secret => secret[0] >= 0x80,
            secret => secret[0] is > 0 and < 0x80,
        ];
        foreach (Predicate<byte[]> isWanted in kinds)
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.Curve25519Sha256);
            byte[] clientValue = Start(method);
            byte[] privateKey = new byte[32];
            byte[] shared = new byte[32];
            do
            {
                X25519.GeneratePrivateKey(privateKey);
                Assert.True(X25519.TryAgree(privateKey, clientValue, shared));
            } while (!isWanted(shared));

            byte[] serverValue = new byte[32];
            X25519.PublicKey(privateKey, serverValue);
            using var output = new WireBuffer();
            Assert.True(method.Receive(Reply(serverValue), output, Endpoint));

            Assert.Equal(Mpint(shared), method.Secret.ToArray());
        }
    }

    // The platform gives the secret of P-521 in 66 bytes, which have seven bits to spare. So one in four starts with a zero byte
    // that its mpint does not have.
    [Fact]
    public void A_secret_of_an_ECDH_method_is_an_mpint_too()
    {
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.EcdhNistP521);
        byte[] clientValue = Start(method);
        byte[] serverValue;
        byte[] secret;
        do
        {
            (serverValue, secret) = Answer(SshKeyExchangeAlgorithm.EcdhNistP521, clientValue);
        } while (secret.Length >= 4 + 66);

        using var output = new WireBuffer();
        Assert.True(method.Receive(Reply(serverValue), output, Endpoint));

        Assert.Equal(secret, method.Secret.ToArray());
    }

    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.MLKem768X25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP256)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP384)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP521)]
    public void A_value_no_honest_server_sends_ends_the_exchange(SshKeyExchangeAlgorithm algorithm)
    {
        List<string> failing = [];
        foreach ((string name, Func<byte[], byte[]> spoil) in Faults(algorithm))
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(algorithm);
            (byte[] serverValue, _) = Answer(algorithm, Start(method));
            using var output = new WireBuffer();

            Exception? error = Record.Exception(() => method.Receive(Reply(spoil(serverValue)), output, Endpoint));

            // 3 is SSH_DISCONNECT_KEY_EXCHANGE_FAILED (RFC 4253 section 11.1), which RFC 8731 and the draft ask for here.
            if (error is not RemoteProtocolException { CodeToSend: 3 } refused || refused.Endpoint != Endpoint)
            {
                failing.Add($"{name}: {error?.GetType().Name ?? "taken"}");
            }

            Assert.Throws<InvalidOperationException>(() => method.Secret.Length);
        }

        Assert.True(failing.Count == 0, string.Join(", ", failing));
    }

    // FIPS 203 section 6.3: an altered ciphertext gives a secret that nobody else has. The exchange goes on and fails at the
    // server's signature; a refusal here would tell the peer something about the key.
    [Fact]
    public void An_altered_ciphertext_gives_another_secret_and_no_error()
    {
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.MLKem768X25519Sha256);
        (byte[] serverValue, byte[] secret) = Answer(SshKeyExchangeAlgorithm.MLKem768X25519Sha256, Start(method));
        serverValue[5] ^= 1;
        using var output = new WireBuffer();

        Assert.True(method.Receive(Reply(serverValue), output, Endpoint));

        Assert.Equal(secret.Length, method.Secret.Length);
        Assert.NotEqual(secret, method.Secret.ToArray());
    }

    // 30 to 49 are the method's numbers, and these methods take 31 alone, once and after their own message.
    [Fact]
    public void A_message_out_of_its_order_or_a_second_time_ends_the_exchange()
    {
        using var output = new WireBuffer();
        for (byte number = 30; number <= 49; number++)
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.Curve25519Sha256);
            (byte[] serverValue, _) = Answer(SshKeyExchangeAlgorithm.Curve25519Sha256, Start(method));
            byte[] message = Reply(serverValue);
            message[0] = number;
            if (number == KexReply)
            {
                Assert.True(method.Receive(message, output, Endpoint));
            }

            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
                method.Receive(message, output, Endpoint)
            );
            Assert.Equal(3, refused.CodeToSend);
        }

        using KeyExchangeMethod notStarted = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.Curve25519Sha256);
        Assert.Throws<RemoteProtocolException>(() => notStarted.Receive(Reply(new byte[32]), output, Endpoint));
    }

    [Fact]
    public void A_reply_that_was_refused_cannot_be_sent_again()
    {
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.EcdhNistP256);
        (byte[] serverValue, _) = Answer(SshKeyExchangeAlgorithm.EcdhNistP256, Start(method));
        using var output = new WireBuffer();

        Assert.Throws<RemoteProtocolException>(() => method.Receive(Reply(serverValue[..^1]), output, Endpoint));

        Assert.Throws<RemoteProtocolException>(() => method.Receive(Reply(serverValue), output, Endpoint));
    }

    [Fact]
    public void A_reply_that_ends_early_or_goes_on_is_refused()
    {
        using var output = new WireBuffer();
        int length = Reply(new byte[32]).Length;
        for (int cut = 0; cut <= length; cut++)
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.Curve25519Sha256);
            (byte[] serverValue, _) = Answer(SshKeyExchangeAlgorithm.Curve25519Sha256, Start(method));
            byte[] reply = Reply(serverValue);
            byte[] received = cut < length ? reply[..cut] : [.. reply, 0];

            Assert.Throws<RemoteProtocolException>(() => method.Receive(received, output, Endpoint));
        }
    }

    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.MLKem768X25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP256)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP384)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP521)]
    public void Every_exchange_has_keys_of_its_own(SshKeyExchangeAlgorithm algorithm)
    {
        using KeyExchangeMethod first = KeyExchangeMethod.Create(algorithm);
        using KeyExchangeMethod second = KeyExchangeMethod.Create(algorithm);
        byte[] firstValue = Start(first);
        byte[] secondValue = Start(second);

        // Both halves of the hybrid are new: the key of ML-KEM in front and that of X25519 at the end.
        Assert.NotEqual(firstValue[..32], secondValue[..32]);
        Assert.NotEqual(firstValue[^32..], secondValue[^32..]);
    }

    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.MLKem768X25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256)]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP256)]
    public void Dispose_clears_the_secret_and_ends_the_use(SshKeyExchangeAlgorithm algorithm)
    {
        using var output = new WireBuffer();
        KeyExchangeMethod done = KeyExchangeMethod.Create(algorithm);
        Assert.True(done.Receive(Reply(Answer(algorithm, Start(done)).Value), output, Endpoint));
        byte[] secret = SecretOf(done)!;
        Assert.True(secret.AsSpan().ContainsAnyExcept((byte)0));

        // A pinned array, of which no collection makes a copy, counts as the oldest generation from the start.
        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(secret));

        done.Dispose();
        done.Dispose();

        Assert.False(secret.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Throws<InvalidOperationException>(() => done.Secret.Length);
        Assert.True(done.HashFields.IsEmpty);

        // The private key is gone with it: a reply must not be answered with a key of zeros.
        KeyExchangeMethod waiting = KeyExchangeMethod.Create(algorithm);
        byte[] reply = Reply(Answer(algorithm, Start(waiting)).Value);
        waiting.Dispose();
        Assert.Throws<ObjectDisposedException>(() => waiting.Receive(reply, output, Endpoint));
    }

    // The reply above is refused for one key that is gone. Here each one is looked at by itself.
    [Fact]
    public void Dispose_lets_go_of_every_private_key()
    {
        var curve = new CurveKeyExchange();
        var hybrid = new MlKemKeyExchange();
        var ecdh = new EcdhKeyExchange(SshCurve.NistP256);
        KexX25519[] pairs = [KeyOf(curve), CurveKeyOf(hybrid)];
        MlKem768KeyPair kemKey = KemKeyOf(hybrid);
        ECDiffieHellman platformKey = KeyOf(ecdh);
        byte[][] privateKeys = [.. pairs.Select(pair => PrivateKeyOf(pair))];
        foreach (byte[] key in privateKeys)
        {
            Assert.Equal(GC.MaxGeneration, GC.GetGeneration(key));
            Assert.True(key.AsSpan().ContainsAnyExcept((byte)0));
        }

        curve.Dispose();
        hybrid.Dispose();
        ecdh.Dispose();

        Assert.All(privateKeys, key => Assert.Equal(new byte[32], key));
        Assert.All(
            pairs,
            pair => Assert.Throws<ObjectDisposedException>(() => pair.Agree(pair.PublicKey, new byte[32], Endpoint))
        );
        Assert.Throws<ObjectDisposedException>(() => kemKey.TryDecapsulate(new byte[1088], new byte[32]));
        Assert.Throws<ObjectDisposedException>(() => platformKey.ExportParameters(includePrivateParameters: false));
    }

    // The hash of each method, and the number of its first message: 30 is `string Q_C` with the curves and ML-KEM and `mpint e`
    // in a finite field (RFC 4253 section 8), and 34 asks for a group (RFC 4419 section 5). A finite field is for old servers
    // alone.
    [Fact]
    public void Every_member_has_its_method()
    {
        Dictionary<SshKeyExchangeAlgorithm, (byte First, string Hash, bool IsFiniteField)> expected = new()
        {
            [SshKeyExchangeAlgorithm.MLKem768X25519Sha256] = (30, "SHA256", false),
            [SshKeyExchangeAlgorithm.Curve25519Sha256] = (30, "SHA256", false),
            [SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh] = (30, "SHA256", false),
            [SshKeyExchangeAlgorithm.EcdhNistP256] = (30, "SHA256", false),
            [SshKeyExchangeAlgorithm.EcdhNistP384] = (30, "SHA384", false),
            [SshKeyExchangeAlgorithm.EcdhNistP521] = (30, "SHA512", false),
            [SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512] = (30, "SHA512", true),
            [SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512] = (30, "SHA512", true),
            [SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256] = (30, "SHA256", true),
            [SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256] = (34, "SHA256", true),
            [SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1] = (30, "SHA1", true),
        };
        List<string> failing = [];
        foreach (SshKeyExchangeAlgorithm algorithm in Enum.GetValues<SshKeyExchangeAlgorithm>())
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(algorithm);
            using var output = new WireBuffer();
            method.Start(output);

            bool isFiniteField = method is DiffieHellmanExchange or GroupExchange;
            if ((output.Span[0], method.Hash.Name, isFiniteField) != expected[algorithm])
            {
                failing.Add($"{algorithm}: {output.Span[0]} {method.Hash.Name} {method.GetType().Name}");
            }

            if (isFiniteField == SshAlgorithms.Modern.KeyExchanges.Contains(algorithm))
            {
                failing.Add($"{algorithm}: under the wrong policy");
            }
        }

        Assert.True(failing.Count == 0, string.Join("\n", failing));
    }

    [Fact]
    public void A_method_that_is_not_defined_is_the_callers_fault()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyExchangeMethod.Create((SshKeyExchangeAlgorithm)99));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_secret")]
    private static extern ref byte[]? SecretOf(KeyExchangeMethod method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_key")]
    private static extern ref KexX25519 KeyOf(CurveKeyExchange method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_curveKey")]
    private static extern ref KexX25519 CurveKeyOf(MlKemKeyExchange method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_kemKey")]
    private static extern ref MlKem768KeyPair KemKeyOf(MlKemKeyExchange method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_key")]
    private static extern ref ECDiffieHellman KeyOf(EcdhKeyExchange method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_privateKey")]
    private static extern ref byte[] PrivateKeyOf(KexX25519 pair);

    // What a hostile server can put in the place of a good Q_S.
    private static IEnumerable<(string Name, Func<byte[], byte[]> Spoil)> Faults(SshKeyExchangeAlgorithm algorithm)
    {
        yield return ("nothing", _ => []);
        yield return ("a byte too few", value => value[..^1]);
        yield return ("a byte too many", value => [.. value, 0]);
        if (algorithm is SshKeyExchangeAlgorithm.Curve25519Sha256 or SshKeyExchangeAlgorithm.MLKem768X25519Sha256)
        {
            // Points of small order (RFC 7748 section 6.1): every private key makes zero of them.
            yield return ("the X25519 key 0", value => [.. value[..^32], .. new byte[32]]);
            yield return ("the X25519 key 1", value => [.. value[..^32], 1, .. new byte[31]]);
            yield break;
        }

        yield return ("a point off the curve", value => [.. value[..^1], (byte)(value[^1] ^ 1)]);
        yield return ("the coordinates 0", value => [4, .. new byte[value.Length - 1]]);
        yield return ("coordinates beyond the field", value => [4, .. Enumerable.Repeat((byte)0xFF, value.Length - 1)]);
        yield return ("the mark of a compressed point", value => [2, .. value[1..]]);
        yield return ("the mark of a hybrid point", value => [6, .. value[1..]]);
        yield return ("the mark of the point at infinity", value => [0, .. value[1..]]);
    }

    // The server's half: Q_S, and K as the exchange hash takes it.
    private static (byte[] Value, byte[] Secret) Answer(SshKeyExchangeAlgorithm algorithm, byte[] clientValue)
    {
        switch (algorithm)
        {
            case SshKeyExchangeAlgorithm.MLKem768X25519Sha256:
                byte[] ciphertext = new byte[1088];
                byte[] kemSecret = new byte[32];
                Assert.True(MlKem768KeyPair.TryEncapsulate(clientValue.AsSpan(0, 1184), ciphertext, kemSecret));
                (byte[] curveKey, byte[] curveSecret) = AnswerX25519(clientValue[1184..]);
                return ([.. ciphertext, .. curveKey], Prefixed(SHA256.HashData([.. kemSecret, .. curveSecret])));

            case SshKeyExchangeAlgorithm.Curve25519Sha256
            or SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh:
                (byte[] key, byte[] shared) = AnswerX25519(clientValue);
                return (key, Mpint(shared));

            default:
                ECCurve curve = algorithm switch
                {
                    SshKeyExchangeAlgorithm.EcdhNistP256 => ECCurve.NamedCurves.nistP256,
                    SshKeyExchangeAlgorithm.EcdhNistP384 => ECCurve.NamedCurves.nistP384,
                    _ => ECCurve.NamedCurves.nistP521,
                };
                int size = clientValue.Length / 2;
                Assert.Equal(4, clientValue[0]);
                var point = new ECPoint { X = clientValue[1..(1 + size)], Y = clientValue[(1 + size)..] };
                using (ECDiffieHellman client = ECDiffieHellman.Create(new ECParameters { Curve = curve, Q = point }))
                using (ECDiffieHellman server = ECDiffieHellman.Create(curve))
                {
                    ECPoint q = server.ExportParameters(includePrivateParameters: false).Q;
                    return ([4, .. q.X!, .. q.Y!], Mpint(server.DeriveRawSecretAgreement(client.PublicKey)));
                }
        }
    }

    private static (byte[] Key, byte[] Secret) AnswerX25519(byte[] clientKey)
    {
        byte[] privateKey = new byte[32];
        byte[] publicKey = new byte[32];
        byte[] secret = new byte[32];
        X25519.GeneratePrivateKey(privateKey);
        X25519.PublicKey(privateKey, publicKey);
        Assert.True(X25519.TryAgree(privateKey, clientKey, secret));
        return (publicKey, secret);
    }

    // Starts the exchange and returns Q_C out of its first message, `byte 30, string Q_C`.
    private static byte[] Start(KeyExchangeMethod method)
    {
        using var output = new WireBuffer();
        method.Start(output);
        byte[] message = output.Span.ToArray();
        byte[] value = message[5..];
        byte[] expected = [30, .. Prefixed(value)];
        Assert.Equal(expected, message);
        return value;
    }

    private static byte[] Reply(byte[] serverValue) =>
        [KexReply, .. Prefixed("the host key"u8), .. Prefixed(serverValue), .. Prefixed("the signature"u8)];

    private static byte[] Prefixed(ReadOnlySpan<byte> value)
    {
        byte[] bytes = new byte[4 + value.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value.Length);
        value.CopyTo(bytes.AsSpan(4));
        return bytes;
    }

    // RFC 4251 section 5: two's complement with the most significant byte first, in as few bytes as it takes.
    private static byte[] Mpint(byte[] bigEndian) =>
        Prefixed(new BigInteger(bigEndian, isUnsigned: true, isBigEndian: true).ToByteArray(isBigEndian: true));
}
