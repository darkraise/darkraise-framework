using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// How the files say to log in: the methods, their order, the keys and the agents.
public sealed class SshHostResolverLoginTests : IDisposable
{
    private const int Limit = 60_000;
    private const string PageantFile = @"C:\Users\alice\.ssh\pageant.conf";
    private const string Prompts = "answers 3, password 3";

    private readonly ConfigurationFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    // The home directory has the key id_ed25519 alone of those that OpenSSH looks for.
    [Fact]
    public async Task The_methods_are_those_of_the_lines_in_their_order()
    {
        (string Lines, string Expected, string Reported)[] rows =
        [
            ("", $"agent with ed25519, agent, files, {Prompts}", ""),
            ("IdentitiesOnly yes", $"agent with ed25519, files, {Prompts}", ""),
            // The files that are named take the place of the others.
            ("IdentityFile /keys/deploy", $"agent with rsa, agent, files, {Prompts}", ""),
            ("IdentityFile /keys/deploy\nIdentityFile ~/.ssh/id_ed25519", $"agent with rsa ed25519, agent, files, {Prompts}", ""),
            ("IdentityFile none", $"agent, {Prompts}", ""),
            ("IdentityFile none\nIdentityFile /keys/deploy", $"agent with rsa, agent, files, {Prompts}", ""),
            ("IdentityFile none\nIdentitiesOnly yes", Prompts, ""),
            ("IdentityFile ${UNSET}", $"agent, {Prompts}", "web IdentityFile ${UNSET}"),
            // A public half picks a key of the agent, with the private one beside it or without.
            ("IdentityFile /keys/shown", $"agent with other, agent, {Prompts}", ""),
            ("IdentityFile /keys/shown.pub", $"agent with other, agent, {Prompts}", ""),
            ("IdentityFile /keys/shown\nIdentityFile /keys/shown.pub", $"agent with other, agent, {Prompts}", ""),
            ("IdentityFile /keys/locked", $"agent with p256, agent, files, {Prompts}", ""),
            // The login says what is wrong with a file that is there.
            ("IdentityFile /keys/odd", $"agent, files, {Prompts}", ""),
            ("IdentityFile /keys/odd\nIdentitiesOnly yes", $"files, {Prompts}", ""),
            ("IdentityFile /keys/missing", $"agent, {Prompts}", "web IdentityFile /keys/missing"),
            ("IdentityFile /keys/missing\nIdentitiesOnly yes", Prompts, "web IdentityFile /keys/missing"),
            ("IdentityAgent none", $"files, {Prompts}", ""),
            ("IdentityAgent $UNSET", $"files, {Prompts}", "web IdentityAgent $UNSET"),
            // Whoever names an agent does not mean the keys of another one.
            ("IdentityAgent ${UNSET}/agent", $"files, {Prompts}", "web IdentityAgent ${UNSET}/agent"),
            ("PubkeyAuthentication no", Prompts, ""),
            ("PubkeyAuthentication no\nIdentityFile /keys/missing", Prompts, ""),
            ("PubkeyAuthentication unbound", $"agent with ed25519, agent, files, {Prompts}", ""),
            ("PubkeyAuthentication host-bound", $"agent with ed25519, agent, files, {Prompts}", ""),
            ("PasswordAuthentication no", "agent with ed25519, agent, files, answers 3", ""),
            ("KbdInteractiveAuthentication no", "agent with ed25519, agent, files, password 3", ""),
            ("NumberOfPasswordPrompts 1", "agent with ed25519, agent, files, answers 1, password 1", ""),
            ("NumberOfPasswordPrompts 0", "agent with ed25519, agent, files", ""),
            ("BatchMode yes", "agent with ed25519, agent, files", ""),
            ("PreferredAuthentications password,publickey", "password 3, agent with ed25519, agent, files", ""),
            ("PreferredAuthentications gssapi-with-mic,hostbased,password,password", "password 3", ""),
            ("PreferredAuthentications none", "", ""),
        ];
        List<string> wrong = [];
        foreach ((string lines, string expected, string reported) in rows)
        {
            var machine = new FakeMachine(lines);
            machine.Write("/home/alice/.ssh/id_ed25519", PeerKeys.Ed25519UserFile);
            machine.Write("/keys/deploy", PeerKeys.RsaUserFile);
            machine.Write("/keys/shown.pub", $"{LoginKeys.Other.PublicKey} alice@desk\n");
            machine.Write("/keys/locked", "no key\n");
            machine.Write("/keys/locked.pub", $"# deploy\n{LoginKeys.P256.PublicKey}\r\n");
            machine.Write("/keys/odd", "no key\n");
            SshResolvedHost host = await MakeAsking(machine).ResolveAsync("web", Token);

            string methods = Describe(host.Options.Authentication);
            string found = string.Join('\n', ShowLines(host.NotApplied));
            if (methods != expected || found != reported)
            {
                wrong.Add($"{lines}: <{methods}> and <{found}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_method_that_nobody_answers_for_is_left_out()
    {
        SshResolvedHost host = await new FakeMachine().ResolveAsync();

        Assert.Equal("agent", Describe(host.Options.Authentication));
    }

    [Fact]
    public async Task A_key_file_that_cannot_be_read_stays_in_the_login()
    {
        var machine = new FakeMachine();
        machine.Write("/home/alice/.ssh/id_rsa.pub", $"{PeerKeys.RsaUser.PublicKey}\n");
        Func<string, bool, Stream?> open = machine.Machine.OpenFile;
        machine.Machine = machine.Machine with
        {
            OpenFile = (path, isGuarded) =>
                path.EndsWith("id_rsa", StringComparison.Ordinal)
                    ? throw new UnauthorizedAccessException()
                    : open(path, isGuarded),
        };

        Assert.Equal("agent with rsa, agent, files", Describe((await machine.ResolveAsync()).Options.Authentication));
    }

    [Fact]
    public async Task A_file_that_is_too_long_shows_no_public_half()
    {
        var machine = new FakeMachine { Limits = new RemoteLimits { MaxKeyFileLength = PeerKeys.Ed25519UserFile.Length } };
        machine.Write("/home/alice/.ssh/id_ed25519", PeerKeys.Ed25519UserFile);
        Assert.Equal("agent with ed25519, agent, files", Describe((await machine.ResolveAsync()).Options.Authentication));

        machine.Write("/home/alice/.ssh/id_ed25519", PeerKeys.Ed25519UserFile + "\n");
        Assert.Equal("agent, files", Describe((await machine.ResolveAsync()).Options.Authentication));
    }

    [Fact]
    public async Task Nothing_of_a_key_file_stays_in_memory_behind_the_resolver()
    {
        var buffers = new ConcurrentBag<byte[]>();
        var machine = new FakeMachine();
        machine.Write("/home/alice/.ssh/id_ed25519", PeerKeys.Ed25519UserFile);
        SecretBuffer.CreatedInFlowForTests.Value = buffers.Add;
        try
        {
            await machine.ResolveAsync();
        }
        finally
        {
            SecretBuffer.CreatedInFlowForTests.Value = null;
        }

        Assert.Contains(buffers, static buffer => buffer.Length == PeerKeys.Ed25519UserFile.Length + 1);
        Assert.All(buffers, static buffer => Assert.False(buffer.AsSpan().ContainsAnyExcept((byte)0)));
    }

    // The agent that is forwarded shows which one the login has, for `ForwardAgent yes` means that one.
    [Theory]
    [InlineData(false, "", "none")]
    [InlineData(false, "ForwardAgent no", "none")]
    [InlineData(false, "ForwardAgent yes", "default /run/default")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent SSH_AUTH_SOCK", "default /run/default")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent none", "none")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent /run/a", "socket /run/a")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent ~/a", "socket /home/alice/a")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent $AGENT", "socket /run/other")]
    [InlineData(false, "ForwardAgent yes|IdentityAgent //./pipe/a", "socket //./pipe/a")]
    [InlineData(false, "ForwardAgent /run/b|IdentityAgent /run/a", "socket /run/b")]
    [InlineData(false, "ForwardAgent $AGENT|IdentityAgent none", "socket /run/other")]
    [InlineData(true, "ForwardAgent yes", "default /run/default")]
    [InlineData(true, @"ForwardAgent yes|IdentityAgent \\.\pipe\a", "pipe a")]
    [InlineData(true, @"ForwardAgent yes|IdentityAgent '\\.\pipe\openssh ssh-agent'", "pipe openssh ssh-agent")]
    [InlineData(true, "ForwardAgent yes|IdentityAgent //./pipe/a", "pipe a")]
    [InlineData(true, "ForwardAgent yes|IdentityAgent $PIPE", "pipe b")]
    [InlineData(true, "ForwardAgent yes|IdentityAgent C:/agent.sock", "socket C:/agent.sock")]
    public async Task An_agent_is_a_variable_a_socket_or_a_pipe(bool isWindows, string lines, string expected)
    {
        SshResolvedHost host = await MakeAgentMachine(isWindows, lines).ResolveAsync();

        Assert.Equal(expected, Describe(host.ShellOptions.ForwardAgent));
        Assert.Empty(host.NotApplied);
    }

    // Windows would take the step up, out of the folder of the pipes and to another computer.
    [Theory]
    [InlineData(@"IdentityAgent \\.\pipe\..\..\UNC\host\x", 1)]
    [InlineData(@"IdentityAgent '\\.\pipe\..\..\UNC\host\x'", 1)]
    [InlineData("IdentityAgent //./pipe/../../UNC/host/x", 1)]
    [InlineData("IdentityAgent //./pipe/./a", 1)]
    [InlineData(@"IdentityAgent \\.\pipe\a\.", 1)]
    [InlineData("User me|IdentityAgent $STEP", 2)]
    [InlineData("IdentityAgent none|ForwardAgent //./pipe/a/../b", 2)]
    public async Task A_pipe_that_leads_elsewhere_is_refused_with_its_line(string lines, int line)
    {
        FakeMachine machine = MakePageantMachine(lines);
        machine.Variables["STEP"] = @"\\.\pipe\..\..\UNC\host\x";

        SshConfigurationException error = await machine.StopAsync();

        Assert.StartsWith($"{machine.Machine.UserFile} line {line}: ", error.Message, StringComparison.Ordinal);
        Assert.IsType<ArgumentException>(error.InnerException);
    }

    // The one line that `pageant.exe --openssh-config FILE` writes, in the file that the user's own one includes. A user's name
    // may hold a space. The host's other lines hold beside it.
    [Fact]
    public async Task The_file_that_Pageant_writes_names_its_pipe()
    {
        string pipe = "pageant.Jane Doe." + new string('a', 64);
        FakeMachine machine = MakePageantMachine("Include pageant.conf|ForwardAgent yes|User jane");
        machine.Write(PageantFile, $"IdentityAgent \"//./pipe/{pipe}\"\r\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal($"pipe {pipe}", Describe(host.ShellOptions.ForwardAgent));
        Assert.Equal("jane", host.Options.UserName);
        Assert.Empty(host.NotApplied);
    }

    // Pageant has never run, or was ended while it wrote: the host has the agent that it would have without the line.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\r\n")]
    public async Task Without_its_file_or_a_line_in_it_Pageant_changes_nothing(string? content)
    {
        FakeMachine machine = MakePageantMachine("Include pageant.conf|ForwardAgent yes");
        if (content is not null)
        {
            machine.Write(PageantFile, content);
        }

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Contains((PageantFile, true), machine.Opened);
        Assert.Equal("default /run/default", Describe(host.ShellOptions.ForwardAgent));
        Assert.Empty(host.NotApplied);
    }

    // Pageant writes in the code page of Windows, where the last letter of this name is one byte.
    [Fact]
    public async Task A_line_of_Pageant_that_is_not_UTF_8_is_named_by_its_file_and_number()
    {
        FakeMachine machine = MakePageantMachine("Include pageant.conf");
        machine.Write(PageantFile, Encoding.Latin1.GetBytes("IdentityAgent \"//./pipe/pageant.Ren\u00E9.aa\"\r\n"));

        SshConfigurationException error = await machine.StopAsync();

        Assert.StartsWith($"{PageantFile} line 1: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("UTF-8", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_that_no_variable_names_is_none_and_is_reported_once()
    {
        SshResolvedHost own = await MakeAgentMachine(false, "ForwardAgent yes|IdentityAgent $UNSET").ResolveAsync();
        SshResolvedHost forwarded = await MakeAgentMachine(false, "ForwardAgent $EMPTY").ResolveAsync();

        Assert.Null(own.ShellOptions.ForwardAgent);
        Assert.Equal(["web IdentityAgent $UNSET"], ShowLines(own.NotApplied));
        Assert.Null(forwarded.ShellOptions.ForwardAgent);
        Assert.Equal(["web ForwardAgent $EMPTY"], ShowLines(forwarded.NotApplied));
        Assert.Contains("EMPTY", forwarded.NotApplied[0].Reason, StringComparison.Ordinal);
    }

    // Only the path of a socket can be too long.
    [Fact]
    public async Task A_path_that_no_socket_has_is_refused_with_its_line()
    {
        SshConfigurationException error = await new FakeMachine($"\nForwardAgent /{new string('x', 1_000)}").StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<ArgumentException>(error.InnerException);
    }

    // OpenSSH's server hangs up behind the sixth login that it refuses, and one of the six is the first, which only asks for the
    // methods.
    [Fact(Timeout = Limit)]
    public async Task The_key_that_a_file_names_is_offered_before_the_others_of_an_agent()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        SshPrivateKey named = PeerKeys.EcdsaP521Host;
        var keys = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            OtherKeys =
            [
                PeerKeys.Ed25519Host,
                PeerKeys.OtherEd25519Host,
                PeerKeys.EcdsaP256Host,
                PeerKeys.EcdsaP384Host,
                named,
                PeerKeys.RsaUser,
            ],
        };
        string path = _folder.PathOf("a");
        await using var agent = new ListeningAgent(path, keys);
        int refused = 0;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [named.PublicKey],
                Methods = ["publickey"],
                Outgoing = payload =>
                {
                    if (payload.Span[0] == SshMessage.UserAuthFailure && ++refused == 6)
                    {
                        throw new IOException("Too many authentication failures");
                    }

                    return [payload];
                },
            }
        );
        _folder.Write("User user\nIdentityAgent $AGENT\nIdentityFile ~/named\n", ".ssh", "config");
        _folder.Write($"{named.PublicKey}\n", "named.pub");
        SshResolvedHost host = await _folder
            .MakeResolver(AcceptOnceAsync, variable: name => name == "AGENT" ? path : null)
            .ResolveAsync("web", Token);
        host.Options.Route = peer.Route;

        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);

        Assert.InRange(refused, 0, 1);
    }

    [Fact(Timeout = Limit)]
    public async Task The_application_is_asked_for_a_new_password_when_the_old_one_has_expired()
    {
        List<string> asked = [];
        var machine = new FakeMachine("PreferredAuthentications password\n");
        var resolver = new SshHostResolver(new SshConfiguration { Machine = machine.Machine })
        {
            AskPassword = PasswordAsync,
            ChangePassword = (request, _) =>
            {
                asked.Add(request.Prompt);
                return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("better"));
            },
        };
        SshConnectionOptions options = (await resolver.ResolveAsync("web", Token)).Options;
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            options.Authentication,
            message =>
                message.ToString() switch
                {
                    "none" => [LoginWire.Failure("password")],
                    "password password" => [LoginWire.PasswordChange("It has expired.")],
                    _ => [LoginWire.Success],
                }
        );

        Assert.Equal("password", method);
        Assert.Equal(["none", "password password", "password password > better"], login.Heard);
        Assert.Equal(["It has expired."], asked);
    }

    [Fact(Timeout = Limit)]
    public async Task The_login_uses_the_key_files_and_asks_for_their_passphrases()
    {
        List<string> asked = [];
        string key = _folder.Write(OpenSshKeyFileTests.Aes256Ctr, "locked");

        await LogInWithLockedKeyAsync("", asked);

        Assert.Equal([$"{Path.GetFullPath(key)} 1"], asked);
    }

    [Fact(Timeout = Limit)]
    public async Task In_batch_mode_nobody_is_asked_for_a_passphrase()
    {
        List<string> asked = [];
        _folder.Write(OpenSshKeyFileTests.Aes256Ctr, "locked");

        // Nobody is asked about the key of the new host either, so the file has to accept it.
        const string Lines = "BatchMode yes\nStrictHostKeyChecking accept-new\n";
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LogInWithLockedKeyAsync(Lines, asked));

        Assert.Empty(asked);
    }

    private static SshHostResolver MakeAsking(FakeMachine machine) =>
        new(new SshConfiguration { Machine = machine.Machine })
        {
            AskPassword = PasswordAsync,
            AnswerPrompts = static (_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(null),
        };

    // The lines are parted by `|`, for the name of a test shows them.
    private static FakeMachine MakeAgentMachine(bool isWindows, string lines)
    {
        var machine = new FakeMachine();
        machine.Machine = machine.Machine with { IsWindows = isWindows };
        machine.Write(machine.Machine.UserFile!, lines.Replace('|', '\n'));
        machine.Variables["SSH_AUTH_SOCK"] = "/run/default";
        machine.Variables["AGENT"] = "/run/other";
        machine.Variables["PIPE"] = @"\\.\pipe\b";
        machine.Variables["EMPTY"] = "";
        return machine;
    }

    // A machine of Windows, whose user's file has these lines.
    private static FakeMachine MakePageantMachine(string lines)
    {
        FakeMachine machine = MakeAgentMachine(true, "");
        machine.Machine = machine.Machine with { Home = @"C:\Users\alice" };
        machine.Write(machine.Machine.UserFile!, lines.Replace('|', '\n'));
        return machine;
    }

    private static string Describe(IReadOnlyList<SshAuthenticationMethod> methods) =>
        string.Join(
            ", ",
            methods.Select(static method =>
                method switch
                {
                    SshAgentAuthentication { OnlyKeys: { } keys } =>
                        $"agent with {string.Join(' ', keys.Select(static key => LoginKeys.NameOf(key.Blob.Span)))}",
                    SshAgentAuthentication => "agent",
                    SshPublicKeyAuthentication => "files",
                    SshKeyboardInteractiveAuthentication answers => $"answers {answers.MaxAttempts}",
                    SshPasswordAuthentication password => $"password {password.MaxAttempts}",
                    _ => method.Name,
                }
            )
        );

    private static string Describe(SshAgentConnector? agent) =>
        agent switch
        {
            null => "none",
            SshAgentPipeConnector pipe => $"pipe {pipe.Name}",
            SshAgentSocketConnector socket => $"socket {socket.Path}",
            SshAgentEnvironmentConnector variable => $"default {Assert.IsType<SshAgentSocketConnector>(variable.Choose()).Path}",
            _ => agent.GetType().Name,
        };

    // Logs in with the encrypted key in the file `locked`, and out again.
    private async Task LogInWithLockedKeyAsync(string lines, List<string> asked)
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { UserKeys = [SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public)] }
        );
        _folder.Write($"{NoAgent}User user\nIdentityFile ~/locked\n{lines}", ".ssh", "config");
        var resolver = new SshHostResolver(new SshConfiguration { Machine = _folder.Machine })
        {
            ConfirmHostKey = AcceptOnceAsync,
            AskPassphrase = (request, _) =>
            {
                asked.Add($"{Path.GetFullPath(request.Path)} {request.Attempt}");
                return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
            },
        };
        SshResolvedHost host = await resolver.ResolveAsync("web", Token);
        host.Options.Route = peer.Route;
        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);
    }
}

// An agent of a test behind a Unix socket, for a host whose files name the path of one. It serves until it is disposed of, and
// its clients go with it: on Windows a Unix socket may miss that the other side has closed.
internal sealed class ListeningAgent : IAsyncDisposable
{
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly CancellationTokenSource _over = new();
    private readonly SshAgentConnector _agent;
    private readonly Task _serving;

    public ListeningAgent(string path, SshAgentConnector agent)
    {
        _agent = agent;
        _listener.Bind(new UnixDomainSocketEndPoint(path));
        _listener.Listen(4);
        _serving = ServeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Dispose();
        await _over.CancelAsync();
        await _serving;
        _over.Dispose();
    }

    // The length of a message and the message, null at the end of the stream.
    private static async Task<byte[]?> ReadAsync(Stream stream)
    {
        byte[] length = new byte[4];
        if (await stream.ReadAtLeastAsync(length, length.Length, throwOnEndOfStream: false) < length.Length)
        {
            return null;
        }

        byte[] message = new byte[length.Length + BinaryPrimitives.ReadInt32BigEndian(length)];
        length.CopyTo(message, 0);
        await stream.ReadExactlyAsync(message.AsMemory(length.Length));
        return message;
    }

    private async Task ServeAsync()
    {
        List<Task> clients = [];
        while (true)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptAsync();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // The test is over.
                break;
            }

            clients.Add(ServeAsync(client));
        }

        await Task.WhenAll(clients);
    }

    // Hands each request on to the agent, and its answer back, until one of the two hangs up.
    private async Task ServeAsync(Socket socket)
    {
        await using var client = new NetworkStream(socket, ownsSocket: true);
        await using CancellationTokenRegistration end = _over.Token.Register(socket.Dispose);
        await using Stream agent = await _agent.ConnectAsync();
        try
        {
            while (await ReadAsync(client) is { } request)
            {
                await agent.WriteAsync(request);
                if (await ReadAsync(agent) is not { } answer)
                {
                    break;
                }

                await client.WriteAsync(answer);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The client hung up in the middle of it, or the test is over.
        }
    }
}
