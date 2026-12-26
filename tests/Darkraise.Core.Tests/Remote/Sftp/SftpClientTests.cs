using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;

namespace Darkraise.Tests.Remote.Sftp;

// An SFTP client from its opening to its end, and what it refuses before it asks the server.
public sealed class SftpClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each client is a channel of its own: closing one touches neither the other nor the connection, whose end is theirs.
    [Fact(Timeout = 30_000)]
    public async Task Clients_open_on_a_connection_and_leave_it_open()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/notes", "hello"u8);
        await using var server = new SshServerPeer(
            new SshServerPeerOptions { Program = session => SftpServerPeer.ServeAsync(session, files) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(server);
        SftpClient first = await SftpClient.OpenAsync(connection, Token);
        await using SftpClient second = await SftpClient.OpenAsync(connection, Token);
        Assert.Equal("/home/user", await first.GetRealPathAsync(".", Token));

        await first.DisposeAsync();
        await first.Completion.WaitAsync(Token);
        Assert.Equal(5L, (await second.GetAttributesAsync("notes", cancellationToken: Token)).Length);
        Assert.False(connection.Closed.IsCompleted);

        await connection.DisposeAsync();
        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            second.GetRealPathAsync(".", Token)
        );
        Assert.False(ended.IsTransient);
        Assert.Same(ended, await Record.ExceptionAsync(() => second.Completion.WaitAsync(Token)));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_host_without_SFTP_refuses_the_client_alone()
    {
        await using var server = new SshServerPeer(new SshServerPeerOptions { Refuses = static type => type == "subsystem" });
        await using SshConnection connection = await SshFace.ConnectAsync(server);
        SshChannelException refused = await Assert.ThrowsAsync<SshChannelException>(() =>
            SftpClient.OpenAsync(connection, Token)
        );
        Assert.Equal(SshChannelError.RequestRefused, refused.Reason);
        Assert.Equal(0, (await connection.RunCommandAsync("id", cancellationToken: Token)).Exit.ExitCode);

        ArgumentNullException missing = await Assert.ThrowsAsync<ArgumentNullException>(() => SftpClient.OpenAsync(null!, Token));
        Assert.Equal("connection", missing.ParamName);
    }

    // A listing that goes wrong must not take the shells down.
    [Fact(Timeout = 30_000)]
    public async Task A_breach_of_SFTP_ends_its_client_and_leaves_the_connection()
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request.Type == SftpMessageType.Stat ? new SftpPeerAnswer(SftpPeerMessages.Handle(request.Id, "h"u8)) : null,
        };
        await using var server = new SshServerPeer(
            new SshServerPeerOptions { Program = session => SftpServerPeer.ServeAsync(session, files, options) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(server);
        await using SftpClient broken = await SftpClient.OpenAsync(connection, Token);
        await using SftpClient beside = await SftpClient.OpenAsync(connection, Token);
        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            broken.GetAttributesAsync(".", cancellationToken: Token)
        );
        Assert.Same(breach, await Record.ExceptionAsync(() => broken.Completion.WaitAsync(Token)));

        Assert.Equal("/home/user", await beside.GetRealPathAsync(".", Token));
        await using SftpClient next = await SftpClient.OpenAsync(connection, Token);
        Assert.Equal("/home/user", await next.GetRealPathAsync(".", Token));
        Assert.False(connection.Closed.IsCompleted);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(SftpExtensions.None)]
    [InlineData(SftpExtensions.StatVfs | SftpExtensions.CopyData)]
    public async Task A_client_knows_what_its_server_announced(SftpExtensions announced)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(
            new SftpPeerFiles(),
            new SftpServerPeerOptions { Extensions = announced }
        );
        Assert.Equal(announced, pair.Client.Extensions);
        Assert.False(pair.Client.Completion.IsCompleted);
    }

    // Disposing waits for nobody, so the server here never answers.
    [Fact(Timeout = 30_000)]
    public async Task Disposing_the_client_ends_what_waits_and_what_comes_later()
    {
        await using SftpPair pair = await SftpPair.OpenAsync(
            new SftpPeerFiles(),
            new SftpServerPeerOptions { Script = static request => SftpFace.IsOpening(request) ? null : new SftpPeerAnswer() }
        );
        SftpClient client = pair.Client;
        (string Member, Task Call)[] waiting = [.. SftpFace.Members.Select(row => (row.Member, row.Call(client, "x")))];
        Assert.Empty(waiting.Where(row => row.Call.IsCompleted).Select(row => row.Member));

        await client.DisposeAsync();
        await client.Completion.WaitAsync(Token);
        await client.DisposeAsync();
        List<string> wrong = [];
        foreach ((string member, Task call) in waiting)
        {
            Expect(wrong, $"{member}, waiting", await Record.ExceptionAsync(() => call.WaitAsync(Token)));
        }

        foreach ((string member, _, Func<SftpClient, string, Task> call) in SftpFace.Members)
        {
            Expect(wrong, $"{member}, later", await Record.ExceptionAsync(() => call(client, "x").WaitAsync(Token)));
        }

        Assert.Empty(wrong);

        static void Expect(List<string> wrong, string what, Exception? thrown)
        {
            if (thrown is not ObjectDisposedException)
            {
                wrong.Add($"{what}: {thrown?.ToString() ?? "nothing"}");
            }
        }
    }

    // By the connection, whose cause everybody gets, or by the server's program, after which a new client may well open.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_end_of_the_session_is_thrown_by_what_waits_and_by_what_comes_later(bool hasCause)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(
            new SftpPeerFiles(),
            new SftpServerPeerOptions { Script = static request => SftpFace.IsOpening(request) ? null : new SftpPeerAnswer() }
        );
        SftpClient client = pair.Client;
        (string Member, Task Call)[] waiting = [.. SftpFace.Members.Select(row => (row.Member, row.Call(client, "x")))];
        RemoteConnectionException? cause = hasCause
            ? new RemoteConnectionException("The cable was cut.", isTransient: false)
            : null;
        pair.Peer.End(cause);

        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            client.Completion.WaitAsync(Token)
        );
        Assert.Equal(!hasCause, ended.IsTransient);
        if (hasCause)
        {
            Assert.Same(cause, ended);
        }

        List<string> wrong = [];
        foreach ((string member, Task call) in waiting)
        {
            Expect(wrong, $"{member}, waiting", ended, await Record.ExceptionAsync(() => call.WaitAsync(Token)));
        }

        foreach ((string member, _, Func<SftpClient, string, Task> call) in SftpFace.Members)
        {
            Expect(wrong, $"{member}, later", ended, await Record.ExceptionAsync(() => call(client, "x").WaitAsync(Token)));
        }

        Assert.Empty(wrong);
        await client.DisposeAsync();
        Assert.Same(ended, await Record.ExceptionAsync(() => client.Completion));

        static void Expect(List<string> wrong, string what, Exception ended, Exception? thrown)
        {
            if (!ReferenceEquals(thrown, ended))
            {
                wrong.Add($"{what}: {thrown?.ToString() ?? "nothing"}");
            }
        }
    }

    // The request has left, and the server carries it out. Its answer is read past, and the client goes on.
    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_call_ends_at_once_and_leaves_the_client_as_it_was()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        files.AddFile("/home/user/b", "b"u8);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Remove ? new SftpPeerAnswer(request.Serve()) { After = held.Task } : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<bool> deleted = pair.Client.DeleteFileAsync("a", cancelling.Token);
        Assert.False(deleted.IsCompleted);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deleted);
        Assert.False(pair.Client.Completion.IsCompleted);

        held.SetResult();
        Assert.Equal(["b"], await pair.Client.NamesAsync("."));
        // The server does what it is asked in order, so the CLOSE of that listing lies behind it when it answers this.
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));

        // One that is cancelled beforehand asks for nothing.
        int before = pair.Peer.Requests.Count;
        List<string> wrong = [];
        foreach ((string member, _, Func<SftpClient, string, Task> call) in SftpFace.MembersWith(cancelling.Token))
        {
            Exception? thrown = await Record.ExceptionAsync(() => call(pair.Client, "b"));
            if (thrown is not OperationCanceledException)
            {
                wrong.Add($"{member}: {thrown?.ToString() ?? "nothing"}");
            }
        }

        Assert.Empty(wrong);
        Assert.Equal(before, pair.Peer.Requests.Count);
    }

    // OpenSSH's server ends the session for a NUL and for a message that is too long, and an unpaired surrogate other than those
    // that stand for a byte would reach it as another name.
    [Fact(Timeout = 30_000)]
    public async Task What_no_request_can_carry_is_refused_before_anything_is_sent()
    {
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        (string Text, string Name)[] texts =
        [
            ("nothing", ""),
            ("NUL", "a\0b"),
            ("NUL at its end", "a\0"),
            ("half a character", "a\uD83D"),
            ("the other half", "\uDC7Fa"),
            ("one behind the bytes", "a\uDD00b"),
            ("too much", new string('a', RemoteLimits.Default.MaxSftpMessageLength)),
        ];
        List<string> wrong = [];
        foreach ((string member, string parameter, Func<SftpClient, string, Task> call) in SftpFace.Members)
        {
            foreach ((string text, string name) in texts)
            {
                Exception? thrown = await Record.ExceptionAsync(() => call(pair.Client, name));
                if (
                    thrown is not ArgumentException refused
                    || refused is ArgumentNullException
                    || (name.Length < 10 && refused.ParamName != parameter)
                )
                {
                    wrong.Add($"{member}, {text}: {thrown?.ToString() ?? "nothing"}");
                }
            }

            // The one name that may be left out.
            if (parameter != "userName")
            {
                Exception? thrown = await Record.ExceptionAsync(() => call(pair.Client, null!));
                if ((thrown as ArgumentNullException)?.ParamName != parameter)
                {
                    wrong.Add($"{member}, null: {thrown?.ToString() ?? "nothing"}");
                }
            }
        }

        Assert.Empty(wrong);
        await Assert.ThrowsAsync<ArgumentException>(() => pair.Client.TryGetHomeDirectoryAsync("user/..", Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => pair.Client.TryGetOwnerNamesAsync(null!, [], Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => pair.Client.TryGetOwnerNamesAsync([], null!, Token));
        // A listing says so when it is asked for, and not only when it is read.
        Assert.Throws<ArgumentException>(() => pair.Client.EnumerateAsync("", Token));
        Assert.Empty(pair.Asked);
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
    }
}

// A client and the scripted server it is on.
internal sealed class SftpPair : IAsyncDisposable
{
    private readonly int _opening;

    private SftpPair(SftpClient client, SftpServerPeer peer)
    {
        Client = client;
        Peer = peer;
        _opening = peer.Requests.Count;
    }

    public SftpClient Client { get; }

    public SftpServerPeer Peer { get; }

    // What the client has asked for since it was opened, each request with its paths or its user.
    public string[] Asked => [.. Peer.Requests.Skip(_opening).Select(Describe)];

    public static async Task<SftpPair> OpenAsync(
        SftpPeerFiles files,
        SftpServerPeerOptions? options = null,
        SftpSessionSettings? settings = null
    )
    {
        (SftpClient client, SftpServerPeer peer) = await SftpServerPeer.ConnectAsync(files, options, settings);
        return new SftpPair(client, peer);
    }

    public ValueTask DisposeAsync() => Client.DisposeAsync();

    private static string Describe(SftpPeerRequest request)
    {
        string name = request.Extension ?? request.Type.ToString();
        string? user = request.UserName.Length == 0 ? null : request.UserName;
        return string.Join(' ', new[] { name, request.Path, request.NewPath, user }.Where(static part => part is not null));
    }
}

// What the tests of the client share.
internal static class SftpFace
{
    // The second path of the members that take two.
    public const string Other = "/home/user/other";

    public static SftpExtensions AllExtensions { get; } = new SftpServerPeerOptions().Extensions;

    // Each browsing member that takes a path or a name, and what the parameter is called.
    public static IReadOnlyList<(string Member, string Parameter, Func<SftpClient, string, Task> Call)> Members =>
        MembersWith(TestContext.Current.CancellationToken);

    public static IReadOnlyList<(string Member, string Parameter, Func<SftpClient, string, Task> Call)> MembersWith(
        CancellationToken token
    )
    {
        DateTimeOffset time = DateTimeOffset.UnixEpoch.AddDays(1);
        return
        [
            ("Enumerate", "path", (client, path) => client.NamesAsync(path, token)),
            ("GetRealPath", "path", (client, path) => client.GetRealPathAsync(path, token)),
            ("GetAttributes", "path", (client, path) => client.GetAttributesAsync(path, true, token)),
            ("GetAttributes, no links", "path", (client, path) => client.GetAttributesAsync(path, false, token)),
            ("TryGetAttributes", "path", (client, path) => client.TryGetAttributesAsync(path, true, token)),
            ("CreateDirectory", "path", (client, path) => client.CreateDirectoryAsync(path, null, token)),
            ("CreateDirectory, bits", "path", (client, path) => client.CreateDirectoryAsync(path, UnixFileMode.UserRead, token)),
            ("DeleteFile", "path", (client, path) => client.DeleteFileAsync(path, token)),
            ("DeleteDirectory", "path", (client, path) => client.DeleteDirectoryAsync(path, token)),
            ("Rename, old", "path", (client, path) => client.RenameAsync(path, Other, false, token)),
            ("Rename, new", "newPath", (client, path) => client.RenameAsync(Other, path, false, token)),
            ("Rename over, old", "path", (client, path) => client.RenameAsync(path, Other, true, token)),
            ("Rename over, new", "newPath", (client, path) => client.RenameAsync(Other, path, true, token)),
            ("CreateHardLink, new", "path", (client, path) => client.CreateHardLinkAsync(path, Other, token)),
            ("CreateHardLink, old", "existingPath", (client, path) => client.CreateHardLinkAsync(Other, path, token)),
            ("CreateSymbolicLink, link", "path", (client, path) => client.CreateSymbolicLinkAsync(path, Other, token)),
            ("CreateSymbolicLink, target", "target", (client, path) => client.CreateSymbolicLinkAsync(Other, path, token)),
            ("ReadSymbolicLink", "path", (client, path) => client.ReadSymbolicLinkAsync(path, token)),
            ("SetPermissions", "path", (client, path) => client.SetPermissionsAsync(path, UnixFileMode.UserRead, true, token)),
            ("SetOwner", "path", (client, path) => client.SetOwnerAsync(path, 1, 2, true, token)),
            ("SetTimes", "path", (client, path) => client.SetTimesAsync(path, time, time, true, token)),
            ("SetTimes, no links", "path", (client, path) => client.SetTimesAsync(path, time, time, false, token)),
            ("TryGetVolume", "path", (client, path) => client.TryGetVolumeAsync(path, token)),
            ("TryGetHomeDirectory", "userName", (client, name) => client.TryGetHomeDirectoryAsync(name, token)),
        ];
    }

    // The two requests that open a session, which a script lets pass.
    public static bool IsOpening(SftpPeerRequest request) =>
        request.Type == SftpMessageType.Init || request.Extension == "limits@openssh.com";

    // Every extension but these.
    public static SftpServerPeerOptions Without(
        SftpExtensions missing,
        SftpServerHabits habits = SftpServerHabits.None,
        Func<SftpPeerRequest, SftpPeerAnswer?>? script = null
    ) =>
        new()
        {
            Extensions = AllExtensions & ~missing,
            Habits = habits,
            Script = script,
        };

    public static SftpSessionSettings Settings(
        ISimpleLogger? logger = null,
        RemoteLimits? limits = null,
        string identification = "SSH-2.0-OpenSSH_10.6"
    ) => new(new RemoteEndpoint("peer.test", 22), identification, limits ?? RemoteLimits.Default, logger, TimeProvider.System);

    // The server's answer with this code in place of doing what it was asked.
    public static SftpPeerAnswer Refuse(this SftpPeerRequest request, SftpError code, string? message = null) =>
        new(SftpPeerMessages.Status(request.Id, code, message));

    // A NAME with these.
    public static SftpPeerAnswer Names(this SftpPeerRequest request, params string[] names) =>
        new(SftpPeerMessages.Names(request.Id, [.. names.Select(static name => new SftpPeerName(name))]));

    // Something of this type under the path: a link leads nowhere.
    public static void Add(this SftpPeerFiles files, string path, SftpFileType type)
    {
        switch (type)
        {
            case SftpFileType.Directory:
                files.AddDirectory(path);
                break;
            case SftpFileType.SymbolicLink:
                files.AddLink(path, "nowhere");
                break;
            default:
                files.AddFile(path, "old"u8);
                break;
        }
    }

    public static Task<string[]> NamesAsync(this SftpClient client, string path) =>
        client.NamesAsync(path, TestContext.Current.CancellationToken);

    public static async Task<string[]> NamesAsync(this SftpClient client, string path, CancellationToken token)
    {
        List<string> names = [];
        await foreach (SftpEntry entry in client.EnumerateAsync(path, token))
        {
            names.Add(entry.Name);
        }

        return [.. names];
    }
}
