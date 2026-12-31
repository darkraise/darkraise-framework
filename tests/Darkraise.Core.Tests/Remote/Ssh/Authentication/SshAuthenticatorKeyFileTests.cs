using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method over key files. `file` and `file-p256` are the names of the keys in them (LoginKeys). Encrypted files
// of OpenSSH's own format show their public half, and encrypted files of the older PEM format do not.
public sealed class SshAuthenticatorKeyFileTests : IDisposable
{
    private const int Limit = 60_000;
    private const string Passphrase = OpenSshKeyFileTests.Passphrase;

    // Above every key file that these tests write.
    private const int FileLimit = 600;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-login-");
    private readonly LoginApplication _application = new();

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = Limit)]
    public async Task A_plain_file_logs_in_without_a_question()
    {
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [Files(_application.Passphrase("never"), Write("id", OpenSshKeyFileTests.Ed25519))],
            Take
        );

        Assert.Equal("publickey", method);
        Assert.Equal(["none", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);
        Assert.Equal(["ssh-ed25519?", "ssh-ed25519!"], _application.Asked);
    }

    // A plain file has its private key in the clear. It is read twice, for its public half and for the signature.
    [Fact(Timeout = Limit)]
    public async Task Nothing_of_a_key_file_stays_in_memory_behind_the_login()
    {
        var buffers = new ConcurrentBag<byte[]>();
        string path = Write("id", OpenSshKeyFileTests.Ed25519);
        await using var login = new ScriptedLogin();
        SecretBuffer.CreatedInFlowForTests.Value = buffers.Add;
        try
        {
            await login.RunAsync([Files(null, path)], Take);
        }
        finally
        {
            SecretBuffer.CreatedInFlowForTests.Value = null;
        }

        Assert.Equal(["none", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);

        // At least the file twice and the seed of the key.
        Assert.True(buffers.Count >= 3);
        Assert.Equal(2, buffers.Count(buffer => buffer.Length == OpenSshKeyFileTests.Ed25519.Length + 1));
        Assert.All(buffers, buffer => Assert.False(buffer.AsSpan().ContainsAnyExcept((byte)0)));
    }

    // `?` is the server being asked about a key and `!` the signed request, between the questions to the application.
    [Fact(Timeout = Limit)]
    public async Task The_passphrase_is_asked_for_when_the_server_would_take_the_key()
    {
        await using var login = new ScriptedLogin();
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);

        await login.RunAsync([Files(_application.Passphrase("wrong", Passphrase), path)], Take);

        Assert.Equal(["ssh-ed25519?", "passphrase of id 1", "passphrase of id 2", "ssh-ed25519!"], _application.Asked);
        Assert.Equal(0, _application.Undisposed);
    }

    [Fact(Timeout = Limit)]
    public async Task Nobody_is_asked_for_the_passphrase_of_a_key_that_the_server_refuses()
    {
        await using var login = new ScriptedLogin();
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase(Passphrase), path)], _ => [Failure("publickey")])
        );

        Assert.Empty(_application.Asked);
        Assert.Equal(["publickey file Refused"], Describe(error));
    }

    // Where the file does not show it, the public half comes from the file beside it.
    [Fact(Timeout = Limit)]
    public async Task The_public_half_may_stand_in_the_file_beside_it()
    {
        await using var login = new ScriptedLogin();
        string path = Write("id", PemKeyFileTests.P256Sec1Locked);
        Write("id.pub", $"# a comment\r\n\r\n{OpenSshKeyFileTests.P256Public} user@host\r\n");

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal(["ecdsa-sha2-nistp256?", "passphrase of id 1", "ecdsa-sha2-nistp256!"], _application.Asked);
        Assert.Equal(["none", "query file-p256 ecdsa-sha2-nistp256", "sign file-p256 ecdsa-sha2-nistp256"], login.Heard);
    }

    [Theory(Timeout = Limit)]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ssh-ed25519 no-key user@host\n")]
    public async Task A_file_without_a_public_half_is_opened_before_its_key_is_offered(string? beside)
    {
        await using var login = new ScriptedLogin();
        string path = Write("id", PemKeyFileTests.P256Sec1Locked);
        if (beside is not null)
        {
            Write("id.pub", beside);
        }

        await login.RunAsync([Files(_application.Passphrase(Passphrase), path)], Take);

        Assert.Equal(["passphrase of id 1", "ecdsa-sha2-nistp256?", "ecdsa-sha2-nistp256!"], _application.Asked);
    }

    // When the walk starts again, the key of a file that had to be opened is known: nobody types a passphrase to learn that the
    // server refuses it once more.
    [Fact(Timeout = Limit)]
    public async Task A_file_that_was_opened_for_its_public_half_is_not_opened_for_it_again()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        await using var login = new ScriptedLogin();
        string path = Write("id", PemKeyFileTests.P256Sec1Locked);
        bool isPasswordKnown = false;

        await login.RunAsync(
            [Files(_application.Passphrase(Passphrase), path), new SshPasswordAuthentication(password)],
            message =>
            {
                if (message.Method == "password")
                {
                    isPasswordKnown = true;
                    return [Partial("publickey")];
                }

                return message.Method == "publickey" && !isPasswordKnown ? [Failure("publickey", "password")] : Take(message);
            }
        );

        Assert.Equal(
            [
                "none",
                "query file-p256 ecdsa-sha2-nistp256",
                "password p",
                "query file-p256 ecdsa-sha2-nistp256",
                "sign file-p256 ecdsa-sha2-nistp256",
            ],
            login.Heard
        );
        Assert.Equal(
            ["passphrase of id 1", "ecdsa-sha2-nistp256?", "passphrase of id 1", "ecdsa-sha2-nistp256!"],
            _application.Asked
        );
    }

    // Each of these files is of no use in a way of its own. That is an attempt which was not made, with the name of the key
    // where one is known, and the file behind it has its turn.
    [Theory(Timeout = Limit)]
    [InlineData("missing", null)]
    [InlineData("a folder", null)]
    [InlineData("empty", null)]
    [InlineData("no key", null)]
    [InlineData("too long", null)]
    [InlineData("no passphrase for a hidden public half", null)]
    [InlineData("no callback", "file")]
    [InlineData("no passphrase", "file")]
    [InlineData("a wrong passphrase", "file")]
    [InlineData("another key than the file beside it says", "file")]
    public async Task A_file_that_is_of_no_use_is_passed_over(string fault, string? key)
    {
        string bad = fault switch
        {
            "missing" => Path.Combine(_folder.FullName, "bad"),
            "a folder" => _folder.CreateSubdirectory("bad").FullName,
            "empty" => Write("bad", ""),
            "no key" => Write("bad", "not a key\n"),
            "too long" => Write("bad", new string('\n', FileLimit) + OpenSshKeyFileTests.Ed25519),
            "no passphrase for a hidden public half" => Write("bad", PemKeyFileTests.P256Sec1Locked),
            "another key than the file beside it says" => Write("bad", PemKeyFileTests.P256Sec1Locked),
            _ => Write("bad", OpenSshKeyFileTests.Aes256Ctr),
        };
        if (fault == "another key than the file beside it says")
        {
            Write("bad.pub", OpenSshKeyFileTests.Ed25519Public);
        }

        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = fault switch
        {
            "no callback" => null,
            "a wrong passphrase" => _application.Passphrase("wrong"),
            "another key than the file beside it says" => _application.Passphrase(Passphrase),
            _ => _application.Passphrase((string?)null),
        };
        string good = Write("good", OpenSshKeyFileTests.P256);
        await using var login = new ScriptedLogin(limits: new RemoteLimits { MaxKeyFileLength = FileLimit });

        // The server takes the bad file's key where it comes to that, and refuses the good one, so that both are attempts.
        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [Files(passphrase, bad, good)],
                message => message.Algorithm == "ecdsa-sha2-nistp256" ? [Failure("publickey")] : Take(message)
            )
        );

        Assert.Equal([$"publickey {key} NotTried", "publickey file-p256 Refused"], Describe(error));
        Assert.Contains(bad, error.Attempts[0].WhyNotTried, StringComparison.Ordinal);
        Assert.DoesNotContain(login.Heard, message => message.StartsWith("sign", StringComparison.Ordinal));
        Assert.Equal(0, _application.Undisposed);
    }

    // What the file system says may be anything, so of its exceptions the type alone is named.
    [Fact(Timeout = Limit)]
    public async Task The_failure_says_which_file_did_not_open_and_why()
    {
        string missing = Path.Combine(_folder.FullName, "missing");
        string locked = Write("locked", OpenSshKeyFileTests.Aes256Ctr);
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(_application.Passphrase("wrong"), missing, locked)], Take)
        );

        string[] expected =
        [
            $"The key file {missing} cannot be used: FileNotFoundException.",
            $"The key file {locked} cannot be used: The passphrase does not open the key file.",
        ];
        Assert.Equal(expected, error.Attempts.Select(attempt => attempt.WhyNotTried));
        Assert.EndsWith(string.Join(' ', expected), error.Message, StringComparison.Ordinal);
    }

    [Theory(Timeout = Limit)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_file_may_be_as_long_as_the_limit(int more, bool isTaken)
    {
        await using var login = new ScriptedLogin(limits: new RemoteLimits { MaxKeyFileLength = FileLimit });
        string key = OpenSshKeyFileTests.Ed25519;
        string path = Write("id", new string('\n', FileLimit + more - key.Length) + key);

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([Files(null, path)], _ => [Failure("publickey")])
        );

        string[] expected = isTaken ? ["none", "query file ssh-ed25519"] : ["none"];
        Assert.Equal(expected, login.Heard);
    }

    // A file is looked at when its turn comes: one that no turn reaches need not be there, and one may still come.
    [Fact(Timeout = Limit)]
    public async Task A_file_is_read_when_its_turn_comes()
    {
        await using var login = new ScriptedLogin();
        string path = Path.Combine(_folder.FullName, "id");
        Task<string> running = login.Start([Files(null, path, Path.Combine(_folder.FullName, "missing"))]);
        Assert.Equal("service ssh-userauth", (await login.ReceiveAsync()).ToString());

        Write("id", OpenSshKeyFileTests.Ed25519);
        login.Send(ServiceAccept);
        await login.ReceiveAsync();
        login.Send(Failure("publickey"));

        LoginMessage query = await login.ReceiveAsync();
        login.Send(PublicKeyOk(query));
        Assert.Equal("sign file ssh-ed25519", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
    }

    // A key file may be opened with several questions, which are one after another too: no banner is shown over an open one, and
    // one that waits is shown before the next.
    [Fact(Timeout = Limit)]
    public async Task A_banner_is_shown_between_two_questions_for_a_passphrase()
    {
        await using var login = new ScriptedLogin { Banner = _application.Banner };
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>> ask = _application.Passphrase(
            "wrong",
            Passphrase
        );
        Task<string> running = login.Start([
            Files(
                async (request, token) =>
                {
                    RemoteSecret? given = await ask(request, token);
                    if (request.Attempt == 1)
                    {
                        // The banner is there when the number behind it was refused.
                        login.Send(Banner("hurry"), [59]);
                        await LoginApplication.WaitUntilAsync(() => login.Link.Unknown == 1, token);
                    }

                    return given;
                },
                path
            ),
        ]);
        await login.GreetAsync("publickey");
        login.Send(PublicKeyOk(await login.ReceiveAsync()));
        Assert.True((await login.ReceiveAsync()).IsFlagged);
        login.Send(Success);

        Assert.Equal("publickey", await login.EndAsync(running));
        Assert.Equal(["passphrase of id 1", "banner hurry", "passphrase of id 2"], _application.Asked);
    }

    // An exception of the application is no fault of the file, even one that a file could have thrown.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_passphrase_callback_throws_ends_the_login(bool isRemote)
    {
        IOException thrown = isRemote ? new RemoteException("mine", isTransient: false) : new IOException("mine");
        await using var login = new ScriptedLogin();
        string path = Write("id", OpenSshKeyFileTests.Aes256Ctr);

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() =>
            login.RunAsync([Files((_, _) => throw thrown, path, path)], Take)
        );

        Assert.Same(thrown, error);
        Assert.Equal(["none", "query file ssh-ed25519"], login.Heard);
    }

    private static SshPublicKeyAuthentication Files(
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase,
        params string[] paths
    ) => new(paths, passphrase);

    private static IEnumerable<string> Describe(SshAuthenticationException error) =>
        error.Attempts.Select(attempt => $"{attempt.Method} {LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.Outcome}");

    // A server that takes any key. It notes what it is asked beside the questions to the application.
    private byte[][] Take(LoginMessage message)
    {
        if (message.Method != "publickey")
        {
            return [Failure("publickey")];
        }

        _application.Note(message.Algorithm + (message.IsFlagged ? "!" : "?"));
        return message.IsFlagged ? [Success] : [PublicKeyOk(message)];
    }

    private string Write(string name, string content)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }
}
