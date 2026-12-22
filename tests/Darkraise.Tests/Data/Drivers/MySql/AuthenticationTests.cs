using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Authentication;
using Darkraise.Data.Drivers.MySql.Protocol;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class AuthenticationTests
{
    private const string Secret = "secret";
    private static readonly byte[] Nonce = [.. Enumerable.Range(1, 20).Select(i => (byte)(i * 11))];

    [Fact]
    public void Scrambles_match_their_definitions()
    {
        byte[] password = Encoding.UTF8.GetBytes(Secret);
        byte[] sha256 = SHA256.HashData(password);
        byte[] sha256Mix = SHA256.HashData([.. SHA256.HashData(sha256), .. Nonce]);
#pragma warning disable CA5350 // mysql_native_password is defined with SHA-1
        byte[] sha1 = SHA1.HashData(password);
        byte[] sha1Mix = SHA1.HashData([.. Nonce, .. SHA1.HashData(sha1)]);
#pragma warning restore CA5350

        Assert.Equal(Xor(sha256, sha256Mix), CachingSha2.Scramble(Secret, Nonce));
        Assert.Equal(Xor(sha1, sha1Mix), NativePassword.Scramble(Secret, Nonce));
        Assert.Empty(CachingSha2.Scramble("", Nonce));
        Assert.Empty(NativePassword.Scramble(null, Nonce));
        Assert.Throws<DatabaseProtocolException>(() => CachingSha2.Scramble(Secret, Nonce.AsSpan(0, 19)));
        Assert.Throws<DatabaseProtocolException>(() => NativePassword.Scramble(Secret, Nonce.AsSpan(0, 19)));
    }

    [Fact]
    public void Rsa_block_is_oaep_of_password_xor_nonce()
    {
        using RSA key = RSA.Create(2048);
        byte[] pem = Encoding.ASCII.GetBytes(key.ExportSubjectPublicKeyInfoPem());

        byte[] block = RsaPublicKey.EncryptPassword(pem, "pässwort", Nonce);

        byte[] expected = [.. Encoding.UTF8.GetBytes("pässwort"), 0];
        for (int i = 0; i < expected.Length; i++)
        {
            expected[i] ^= Nonce[i % Nonce.Length];
        }

        Assert.Equal(256, block.Length);
        Assert.Equal(expected, key.Decrypt(block, RSAEncryptionPadding.OaepSHA1));
    }

    public static TheoryData<string, string> Refusals =>
        new()
        {
            { "key", "malformed" },
            { "key", "16385 bits" },
            { "key", "RSA PUBLIC KEY label" },
            { "plugin", "mysql_clear_password" },
            { "plugin", "sha256_password" },
            { "plugin", "auth_socket" },
            { "plugin", "x" },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Refuses_bad_keys_and_plugins(string what, string value)
    {
        if (what == "key")
        {
            using RSA pkcs1 = RSA.Create(2048);
            byte[] pem = value switch
            {
                "malformed" => Encoding.ASCII.GetBytes(
                    "-----BEGIN PUBLIC KEY-----\nAAAA*not base64*\n-----END PUBLIC KEY-----\n"
                ),
                "16385 bits" => Encoding.ASCII.GetBytes(
                    PemEncoding.Write("PUBLIC KEY", SubjectPublicKeyInfo(modulusBits: 16_385))
                ),
                _ => Encoding.ASCII.GetBytes(pkcs1.ExportRSAPublicKeyPem()),
            };

            DatabaseConnectionException failure = Assert.Throws<DatabaseConnectionException>(() =>
                RsaPublicKey.EncryptPassword(pem, Secret, Nonce)
            );
            Assert.DoesNotContain(Secret, failure.ToString(), StringComparison.Ordinal);
            return;
        }

        var sent = new List<byte[]>();
        AuthenticationFlow handshake = Flow(sent, isSecure: true);
        DatabaseConnectionException atHandshake = Assert.Throws<DatabaseConnectionException>(() => handshake.Begin(value, Nonce));
        Assert.Contains($"'{value}'", atHandshake.Message, StringComparison.Ordinal);

        byte[] switchRequest = Packet(2, [0xFE], Encoding.ASCII.GetBytes(value), [0], Nonce, [0]);
        AuthenticationFlow switched = Flow(sent, isSecure: true);
        byte[] first = switched.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        (PacketReader reader, PacketWriter writer) = Pipes(switchRequest);
        using (reader)
        using (writer)
        {
            DatabaseConnectionException atSwitch = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await switched.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None)
            );
            Assert.Contains($"'{value}'", atSwitch.Message, StringComparison.Ordinal);
        }

        Assert.Equal(32, first.Length);
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Full_auth_without_key_sends_nothing_further()
    {
        var sent = new List<byte[]>();
        AuthenticationFlow flow = Flow(sent, isSecure: false);
        flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        (PacketReader reader, PacketWriter writer) = Pipes(Packet(2, [0x01, 0x04]));
        using (reader)
        using (writer)
        {
            DatabaseConnectionException failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None)
            );

            Assert.Contains("Allow Public Key Retrieval", failure.Message, StringComparison.Ordinal);
            Assert.Contains("Server RSA Public Key File", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, failure.ToString(), StringComparison.Ordinal);
        }

        Assert.Empty(sent);
    }

    [Fact]
    public async Task Fast_authentication_and_an_error_end_the_flow()
    {
        var sent = new List<byte[]>();
        AuthenticationFlow fast = Flow(sent, isSecure: false);
        fast.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        (PacketReader reader, PacketWriter writer) = Pipes(Join(Packet(2, [0x01, 0x03]), Packet(3, Ok)));
        using (reader)
        using (writer)
        {
            Assert.Null(await fast.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None));
        }

        AuthenticationFlow refused = Flow(sent, isSecure: false);
        refused.Begin(AuthenticationFlow.NativePlugin, Nonce);
        (reader, writer) = Pipes(Packet(2, [0xFF], UInt16(1045), Encoding.ASCII.GetBytes("#28000Access denied")));
        using (reader)
        using (writer)
        {
            ErrPacket? error = await refused.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None);
            Assert.Equal(1045, error?.ErrorNumber);
        }

        Assert.Empty(sent);
    }

    [Fact]
    public async Task Full_auth_under_tls_sends_the_password()
    {
        var sent = new List<byte[]>();
        AuthenticationFlow flow = Flow(sent, isSecure: true);
        flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        (PacketReader reader, PacketWriter writer) = Pipes(Join(Packet(2, [0x01, 0x04]), Packet(4, Ok)));
        using (reader)
        using (writer)
        {
            Assert.Null(await flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None));
        }

        Assert.Equal([Packet(3, Encoding.UTF8.GetBytes(Secret), [0])], sent);
    }

    [Fact]
    public async Task Full_auth_in_plaintext_retrieves_the_key_when_allowed()
    {
        using RSA key = RSA.Create(2048);
        var sent = new List<byte[]>();
        AuthenticationFlow flow = Flow(sent, isSecure: false, allowRetrieval: true);
        flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        byte[] keyPacket = Packet(4, [0x01], Encoding.ASCII.GetBytes(key.ExportSubjectPublicKeyInfoPem()));
        (PacketReader reader, PacketWriter writer) = Pipes(Join(Packet(2, [0x01, 0x04]), keyPacket, Packet(6, Ok)));
        using (reader)
        using (writer)
        {
            Assert.Null(await flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None));
        }

        Assert.Equal(2, sent.Count);
        Assert.Equal(Packet(3, [0x02]), sent[0]);
        Assert.Equal(Header(256, 5), sent[1][..4]);
        byte[] plain = key.Decrypt(sent[1][4..], RSAEncryptionPadding.OaepSHA1);
        Assert.Equal((byte)('s' ^ Nonce[0]), plain[0]);
        Assert.Equal(Nonce[Secret.Length], plain[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Full_auth_in_plaintext_reads_the_key_file(bool byteOrderMark)
    {
        using RSA key = RSA.Create(2048);
        string file = Path.Combine(Path.GetTempPath(), $"darkraise-rsa-{Guid.NewGuid():N}.pem");
        await File.WriteAllTextAsync(file, key.ExportSubjectPublicKeyInfoPem(), new UTF8Encoding(byteOrderMark));
        try
        {
            var sent = new List<byte[]>();
            AuthenticationFlow flow = Flow(sent, isSecure: false, keyFile: file);
            flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
            (PacketReader reader, PacketWriter writer) = Pipes(Join(Packet(2, [0x01, 0x04]), Packet(4, Ok)));
            using (reader)
            using (writer)
            {
                Assert.Null(await flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None));
            }

            Assert.Single(sent);
            Assert.Equal(Header(256, 3), sent[0][..4]);
            Assert.Equal(Secret.Length + 1, key.Decrypt(sent[0][4..], RSAEncryptionPadding.OaepSHA1).Length);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_key_path_the_file_system_refuses_is_a_connection_failure()
    {
        DatabaseConnectionException refused = Assert.Throws<DatabaseConnectionException>(() => RsaPublicKey.ReadFile("a\0b"));
        Assert.IsType<ArgumentException>(refused.InnerException, exactMatch: false);
    }

    [Theory]
    [InlineData("password", false)]
    [InlineData("password", true)]
    [InlineData("scramble", false)]
    [InlineData("scramble", true)]
    [InlineData("block", false)]
    [InlineData("block", true)]
    public async Task A_sent_credential_is_erased(string credential, bool sendFails)
    {
        using RSA key = RSA.Create(2048);
        byte[] answers = credential switch
        {
            "password" => Join(Packet(2, [0x01, 0x04]), Packet(4, Ok)),
            "scramble" => Join(
                Packet(2, [0xFE], Encoding.ASCII.GetBytes(AuthenticationFlow.NativePlugin), [0], Nonce, [0]),
                Packet(4, Ok)
            ),
            _ => Join(
                Packet(2, [0x01, 0x04]),
                Packet(4, [0x01], Encoding.ASCII.GetBytes(key.ExportSubjectPublicKeyInfoPem())),
                Packet(6, Ok)
            ),
        };
        ReadOnlyMemory<byte> sent = default;
        var flow = new AuthenticationFlow(
            new MySqlSourceOptions { Password = Secret, AllowPublicKeyRetrieval = true },
            isSecure: credential == "password",
            (bytes, _) =>
            {
                // The request for the server's key carries no credential.
                if (bytes.Length == 5)
                {
                    return ValueTask.CompletedTask;
                }

                sent = bytes;
                return sendFails ? ValueTask.FromException(new IOException("reset")) : ValueTask.CompletedTask;
            }
        );
        flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        (PacketReader reader, PacketWriter writer) = Pipes(answers);
        using (reader)
        using (writer)
        {
            Task<ErrPacket?> complete = flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None).AsTask();
            if (sendFails)
            {
                await Assert.ThrowsAsync<IOException>(() => complete);
            }
            else
            {
                Assert.Null(await complete);
            }

            Assert.NotEqual(0, sent.Length);
            Assert.Equal(new byte[sent.Length], sent.ToArray());
        }
    }

    // The fields behind the scramble outgrow the writer's first buffer: it grows before the scramble is in it.
    [Fact]
    public void A_handshake_response_grows_before_its_scramble()
    {
        byte[] scramble = CachingSha2.Scramble(Secret, Nonce);
        Handshake handshake = Handshake.Parse(
            Join(
                [10],
                "8.4.3\0"u8.ToArray(),
                UInt32(1),
                Nonce[..8],
                [0],
                UInt16(0xFFFF),
                [255],
                UInt16(2),
                UInt16(0xFFFF),
                [21],
                new byte[10],
                Nonce[8..],
                [0],
                Encoding.ASCII.GetBytes(AuthenticationFlow.CachingSha2Plugin),
                [0]
            )
        );
        var options = new MySqlSourceOptions
        {
            UserId = "u",
            Database = new string('d', 5_000),
            ApplicationName = new string('a', 20_000),
        };
        using var writer = new PacketWriter();
        bool moved = false;
        DatabaseBuffers.RequestedForTests = _ => moved |= writer.Written.Span.IndexOf(scramble) >= 0;
        try
        {
            handshake.WriteResponse(writer, options, Handshake.ClientFlags(options), scramble);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.True(writer.Written.Span.IndexOf(scramble) >= 0);
        Assert.False(moved);
    }

    [Fact]
    public async Task An_auth_switch_answers_with_the_new_nonce()
    {
        byte[] newNonce = [.. Nonce.Select(b => (byte)(b ^ 0x5A))];
        var sent = new List<byte[]>();
        AuthenticationFlow flow = Flow(sent, isSecure: false);
        flow.Begin(AuthenticationFlow.CachingSha2Plugin, Nonce);
        byte[] switchRequest = Packet(2, [0xFE], Encoding.ASCII.GetBytes(AuthenticationFlow.NativePlugin), [0], newNonce, [0]);
        byte[] secondSwitch = Packet(4, [0xFE], Encoding.ASCII.GetBytes(AuthenticationFlow.NativePlugin), [0], newNonce, [0]);
        (PacketReader reader, PacketWriter writer) = Pipes(Join(switchRequest, secondSwitch));
        using (reader)
        using (writer)
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                await flow.CompleteAsync(reader, writer, long.MaxValue, CancellationToken.None)
            );
        }

        Assert.Equal([Packet(3, NativePassword.Scramble(Secret, newNonce))], sent);
    }

    private static readonly byte[] Ok = [0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00];

    private static AuthenticationFlow Flow(
        List<byte[]> sent,
        bool isSecure,
        bool allowRetrieval = false,
        string? keyFile = null
    ) =>
        new(
            new MySqlSourceOptions
            {
                Password = Secret,
                AllowPublicKeyRetrieval = allowRetrieval,
                ServerRsaPublicKeyFile = keyFile,
            },
            isSecure,
            (bytes, _) =>
            {
                sent.Add(bytes.ToArray());
                return ValueTask.CompletedTask;
            }
        );

    // The handshake response went out as packet 1, so the server's first answer is packet 2.
    private static (PacketReader Reader, PacketWriter Writer) Pipes(byte[] answers) =>
        (new PacketReader(new MySqlScriptedStream(answers), new DatabaseLimits()) { SequenceId = 2 }, new PacketWriter());

    private static byte[] Xor(byte[] left, byte[] right) => [.. left.Zip(right, (a, b) => (byte)(a ^ b))];

    private static byte[] SubjectPublicKeyInfo(int modulusBits)
    {
        byte[] modulus = new byte[(modulusBits + 7) / 8];
        modulus[0] = (byte)(1 << ((modulusBits - 1) % 8));
        modulus[^1] = 1;
        var rsaKey = new AsnWriter(AsnEncodingRules.DER);
        using (rsaKey.PushSequence())
        {
            rsaKey.WriteIntegerUnsigned(modulus);
            rsaKey.WriteInteger(65537);
        }

        var info = new AsnWriter(AsnEncodingRules.DER);
        using (info.PushSequence())
        {
            using (info.PushSequence())
            {
                info.WriteObjectIdentifier("1.2.840.113549.1.1.1");
                info.WriteNull();
            }

            info.WriteBitString(rsaKey.Encode());
        }

        return info.Encode();
    }
}
