using System.Globalization;
using System.Security.Cryptography;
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
    public async Task The_certificate_in_a_PuTTY_file_is_offered_first()
    {
        byte[] seed = [.. Enumerable.Range(1, 32).Select(static i => (byte)i)];
        using SshPrivateKey key = SshPrivateKey.FromEd25519(seed, "");
        byte[] stored = new CertificateBuilder(key.PublicKey, LoginKeys.Other) { KeyId = "stored" }.Blob();
        string path = Write("id.ppk", PuttyFile(Ed25519Certificate, stored, Field(seed)));
        Write("id.ppk-cert.pub", Line(key.PublicKey, "beside"));
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [Files(null, path)],
            message => message.Algorithm == Ed25519Certificate ? Refuse(message) : Take(message)
        );

        Assert.Equal([$"{Ed25519Certificate}?", $"{Ed25519Certificate}?", "ssh-ed25519?", "ssh-ed25519!"], _application.Asked);
        string?[] shown = ["stored", "beside", null];
        Assert.Equal(shown, login.Attempts!.Select(attempt => attempt.CertificateId));
        Assert.Equal(stored, login.Messages[2].Blob);
        Assert.All(login.Attempts!, attempt => Assert.Equal(key.PublicKey.Fingerprint, attempt.KeyFingerprint));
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

    // A file of PuTTY's version 3 that is not encrypted, whose checksum has an empty key.
    private static byte[] PuttyFile(string type, byte[] publicBlob, byte[] privatePart)
    {
        byte[] noKey = [];
        byte[] covered = [.. Field(type), .. Field("none"), .. Field("a comment"), .. Field(publicBlob), .. Field(privatePart)];
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"PuTTY-User-Key-File-3: {type}\nEncryption: none\nComment: a comment\n");
        AddLines("Public-Lines", publicBlob);
        AddLines("Private-Lines", privatePart);
        text.Append(
            CultureInfo.InvariantCulture,
            $"Private-MAC: {Convert.ToHexStringLower(HMACSHA256.HashData(noKey, covered))}\n"
        );
        return Encoding.ASCII.GetBytes(text.ToString());

        void AddLines(string name, byte[] data)
        {
            char[][] lines = [.. Convert.ToBase64String(data).Chunk(64)];
            text.Append(CultureInfo.InvariantCulture, $"{name}: {lines.Length}\n");
            foreach (char[] line in lines)
            {
                text.Append(line).Append('\n');
            }
        }
    }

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
