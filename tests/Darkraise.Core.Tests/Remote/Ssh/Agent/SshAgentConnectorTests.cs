using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Principal;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// How an agent is found and reached. Every pipe and socket here is the test's own, with a name nobody else has, so the agent
// of the user who runs the tests is never asked.
public sealed class SshAgentConnectorTests : IDisposable
{
    private const int Limit = 60_000;
    private const string NoSockets = "This system has no Unix sockets.";

    // The path of a socket has room for about a hundred bytes, so the names are short.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dr-agent-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string SocketPath => Path.Combine(_folder.FullName, "s");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData(true, null, "pipe openssh-ssh-agent")]
    [InlineData(true, "", "pipe openssh-ssh-agent")]
    [InlineData(true, @"\\.\pipe\my-agent", "pipe my-agent")]
    [InlineData(true, @"\\.\PIPE\my-agent", "pipe my-agent")]
    [InlineData(true, "//./pipe/my-agent", "pipe my-agent")]
    [InlineData(true, "my-agent", "socket my-agent")]
    [InlineData(true, @"C:\Users\me\agent.sock", @"socket C:\Users\me\agent.sock")]
    [InlineData(true, @"\\server\pipe\my-agent", @"socket \\server\pipe\my-agent")]
    [InlineData(false, "/tmp/ssh-x/agent.1", "socket /tmp/ssh-x/agent.1")]
    [InlineData(false, "//./pipe/my-agent", "socket //./pipe/my-agent")]
    public void The_variable_names_a_pipe_on_Windows_and_a_socket_everywhere(bool isWindows, string? value, string expected)
    {
        SshAgentConnector chosen = new SshAgentEnvironmentConnector(() => value, isWindows).Choose();

        string described = chosen switch
        {
            SshAgentPipeConnector pipe => $"pipe {pipe.Name}",
            SshAgentSocketConnector socket => $"socket {socket.Path}",
            _ => chosen.GetType().Name,
        };
        Assert.Equal(expected, described);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Without_the_variable_there_is_no_agent_outside_Windows(string? value)
    {
        var connector = new SshAgentEnvironmentConnector(() => value, isWindows: false);

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            SshAgentClient.ConnectAsync(connector, cancellationToken: Token)
        );

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Contains("SSH_AUTH_SOCK", error.Message, StringComparison.Ordinal);
        Assert.False(Assert.IsType<RemoteConnectionException>(error.InnerException).IsTransient);
    }

    [Fact(Timeout = Limit)]
    public async Task The_variable_is_read_at_each_connect()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NoSockets);
        string? value = null;
        var connector = new SshAgentEnvironmentConnector(() => value, isWindows: false);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => connector.ConnectAsync(Token));

        using Socket listener = Listen(SocketPath);
        value = SocketPath;
        await using Stream stream = await connector.ConnectAsync(Token);

        Assert.True(stream.CanRead && stream.CanWrite);
    }

    [Fact]
    public void The_default_agent_is_the_one_of_the_variable()
    {
        Assert.IsType<SshAgentEnvironmentConnector>(SshAgentConnector.Default);
        Assert.Equal("SSH_AUTH_SOCK", SshAgentEnvironmentConnector.Variable);
    }

    [Theory]
    [InlineData("my-agent")]
    [InlineData(@"\\.\pipe\my-agent")]
    [InlineData("//./pipe/my-agent")]
    public void A_pipe_is_named_with_or_without_the_path_in_front(string name) =>
        Assert.Equal("my-agent", Assert.IsType<SshAgentPipeConnector>(SshAgentConnector.NamedPipe(name)).Name);

    [Fact]
    public void A_connector_refuses_a_name_that_names_nothing()
    {
        Assert.Throws<ArgumentNullException>(() => SshAgentConnector.UnixSocket(null!));
        Assert.Throws<ArgumentNullException>(() => SshAgentConnector.NamedPipe(null!));
        Assert.Throws<ArgumentException>(() => SshAgentConnector.UnixSocket(""));
        Assert.Throws<ArgumentException>(() => SshAgentConnector.NamedPipe(""));
        Assert.Throws<ArgumentException>(() => SshAgentConnector.NamedPipe(@"\\.\pipe\"));
        Assert.ThrowsAny<ArgumentException>(() => SshAgentConnector.UnixSocket("/" + new string('x', 1_000)));
    }

    // .NET makes a path of the name, and Windows takes a step up out of the folder of the pipes: `..\..\UNC\host\x` would be a
    // file of another computer, where Windows would log on.
    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData(@"..\..\UNC\host\x")]
    [InlineData("../../UNC/host/x")]
    [InlineData(@"a\..\..\..\UNC\host\x")]
    [InlineData("a/../b")]
    [InlineData(@"a\.\b")]
    [InlineData(@"a\..")]
    [InlineData("a/.")]
    public async Task A_pipe_whose_name_leads_elsewhere_is_refused(string name)
    {
        foreach (string prefix in new[] { "", @"\\.\pipe\", "//./pipe/" })
        {
            ArgumentException error = Assert.Throws<ArgumentException>(() => SshAgentConnector.NamedPipe(prefix + name));
            Assert.Equal("name", error.ParamName);
        }

        // The variable is read at the connect, so that is where it is refused.
        var connector = new SshAgentEnvironmentConnector(() => "//./pipe/" + name, isWindows: true);
        SshAgentException refused = await Assert.ThrowsAsync<SshAgentException>(() =>
            SshAgentClient.ConnectAsync(connector, cancellationToken: Token)
        );
        Assert.Equal(SshAgentError.Unavailable, refused.Reason);
        Assert.IsType<ArgumentException>(refused.InnerException);
    }

    [Theory]
    [InlineData("a..b")]
    [InlineData("..a")]
    [InlineData("pageant.me.0123")]
    [InlineData(@"folder\agent")]
    [InlineData(@"...\agent")]
    public void A_name_that_only_holds_dots_is_let_in(string name)
    {
        foreach (string prefix in new[] { "", @"\\.\pipe\", "//./pipe/" })
        {
            Assert.Equal(name, Assert.IsType<SshAgentPipeConnector>(SshAgentConnector.NamedPipe(prefix + name)).Name);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task An_agent_answers_over_a_named_pipe()
    {
        string name = NewPipeName();
        await using NamedPipeServerStream server = ListenOnPipe(name);

        await ListAndSignAsync(
            SshAgentConnector.NamedPipe(name),
            async () =>
            {
                await server.WaitForConnectionAsync(Token);
                return server;
            }
        );
    }

    // What the comment of NamedPipe warns of: the socket stands where any user may make one.
    [Fact(Timeout = Limit)]
    public async Task A_named_pipe_is_elsewhere_a_socket_in_the_folder_for_temporary_files()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has named pipes.");
        string name = NewPipeName();
        string path = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name);
        using Socket listener = Listen(path);
        try
        {
            await ListAndSignAsync(
                SshAgentConnector.NamedPipe(name),
                async () => new NetworkStream(await listener.AcceptAsync(Token), ownsSocket: true)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task An_agent_answers_over_a_Unix_socket()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NoSockets);
        using Socket listener = Listen(SocketPath);

        await ListAndSignAsync(
            SshAgentConnector.UnixSocket(SocketPath),
            async () => new NetworkStream(await listener.AcceptAsync(Token), ownsSocket: true)
        );
    }

    // This is what every Windows host without the agent service has, so it must not be waited for without end.
    [Fact(Timeout = Limit)]
    public async Task A_pipe_that_does_not_exist_is_given_up_soon()
    {
        string name = NewPipeName();
        long started = Stopwatch.GetTimestamp();

        // The name may come from the variable, and so from anywhere.
        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            SshAgentClient.ConnectAsync(SshAgentConnector.NamedPipe(name + "\e[2J"), cancellationToken: Token)
        );

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Contains(name + @"\u001B[2J", error.Message, StringComparison.Ordinal);
        Assert.Contains("250 ms", error.Message, StringComparison.Ordinal);
        RemoteConnectionException cause = Assert.IsType<RemoteConnectionException>(error.InnerException);
        Assert.True(cause.IsTransient);
        Assert.IsType<TimeoutException>(cause.InnerException);
        TimeSpan took = Stopwatch.GetElapsedTime(started);
        Assert.True(took < TimeSpan.FromSeconds(20), $"took {took}");
    }

    [Fact]
    public async Task A_socket_nobody_listens_on_is_no_agent()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NoSockets);

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            SshAgentClient.ConnectAsync(SshAgentConnector.UnixSocket(SocketPath), cancellationToken: Token)
        );

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Contains(RemoteText.Escape(SocketPath), error.Message, StringComparison.Ordinal);
        RemoteConnectionException cause = Assert.IsType<RemoteConnectionException>(error.InnerException);
        Assert.True(cause.IsTransient);
        Assert.IsType<SocketException>(cause.InnerException);
    }

    // The user chose the agent of the variable. When it is gone, the keys of another one are no answer.
    [Fact(Timeout = Limit)]
    public async Task No_other_agent_is_asked_when_the_one_of_the_variable_is_gone()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NoSockets);
        foreach (bool isWindows in new[] { true, false })
        {
            var connector = new SshAgentEnvironmentConnector(() => SocketPath, isWindows);

            RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                connector.ConnectAsync(Token)
            );

            Assert.Contains(RemoteText.Escape(SocketPath), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_cancelled_connect_is_no_failure_of_the_agent()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NoSockets);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        SshAgentConnector[] connectors =
        [
            SshAgentConnector.NamedPipe(NewPipeName()),
            SshAgentConnector.UnixSocket(SocketPath),
            new SshAgentEnvironmentConnector(() => SocketPath, isWindows: false),
        ];
        foreach (SshAgentConnector connector in connectors)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connector.ConnectAsync(cancel.Token));
        }
    }

    // The name of the agent's pipe is free on every Windows host where the service is off, and .NET's shorter constructors
    // would let whoever took it act as the user.
    [Fact(Timeout = Limit)]
    public async Task Who_made_the_pipe_can_name_the_user_and_not_act_as_one()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows has levels of impersonation.");
            return;
        }

        string name = NewPipeName();
        await using NamedPipeServerStream server = ListenOnPipe(name);
        Task<TokenImpersonationLevel> level = ReadLevelAsync(server);
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(
            SshAgentConnector.NamedPipe(name),
            cancellationToken: Token
        );
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(Token);

        Assert.Equal(TokenImpersonationLevel.Identification, await level);
        Assert.Empty(await list);
    }

    [SupportedOSPlatform("windows")]
    private static async Task<TokenImpersonationLevel> ReadLevelAsync(NamedPipeServerStream server)
    {
        // Loads what the delegate below needs, because a thread that wears the client's token can open no file.
        using (WindowsIdentity own = WindowsIdentity.GetCurrent())
        {
            Assert.Equal(TokenImpersonationLevel.None, own.ImpersonationLevel);
        }

        // Windows lets a server look at its client once it has read from it.
        await server.WaitForConnectionAsync(Token);
        await server.ReadExactlyAsync(new byte[5], Token);
        TokenImpersonationLevel? level = null;
        server.RunAsClient(() =>
        {
            using WindowsIdentity? client = WindowsIdentity.GetCurrent(true);
            level = client?.ImpersonationLevel;
        });
        await server.WriteAsync(Message([12, 0, 0, 0, 0]), Token);
        return Assert.NotNull(level);
    }

    private static async Task ListAndSignAsync(SshAgentConnector connector, Func<Task<Stream>> accept)
    {
        Task serving = ServeAsync(accept);
        await using (SshAgentClient client = await SshAgentClient.ConnectAsync(connector, cancellationToken: Token))
        {
            IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);
            Assert.Equal(4, identities.Count);
            byte[] signature = await client.SignAsync(identities[Rsa], SshSignatureAlgorithm.RsaSha512, DataToSign, Token);
            Assert.Equal(Signature(Rsa, 4), signature);
        }

        await serving;
    }

    // Answers one client as the recorded agent did, until it hangs up.
    private static async Task ServeAsync(Func<Task<Stream>> accept)
    {
        await using Stream stream = await accept();
        byte[] length = new byte[4];
        while (await stream.ReadAtLeastAsync(length, length.Length, throwOnEndOfStream: false, Token) == length.Length)
        {
            byte[] request = new byte[BinaryPrimitives.ReadInt32BigEndian(length)];
            await stream.ReadExactlyAsync(request, Token);
            await stream.WriteAsync(Message(Answer(request)), Token);
        }
    }

    private static string NewPipeName() => $"dr-agent-{Guid.NewGuid().ToString("N")[..16]}";

    private static NamedPipeServerStream ListenOnPipe(string name) =>
        new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private static Socket Listen(string path)
    {
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(1);
        return listener;
    }
}
