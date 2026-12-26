using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method over key files with certificates: the one that ssh-keygen puts beside a file, the one that a PuTTY file
// stores, and those of the method. The file of a security key stands here too, for which the way is an agent.
public sealed class SshAuthenticatorCertificateFileTests : IDisposable
{
    private const int Limit = 60_000;
    private const string Passphrase = OpenSshKeyFileTests.Passphrase;
    private const string Ed25519Certificate = "ssh-ed25519-cert-v01@openssh.com";
    private const string P256Certificate = "ecdsa-sha2-nistp256-cert-v01@openssh.com";

    // An encrypted file that does not show its public half, and the key in it.
    private const string HiddenFile = PemKeyFileTests.P256Sec1Locked;

    private static readonly SshPublicKey HiddenKey = SshPublicKey.Parse(OpenSshKeyFileTests.P256Public);
    private static readonly SshPublicKey FileKey = SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public);
    private static readonly SshPublicKey PuttyKey = SshPublicKey.FromBlob(new PuttyKeyFileTests.Parts().PublicBlob);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-login-");
    private readonly LoginApplication _application = new();

    public void Dispose() => _folder.Delete(recursive: true);

    // The certificate shows in the clear which key it is over, and the file is opened when the server would take it. It is opened
    // once for all that is offered of it: `?` is the server being asked and `!` a signed request.
    [Fact(Timeout = Limit)]
    public async Task The_passphrase_is_asked_for_once_for_the_certificate_and_the_key()
    {
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        Write("id-cert.pub", $"# a comment\r\n\r\n{Line(FileKey, "beside")} user@host\r\n");
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [Files(_application.Passphrase(Passphrase), path)],
            message => message is { Algorithm: Ed25519Certificate, IsFlagged: true } ? Refuse(message) : Take(message)
        );

        Assert.Equal(
            [$"{Ed25519Certificate}?", "passphrase of id 1", $"{Ed25519Certificate}!", "ssh-ed25519?", "ssh-ed25519!"],
            _application.Asked
        );
        Assert.Equal(["file beside Refused", "file  Accepted"], Describe(login.Attempts!));
        Assert.Equal(0, _application.Undisposed);
    }

    // Encrypted files of the older formats do not show which key they hold, and then the certificate does.
    [Fact(Timeout = Limit)]
    public async Task The_key_in_the_certificate_stands_for_that_of_a_file_that_does_not_show_it()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(HiddenKey, "beside"));
        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal([$"{P256Certificate}?", "passphrase of id 1", $"{P256Certificate}!"], _application.Asked);
        Assert.Equal(["file-p256 beside Accepted"], Describe(login.Attempts!));
    }

    // The certificate is left over from an older key, whose public half it shows for a file that shows none. The file is open by
    // the time that comes out, and its key logs in without another question.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_over_an_older_key_does_not_lock_out_the_key_in_the_file()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal(
            [$"{Ed25519Certificate}?", "passphrase of id 1", "ecdsa-sha2-nistp256?", "ecdsa-sha2-nistp256!"],
            _application.Asked
        );
        Assert.Equal(["file stale NotTried", "file-p256  Accepted"], Describe(login.Attempts!));
        Assert.Contains("the certificate beside it", login.Attempts![0].WhyNotTried, StringComparison.Ordinal);
        Assert.Equal(0, _application.Undisposed);
    }

    // The server knows the older key no more, so nobody had to open the file for it. It is opened then, because it may hold a key
    // that the server takes.
    [Fact(Timeout = Limit)]
    public async Task A_file_is_opened_to_see_its_key_when_the_server_refuses_the_older_one()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [Files(_application.Passphrase(Passphrase), path)],
            message => message.Algorithm is Ed25519Certificate or "ssh-ed25519" ? Refuse(message) : Take(message)
        );

        Assert.Equal(
            [$"{Ed25519Certificate}?", "ssh-ed25519?", "passphrase of id 1", "ecdsa-sha2-nistp256?", "ecdsa-sha2-nistp256!"],
            _application.Asked
        );
        Assert.Equal(["file stale Refused", "file  Refused", "file-p256  Accepted"], Describe(login.Attempts!));
        Assert.Equal(0, _application.Undisposed);
    }

    // The policy may keep the older key from the server altogether.
    [Fact(Timeout = Limit)]
    public async Task A_file_is_opened_to_see_its_key_when_the_policy_does_not_allow_the_older_one()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        SshAlgorithms policy = SshAlgorithms.Modern with { UserKeys = [SshSignatureAlgorithm.EcdsaNistP256] };
        await using var login = new ScriptedLogin(policy);

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal(["passphrase of id 1", "ecdsa-sha2-nistp256?", "ecdsa-sha2-nistp256!"], _application.Asked);
        Assert.Equal(["file stale NotTried", "file  NotTried", "file-p256  Accepted"], Describe(login.Attempts!));
    }

    // The server has refused all that there is, and is not asked about any of it again.
    [Fact(Timeout = Limit)]
    public async Task Nothing_more_is_offered_when_the_file_holds_the_key_of_the_certificate()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(HiddenKey, "beside"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Refuse)
        );

        Assert.Equal([$"{P256Certificate}?", "ecdsa-sha2-nistp256?", "passphrase of id 1"], _application.Asked);
        Assert.Equal(["file-p256 beside Refused", "file-p256  Refused"], Describe(error.Attempts));
        Assert.Equal(0, _application.Undisposed);
    }

    // Which key the file holds is not known then, so the attempt names none.
    [Fact(Timeout = Limit)]
    public async Task A_file_that_does_not_open_to_see_its_key_is_an_attempt_without_a_key()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase((string?)null), path)], Refuse)
        );

        Assert.Equal([$"{Ed25519Certificate}?", "ssh-ed25519?", "passphrase of id 1"], _application.Asked);
        Assert.Equal(["file stale Refused", "file  Refused", "  NotTried"], Describe(error.Attempts));
        Assert.Contains(path, error.Attempts[2].WhyNotTried, StringComparison.Ordinal);
    }

    // It did not open when the server wanted a signature, and nobody is asked for the passphrase again to see which key it holds.
    [Fact(Timeout = Limit)]
    public async Task A_file_that_did_not_open_to_sign_is_not_opened_to_see_its_key()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase((string?)null), path)], Take)
        );

        Assert.Equal([$"{Ed25519Certificate}?", "passphrase of id 1"], _application.Asked);
        Assert.Equal(["file stale NotTried"], Describe(error.Attempts));
    }

    // Another key would not help any more, so nobody is asked for a passphrase.
    [Fact(Timeout = Limit)]
    public async Task A_file_is_not_opened_to_see_its_key_when_the_server_takes_no_more_keys()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [Files(_application.Passphrase(Passphrase), path)],
                message =>
                {
                    _ = Refuse(message);
                    return [message.Algorithm == "ssh-ed25519" ? Failure("password") : Failure("publickey", "password")];
                }
            )
        );

        Assert.Equal([$"{Ed25519Certificate}?", "ssh-ed25519?"], _application.Asked);
        Assert.Equal(["file stale Refused", "file  Refused"], Describe(error.Attempts));
    }

    // The server takes keys only behind the password, so the method has a second turn. Which key the file holds is known by then:
    // the older one and its certificate are not offered again, and the file is opened to sign alone.
    [Fact(Timeout = Limit)]
    public async Task The_key_that_was_seen_in_the_file_takes_the_place_of_the_older_one()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(FileKey, "stale"));
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [Files(_application.Passphrase(Passphrase), path), _application.Password("p")],
            BehindThePassword(Take)
        );

        Assert.Equal(
            [
                $"{Ed25519Certificate}?",
                "ssh-ed25519?",
                "passphrase of id 1",
                "ecdsa-sha2-nistp256?",
                "password 1",
                "ecdsa-sha2-nistp256?",
                "passphrase of id 1",
                "ecdsa-sha2-nistp256!",
            ],
            _application.Asked
        );
        Assert.Equal(
            ["file stale Refused", "file  Refused", "file-p256  Refused", "  PartiallyAccepted", "file-p256  Accepted"],
            Describe(login.Attempts!)
        );
        Assert.Equal(0, _application.Undisposed);
    }

    // The certificate was right, which one look has shown for the whole login.
    [Fact(Timeout = Limit)]
    public async Task Nobody_is_asked_for_a_passphrase_twice_to_see_that_the_certificate_was_right()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(HiddenKey, "beside"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [Files(_application.Passphrase(Passphrase), path), _application.Password("p")],
                BehindThePassword(Refuse)
            )
        );

        Assert.Equal(
            [
                $"{P256Certificate}?",
                "ecdsa-sha2-nistp256?",
                "passphrase of id 1",
                "password 1",
                $"{P256Certificate}?",
                "ecdsa-sha2-nistp256?",
            ],
            _application.Asked
        );
        Assert.Equal(
            [
                "file-p256 beside Refused",
                "file-p256  Refused",
                "  PartiallyAccepted",
                "file-p256 beside Refused",
                "file-p256  Refused",
            ],
            Describe(error.Attempts)
        );
    }

    // The server wants two keys and has the one of this file. A signature has shown that the certificate was right.
    [Fact(Timeout = Limit)]
    public async Task A_file_whose_certificate_was_accepted_is_not_opened_again_to_see_its_key()
    {
        string path = Write("id", HiddenFile);
        Write("id-cert.pub", Line(HiddenKey, "beside"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [Files(_application.Passphrase(Passphrase), path)],
                message =>
                {
                    byte[][] answer = Take(message);
                    return message.IsFlagged ? [Partial("publickey")] : answer;
                }
            )
        );

        Assert.Equal([$"{P256Certificate}?", "passphrase of id 1", $"{P256Certificate}!"], _application.Asked);
        Assert.Equal(["file-p256 beside PartiallyAccepted"], Describe(error.Attempts));
        Assert.Equal(0, _application.Undisposed);
    }

    [Fact(Timeout = Limit)]
    public async Task Nobody_is_asked_for_a_passphrase_when_the_server_refuses_the_certificate_and_the_key()
    {
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        Write("id-cert.pub", Line(FileKey, "beside"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Refuse)
        );

        Assert.Equal([$"{Ed25519Certificate}?", "ssh-ed25519?"], _application.Asked);
        Assert.Equal(["file beside Refused", "file  Refused"], Describe(error.Attempts));
    }

    // A file that does not open is of no use for the key either, and nobody is asked for its passphrase again.
    [Fact(Timeout = Limit)]
    public async Task A_file_that_does_not_open_for_its_certificate_is_not_tried_for_its_key()
    {
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        Write("id-cert.pub", Line(FileKey, "beside"));
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase((string?)null), path)], Take)
        );

        Assert.Equal([$"{Ed25519Certificate}?", "passphrase of id 1"], _application.Asked);
        Assert.Equal(["file beside NotTried"], Describe(error.Attempts));
        Assert.Contains(path, error.Attempts[0].WhyNotTried, StringComparison.Ordinal);
    }

    // The method's own list takes the place of the file beside the key, also when it is empty.
    [Theory(Timeout = Limit)]
    [InlineData(null, "file beside Refused,file  Refused")]
    [InlineData("", "file  Refused")]
    [InlineData("one,two", "file one Refused,file two Refused,file  Refused")]
    public async Task The_certificates_of_the_method_take_the_place_of_the_file_beside_the_key(string? given, string attempts)
    {
        string path = Write("id", OpenSshKeyFileTests.Ed25519);
        Write("id-cert.pub", Line(FileKey, "beside"));
        SshCertificate[]? certificates = given
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(keyId => SshCertificate.Parse(Line(FileKey, keyId)))
            .Append(new CertificateBuilder(LoginKeys.P256.PublicKey, LoginKeys.Other).Certificate())
            .ToArray();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshPublicKeyAuthentication([path]) { Certificates = certificates }], Refuse)
        );

        Assert.Equal(attempts.Split(','), Describe(error.Attempts));
    }

    // PuTTY stores a certificate in the place of the public half. The one beside the file has its turn behind it.
    [Fact(Timeout = Limit)]
    public Task The_certificate_in_a_PuTTY_file_is_offered_first() => RequireOfferedAsync(null, "stored,beside,");

    // Once the server has refused both, the key itself has its turn, and only then is anybody asked for the passphrase.
    [Fact(Timeout = Limit)]
    public async Task The_key_of_a_PuTTY_file_logs_in_when_its_certificates_are_refused()
    {
        string path = Write("id.ppk", PuttyFile("stored").Write());
        Write("id.ppk-cert.pub", Line(PuttyKey, "beside"));
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [Files(_application.Passphrase(Passphrase), path)],
            message => message.Algorithm == Ed25519Certificate ? Refuse(message) : Take(message)
        );

        Assert.Equal(
            [$"{Ed25519Certificate}?", $"{Ed25519Certificate}?", "ssh-ed25519?", "passphrase of id.ppk 1", "ssh-ed25519!"],
            _application.Asked
        );
        string?[] shown = ["stored", "beside", null];
        Assert.Equal(shown, login.Attempts!.Select(attempt => attempt.CertificateId));
        Assert.Equal(SshCertificate.Parse(Line(PuttyKey, "stored")).Blob.ToArray(), login.Messages[2].Blob);
        Assert.All(login.Attempts!, attempt => Assert.Equal(PuttyKey.Fingerprint, attempt.KeyFingerprint));
        LoginMessage request = login.Messages[^1];
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
        Assert.True(PuttyKey.Verify(SshSignatureAlgorithm.Ed25519, signed, request.Signature));
        Assert.Equal(0, _application.Undisposed);
    }

    // The list of the method takes the place of the file beside the key and not that of the stored one, which may stand in the
    // list too.
    [Theory(Timeout = Limit)]
    [InlineData("", "stored,")]
    [InlineData("one,stored,two", "stored,one,two,")]
    public Task The_certificate_in_a_PuTTY_file_stands_in_front_of_the_list_of_the_method(string given, string shown) =>
        RequireOfferedAsync(given, shown);

    // What is typed one after another, where `-` gives up. The third wrong one is the last.
    [Theory(Timeout = Limit)]
    [InlineData("right", 1, true)]
    [InlineData("wrong,right", 2, true)]
    [InlineData(",right", 2, true)]
    [InlineData("-", 1, false)]
    [InlineData("wrong,-", 2, false)]
    [InlineData("wrong,wrong,wrong,right", 3, false)]
    public async Task An_encrypted_PuTTY_file_logs_in_with_its_passphrase(string typed, int questions, bool opens)
    {
        string path = Write("id.ppk", PuttyFile("stored").Write());
        string?[] answers =
        [
            .. typed
                .Split(',')
                .Select(text =>
                    text switch
                    {
                        "-" => null,
                        "right" => Passphrase,
                        _ => text,
                    }
                ),
        ];
        await using var login = new ScriptedLogin();

        Task<string> running = login.RunAsync([Files(_application.Passphrase(answers), path)], Take);

        List<string> expected =
        [
            $"{Ed25519Certificate}?",
            .. Enumerable.Range(1, questions).Select(question => $"passphrase of id.ppk {question}"),
        ];
        if (opens)
        {
            Assert.Equal("publickey", await running);
            expected.Add($"{Ed25519Certificate}!");
            LoginMessage request = login.Messages[^1];
            byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
            Assert.True(PuttyKey.Verify(SshSignatureAlgorithm.Ed25519, signed, request.Signature));
        }
        else
        {
            SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() => running);
            SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
            Assert.Contains(path, attempt.WhyNotTried, StringComparison.Ordinal);
        }

        Assert.Equal(expected, _application.Asked);
        Assert.Equal(0, _application.Undisposed);
    }

    // Such a file is never one of a security key, which always shows its public half. What lies beside it is another key's.
    [Theory(Timeout = Limit)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task What_a_security_key_left_beside_a_file_does_not_hide_the_file(bool hasPublicFile, bool hasCertificate)
    {
        SshPublicKey other = LoginKeys.SkEd25519.PublicKey;
        string path = Write("id", HiddenFile);
        if (hasPublicFile)
        {
            Write("id.pub", $"{other}\n");
        }

        if (hasCertificate)
        {
            Write("id-cert.pub", Line(other, "of a security key"));
        }

        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal(["passphrase of id 1", "ecdsa-sha2-nistp256?", "ecdsa-sha2-nistp256!"], _application.Asked);
        Assert.Equal(["file-p256  Accepted"], Describe(login.Attempts!));

        // Without the passphrase nobody knows which key the file holds, and it is not said to be the other one.
        await using var failing = new ScriptedLogin();
        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            failing.RunAsync([Files(_application.Passphrase((string?)null), path)], Take)
        );
        Assert.Equal(["  NotTried"], Describe(error.Attempts));
    }

    // 81 bytes stand around the certificate in the question. The second certificate is short enough for that and too long for the
    // signed request, which shows once the file is open. It is not opened a second time for its key.
    [Theory(Timeout = Limit)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task A_certificate_beside_a_file_that_is_too_long_leaves_the_key_its_turn(int over, bool isAsked)
    {
        const int longest = 32_768 - 81;
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        int around = SshCertificate.Parse(Line(FileKey, "")).Blob.Length;
        Write("id-cert.pub", Line(FileKey, new string('k', longest + over - around)));
        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        string[] expected = isAsked
            ? [$"{Ed25519Certificate}?", "passphrase of id 1", "ssh-ed25519?", "ssh-ed25519!"]
            : ["ssh-ed25519?", "passphrase of id 1", "ssh-ed25519!"];
        Assert.Equal(expected, _application.Asked);
        Assert.Equal(
            [SshAuthenticationOutcome.NotTried, SshAuthenticationOutcome.Accepted],
            login.Attempts!.Select(attempt => attempt.Outcome)
        );
        Assert.Contains("32768 at most", login.Attempts![0].WhyNotTried, StringComparison.Ordinal);
    }

    // Who signed it can be nobody's guess here, and the server may know: one signed with SHA-1, and one of a newer type of key.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_certificate_beside_a_file_that_cannot_be_verified_here_is_offered(int which)
    {
        CertificateBuilder builder = CertificateFileTests.Unverified(FileKey)[which];
        Assert.False(builder.Certificate().IsSignatureVerified);
        string path = Write("id", OpenSshKeyFileTests.Ed25519);
        Write("id-cert.pub", builder.Line());
        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(null, path)], Take);

        Assert.Equal([$"{Ed25519Certificate}?", $"{Ed25519Certificate}!"], _application.Asked);
        Assert.Equal([$"file {builder.KeyId} Accepted"], Describe(login.Attempts!));
        Assert.Equal(builder.Blob(), login.Messages[^1].Blob);
    }

    // As with a loaded key: the server that takes it is told the host's key, and the signature covers it.
    [Theory(Timeout = Limit)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_key_file_signs_for_the_host_that_the_request_names(bool isAnnounced, bool hasCertificate)
    {
        byte[] hostKey = PeerKeys.EcdsaP384Host.PublicKey.Blob.ToArray();
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        if (hasCertificate)
        {
            Write("id-cert.pub", Line(FileKey, "beside"));
        }

        await using var login = new ScriptedLogin();
        login.Link.Extensions = new SshServerExtensions { HostBoundPublicKey = isAnnounced };
        login.Link.HostKeyBlob = hostKey;

        Func<LoginMessage, byte[][]> server = message =>
            message.Method == "none" ? [Failure("publickey")]
            : message.IsFlagged ? [Success]
            : [PublicKeyOk(message)];
        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], server);

        string shown = hasCertificate ? $"file-cert {Ed25519Certificate}" : "file ssh-ed25519";
        string form = isAnnounced ? "host-bound sign" : "sign";
        Assert.Equal(["none", $"query {shown}", $"{form} {shown}"], login.Heard);
        LoginMessage request = login.Messages[^1];
        Assert.Equal(isAnnounced ? hostKey : [], request.HostKey);
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
        Assert.True(FileKey.Verify(SshSignatureAlgorithm.Ed25519, signed, request.Signature));
    }

    // The server has the key already and wants another one. Neither the key nor a certificate over it is shown again by a file,
    // and nobody is asked for the passphrase of a file that has nothing more to give.
    [Theory(Timeout = Limit)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_file_with_a_key_that_was_accepted_already_is_left_alone(bool showsItsKey, bool byCertificate)
    {
        string file = showsItsKey ? OpenSshKeyFileTests.Aes256Ctr : HiddenFile;
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using SshPrivateKey loaded = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(file), passphrase);
        string path = Write("id", file);
        Write("id-cert.pub", Line(loaded.PublicKey, "beside"));
        SshCertificate[] given = byCertificate ? [SshCertificate.Parse(Line(loaded.PublicKey, "given"))] : [];
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [
                new SshPublicKeyAuthentication(loaded) { Certificates = given },
                Files(_application.Passphrase(Passphrase), path),
                new SshPublicKeyAuthentication(LoginKeys.Ed25519),
            ],
            message =>
            {
                byte[][] answer = Take(message);
                bool isFirst =
                    message.IsFlagged && LoginKeys.NameOf(message.Blob)?.StartsWith("file", StringComparison.Ordinal) == true;
                return isFirst ? [Partial("publickey")] : answer;
            }
        );

        string name = LoginKeys.NameOf(loaded.PublicKey.Fingerprint)!;
        Assert.Equal(
            [$"{name} {(byCertificate ? "given" : "")} PartiallyAccepted", "ed25519  Accepted"],
            Describe(login.Attempts!)
        );
        Assert.DoesNotContain(_application.Asked, asked => asked.StartsWith("passphrase", StringComparison.Ordinal));
    }

    // Whatever is wrong with it, the key logs in without it, and the log says why it was passed over. That is no attempt: the
    // server was not asked, and nobody asked for the file.
    [Theory(Timeout = Limit)]
    [InlineData("missing", null)]
    [InlineData("empty", "")]
    [InlineData("a public key", "")]
    [InlineData("damaged", "")]
    [InlineData("too long", "")]
    [InlineData("a folder", "UnauthorizedAccessException.")]
    [InlineData("a host's", "It is a host's, and nobody logs in with it.")]
    [InlineData("over another key", "It is over another key.")]
    public async Task A_certificate_file_that_is_of_no_use_is_passed_over(string fault, string? why)
    {
        const int longest = 1_000;
        string path = Write("id", OpenSshKeyFileTests.Ed25519);
        switch (fault)
        {
            case "missing":
                break;
            case "a folder":
                _folder.CreateSubdirectory("id-cert.pub");
                break;
            default:
                string line = Line(FileKey, "beside");
                Write(
                    "id-cert.pub",
                    fault switch
                    {
                        "empty" => "",
                        "a public key" => OpenSshKeyFileTests.Ed25519Public,
                        "damaged" => line[..^8],
                        "too long" => line + new string('\n', longest),
                        "a host's" => new CertificateBuilder(FileKey, LoginKeys.Other) { Role = 2 }.Line(),
                        _ => Line(LoginKeys.Ed25519.PublicKey, "of another"),
                    }
                );
                break;
        }

        var logger = new RecordingLogger();
        await using var login = new ScriptedLogin(limits: new RemoteLimits { MaxKeyFileLength = longest }, logger: logger);

        await login.RunAsync([Files(null, path)], Take);

        Assert.Equal(["none", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);
        Assert.Equal(["file  Accepted"], Describe(login.Attempts!));
        string[] lines = [.. logger.Lines.Where(line => line.Contains("certificate", StringComparison.Ordinal))];
        if (why is null)
        {
            Assert.Empty(lines);
            return;
        }

        string start =
            $"Login to peer.test:22: the certificate file {RemoteText.Escape($"{path}-cert.pub", 1_024)} is passed over. ";
        string written = Assert.Single(lines);
        Assert.StartsWith(start + why, written, StringComparison.Ordinal);
        Assert.True(written.Length > start.Length, written);
    }

    // The file holds only a handle that means something to the device. Whoever has one is told the way that works, before anybody
    // is asked for a passphrase and before the server counts an attempt. A certificate beside it changes nothing.
    [Theory(Timeout = Limit)]
    [InlineData(OpenSshKeyFileTests.SkEd25519, false)]
    [InlineData(OpenSshKeyFileTests.SkEd25519, true)]
    [InlineData(OpenSshKeyFileTests.SkP256, false)]
    [InlineData(OpenSshKeyFileTests.SkP256, true)]
    public async Task The_file_of_a_security_key_says_that_an_agent_is_the_way(string type, bool isEncrypted)
    {
        byte[] file = OpenSshKeyFileTests.SecurityKeyFile(type, isEncrypted);
        SshPublicKey? key = SshPrivateKey.ReadPublicHalf(file, RemoteLimits.Default);
        Assert.Equal(type, key?.KeyType);
        string path = Write("id_sk", file);
        Write("id_sk-cert.pub", Line(key!, "beside"));
        string next = Write("id", OpenSshKeyFileTests.Ed25519);
        await using var login = new ScriptedLogin();

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path, next)], Take);

        Assert.Equal(["none", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);
        Assert.Equal(["ssh-ed25519?", "ssh-ed25519!"], _application.Asked);
        Assert.Equal(2, login.Attempts!.Count);
        SshAuthenticationAttempt attempt = login.Attempts[0];
        Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
        Assert.Equal(key!.Fingerprint, attempt.KeyFingerprint);
        Assert.Null(attempt.CertificateId);
        Assert.Contains(path, attempt.WhyNotTried, StringComparison.Ordinal);
        Assert.Contains("ssh-add", attempt.WhyNotTried, StringComparison.Ordinal);
    }

    private static SshPublicKeyAuthentication Files(
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase,
        params string[] paths
    ) => new(paths, passphrase);

    // The line of a -cert.pub file, without its line break. The authority signs the same each time.
    private static string Line(SshPublicKey key, string keyId) =>
        new CertificateBuilder(key, LoginKeys.Other) { KeyId = keyId }.Line();

    // All that a PuTTY file with a certificate has to show stands in the clear, so a server that refuses it causes no question.
    // `shown` names the certificates by their ids, and the key by none.
    private async Task RequireOfferedAsync(string? given, string shown)
    {
        string path = Write("id.ppk", PuttyFile("stored").Write());
        Write("id.ppk-cert.pub", Line(PuttyKey, "beside"));
        SshCertificate[]? certificates = given
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(keyId => SshCertificate.Parse(Line(PuttyKey, keyId)))
            .ToArray();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication([path], _application.Passphrase(Passphrase)) { Certificates = certificates }],
                Refuse
            )
        );

        Assert.Equal(shown.Split(','), error.Attempts.Select(attempt => attempt.CertificateId ?? ""));
        Assert.All(error.Attempts, attempt => Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome));
        Assert.All(error.Attempts, attempt => Assert.Equal(PuttyKey.Fingerprint, attempt.KeyFingerprint));
        Assert.Equal(SshCertificate.Parse(Line(PuttyKey, "stored")).Blob.ToArray(), login.Messages[2].Blob);
        Assert.DoesNotContain(_application.Asked, asked => asked.StartsWith("passphrase", StringComparison.Ordinal));
    }

    // An encrypted file of the key PuttyKey that stores this certificate.
    private static PuttyKeyFileTests.Parts PuttyFile(string keyId) =>
        new()
        {
            Algorithm = Ed25519Certificate,
            PublicBlob = SshCertificate.Parse(Line(PuttyKey, keyId)).Blob.ToArray(),
            Passphrase = Encoding.UTF8.GetBytes(Passphrase),
        };

    private static IEnumerable<string> Describe(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.CertificateId} {attempt.Outcome}");

    // A server that refuses every key until it has the password, and answers what comes behind it as it is told here.
    private Func<LoginMessage, byte[][]> BehindThePassword(Func<LoginMessage, byte[][]> answer)
    {
        bool isPasswordKnown = false;
        return message =>
        {
            if (message.Method == "password")
            {
                isPasswordKnown = true;
                return [Partial("publickey")];
            }

            if (isPasswordKnown)
            {
                return answer(message);
            }

            _ = Refuse(message);
            return [Failure("publickey", "password")];
        };
    }

    // Both note what the server is asked beside the questions to the application.
    private byte[][] Take(LoginMessage message)
    {
        if (message.Method != "publickey")
        {
            return [Failure("publickey")];
        }

        Note(message);
        return message.IsFlagged ? [Success] : [PublicKeyOk(message)];
    }

    private byte[][] Refuse(LoginMessage message)
    {
        if (message.Method == "publickey")
        {
            Note(message);
        }

        return [Failure("publickey")];
    }

    private void Note(LoginMessage message) => _application.Note(message.Algorithm + (message.IsFlagged ? "!" : "?"));

    private string Write(string name, string content) => Write(name, Encoding.UTF8.GetBytes(content));

    private string Write(string name, byte[] content)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, content);
        return path;
    }
}
