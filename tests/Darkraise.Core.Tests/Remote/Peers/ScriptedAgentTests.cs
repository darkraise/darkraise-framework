using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Peers;

// The scripted agent as a client sees it, message by message (RFC 9987).
public sealed class ScriptedAgentTests
{
    private const string Comment = "the scripted agent's key";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task It_lists_its_certificates_and_then_its_keys()
    {
        SshCertificate certificate = CertificateOver(PeerKeys.RsaUser);
        var agent = new ScriptedAgent(PeerKeys.Ed25519User) { OtherKeys = [PeerKeys.RsaUser], Certificates = [certificate] };
        await using Stream stream = await agent.ConnectAsync(Token);

        byte[] answer = await AskAsync(stream, [11]);

        Assert.Equal(
            Message(
                12,
                w =>
                {
                    w.WriteUInt32(3);
                    w.WriteString(certificate.Blob.Span);
                    w.WriteText(Comment);
                    w.WriteString(PeerKeys.Ed25519User.PublicKey.Blob.Span);
                    w.WriteText(Comment);
                    w.WriteString(PeerKeys.RsaUser.PublicKey.Blob.Span);
                    w.WriteText(Comment);
                }
            ),
            answer
        );
    }

    // For a certificate it signs with the key that the certificate is over. The flags choose the hash of an RSA key, and mean
    // nothing to any other.
    [Fact(Timeout = 30_000)]
    public async Task It_signs_for_every_identity_that_it_holds_the_key_of()
    {
        SshPrivateKey device = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
        SshCertificate certificate = CertificateOver(PeerKeys.RsaUser);
        SshCertificate ofDevice = CertificateOver(device);
        var agent = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            OtherKeys = [PeerKeys.RsaUser, device],
            Certificates = [certificate, ofDevice],
        };
        (ReadOnlyMemory<byte> Identity, uint Flags, SshPublicKey Key, SshSignatureAlgorithm Algorithm)[] rows =
        [
            (PeerKeys.Ed25519User.PublicKey.Blob, 0, PeerKeys.Ed25519User.PublicKey, SshSignatureAlgorithm.Ed25519),
            (PeerKeys.Ed25519User.PublicKey.Blob, 4, PeerKeys.Ed25519User.PublicKey, SshSignatureAlgorithm.Ed25519),
            (PeerKeys.RsaUser.PublicKey.Blob, 2, PeerKeys.RsaUser.PublicKey, SshSignatureAlgorithm.RsaSha256),
            (PeerKeys.RsaUser.PublicKey.Blob, 4, PeerKeys.RsaUser.PublicKey, SshSignatureAlgorithm.RsaSha512),
            (certificate.Blob, 2, PeerKeys.RsaUser.PublicKey, SshSignatureAlgorithm.RsaSha256),
            (device.PublicKey.Blob, 0, device.PublicKey, SshSignatureAlgorithm.SecurityKeyEd25519),
            (ofDevice.Blob, 0, device.PublicKey, SshSignatureAlgorithm.SecurityKeyEd25519),
        ];
        await using Stream stream = await agent.ConnectAsync(Token);
        foreach ((ReadOnlyMemory<byte> identity, uint flags, SshPublicKey key, SshSignatureAlgorithm algorithm) in rows)
        {
            byte[] signature = SignatureOf(await AskAsync(stream, Sign(identity, flags)));

            Assert.True(key.Verify(algorithm, "data"u8, signature));
        }
    }

    // An RSA key without a flag would sign with SHA-1. Message 17 adds a key.
    [Fact(Timeout = 30_000)]
    public async Task It_refuses_what_it_cannot_do_and_takes_every_extension()
    {
        SshCertificate certificate = CertificateOver(PeerKeys.EcdsaP256Host);
        var agent = new ScriptedAgent(PeerKeys.RsaUser) { Certificates = [certificate] };
        (byte[] Request, byte Answer)[] rows =
        [
            (Sign(PeerKeys.RsaUser.PublicKey.Blob, 0), 5),
            (Sign(PeerKeys.Ed25519User.PublicKey.Blob, 0), 5),
            (Sign(certificate.Blob, 0), 5),
            (Sign(CertificateOver(PeerKeys.RsaUser).Blob, 4), 5),
            ([17], 5),
            (Message(27, static w => w.WriteText("session-bind@openssh.com")), 6),
        ];
        await using Stream stream = await agent.ConnectAsync(Token);
        foreach ((byte[] request, byte answer) in rows)
        {
            Assert.Equal(new byte[] { answer }, await AskAsync(stream, request));
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_test_answers_in_its_place()
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            Answers = static request =>
                request.Span[0] switch
                {
                    27 => [28],
                    13 => [0, 0, 0, 1, 6],
                    _ => null,
                },
        };
        await using Stream stream = await agent.ConnectAsync(Token);

        Assert.Equal(new byte[] { 28 }, await AskAsync(stream, [27]));
        Assert.Equal(new byte[] { 0, 0, 0, 1, 6 }, await AskAsync(stream, Sign(PeerKeys.Ed25519User.PublicKey.Blob, 0)));
        Assert.Equal((byte)12, (await AskAsync(stream, [11]))[0]);
    }

    // By an empty answer, and by the test's own error.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_hangs_up_when_a_test_wants_it(bool throws)
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            Answers = _ => throws ? throw new FormatException("a mistake in the test") : Array.Empty<byte>(),
        };
        await using Stream stream = await agent.ConnectAsync(Token);

        await Assert.ThrowsAsync<EndOfStreamException>(() => AskAsync(stream, [11]));
        Assert.Equal(new byte[] { 11 }, Assert.Single(agent.Requests));
    }

    // As long as the user has not touched the device, and only those who want a signature wait.
    [Fact(Timeout = 30_000)]
    public async Task A_signature_waits_for_what_the_test_awaits()
    {
        var touch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new ScriptedAgent(PeerKeys.Ed25519User) { SignsAfter = touch.Task };
        await using Stream stream = await agent.ConnectAsync(Token);
        await using Stream other = await agent.ConnectAsync(Token);
        Task<byte[]> signing = AskAsync(stream, Sign(PeerKeys.Ed25519User.PublicKey.Blob, 0));

        await TransportRun.UntilAsync(() => agent.Requests.Count > 0);
        Assert.Equal((byte)12, (await AskAsync(other, [11]))[0]);
        Assert.False(signing.IsCompleted);
        touch.SetResult();
        byte[] signature = SignatureOf(await signing);
        Assert.True(PeerKeys.Ed25519User.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, "data"u8, signature));
    }

    [Fact(Timeout = 30_000)]
    public async Task It_keeps_what_it_was_asked()
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        Assert.Equal(0, agent.Connections);
        await using Stream first = await agent.ConnectAsync(Token);
        await using Stream second = await agent.ConnectAsync(Token);

        _ = await AskAsync(second, [11]);
        _ = await AskAsync(first, [27, 1]);
        _ = await AskAsync(second, [17, 2, 3]);

        byte[][] asked =
        [
            [11],
            [27, 1],
            [17, 2, 3],
        ];
        Assert.Equal(asked, agent.Requests);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.ConnectAsync(new CancellationToken(canceled: true)));
        Assert.Equal(2, agent.Connections);
    }

    private static SshCertificate CertificateOver(SshPrivateKey key) =>
        new CertificateBuilder(key.PublicKey, PeerKeys.OtherEd25519Host).Certificate();

    // A request to sign the four letters "data".
    private static byte[] Sign(ReadOnlyMemory<byte> identity, uint flags) =>
        Message(
            13,
            w =>
            {
                w.WriteString(identity.Span);
                w.WriteString("data"u8);
                w.WriteUInt32(flags);
            }
        );

    private static byte[] SignatureOf(byte[] answer)
    {
        var reader = new WireReader(answer, "The agent's answer");
        Assert.Equal((byte)14, reader.ReadByte());
        byte[] signature = reader.ReadString().ToArray();
        reader.ExpectEnd();
        return signature;
    }

    // A message of either side: a number and its fields.
    private static byte[] Message(byte number, Action<WireBuffer> fields)
    {
        using var message = new WireBuffer();
        message.WriteByte(number);
        fields(message);
        return message.Span.ToArray();
    }

    // Its length goes in front of every message.
    private static async Task<byte[]> AskAsync(Stream stream, byte[] request)
    {
        byte[] length = new byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(length, request.Length);
        await stream.WriteAsync((byte[])[.. length, .. request], Token);
        await stream.ReadExactlyAsync(length, Token);
        byte[] answer = new byte[BinaryPrimitives.ReadInt32BigEndian(length)];
        await stream.ReadExactlyAsync(answer, Token);
        return answer;
    }
}
