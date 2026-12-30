using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh;
using Darkraise.Tests.Remote.Ssh.Agent;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote;

// The samples of the module's README. Each is the text between the two markers of a test here, which runs it against the
// scripted server; the one that reads a terminal runs in TerminalChannelSample, and those that keep a secret in
// SecretStoreSampleTests. A block of the README has a heading of its own,
// by which its row finds it. Those of Telnet and raw TCP run in TelnetSampleTests.
// Those from "Forwarding ports" to "Reading ssh_config" run in the test classes whose files their rows name.
public sealed class RemoteReadmeTests
{
    private const int Limit = 60_000;
    private const string Readme = "src/Darkraise/Remote/README.md";
    private const string Here = "tests/Darkraise.Core.Tests/Remote/RemoteReadmeTests.cs";
    private const string FirstProgram = "tests/Darkraise.Core.Tests/Remote/FirstProgramTests.cs";
    private const string Terminal = "tests/Darkraise.Tests/Remote/TerminalChannelSample.cs";
    private const string Secrets = "tests/Darkraise.Core.Tests/Remote/SecretStoreSampleTests.cs";
    private const string TelnetSamples = "tests/Darkraise.Core.Tests/Remote/Telnet/TelnetSampleTests.cs";
    private const string Forwards = "tests/Darkraise.Core.Tests/Remote/Ssh/Forwarding/SshForwardingSampleTests.cs";
    private const string JumpHosts = "tests/Darkraise.Core.Tests/Remote/Ssh/SshJumpRouteTests.cs";
    private const string ForwardedAgents = "tests/Darkraise.Core.Tests/Remote/Ssh/SshAgentForwardingTests.cs";
    private const string Reconnects = "tests/Darkraise.Core.Tests/Remote/Ssh/SshReconnectSampleTests.cs";
    private const string Configurations = "tests/Darkraise.Core.Tests/Remote/Ssh/SshHostResolverSampleTests.cs";
    private const string Certificates = "tests/Darkraise.Core.Tests/Remote/Ssh/SshConnectionCertificateTests.cs";
    private const string OldServers = "tests/Darkraise.Core.Tests/Remote/Ssh/OldServersSampleTests.cs";

    // Heading, file and marker, in the order of the README.
    public static TheoryData<string, string, string> Samples { get; } =
        new()
        {
            { "Getting started", Here, "connect" },
            { "A first program", FirstProgram, "first-program" },
            { "Through a proxy", Here, "proxy" },
            { "Host keys", Here, "host-keys" },
            { "When a host has a new key", Here, "new-host-key" },
            { "Logging in", Here, "login" },
            { "Keeping secrets", Secrets, "secret-login" },
            { "A login that keeps its password", Secrets, "secret-login-use" },
            { "The passphrase of a key file", Secrets, "secret-passphrase" },
            { "Reading a terminal channel", Terminal, "terminal-read" },
            { "Shells", Here, "shell" },
            { "Commands", Here, "command" },
            { "Tunnels", Here, "tunnel" },
            { "Browsing", Here, "sftp-browse" },
            { "Transfers", Here, "sftp-download" },
            { "Trees", Here, "sftp-tree" },
            { "Forwarding ports", Forwards, "ssh-forwarding" },
            { "Connecting through a jump host", JumpHosts, "ssh-jump-host" },
            { "Forwarding the agent", ForwardedAgents, "ssh-forward-agent" },
            { "Reconnecting", Reconnects, "ssh-reconnect" },
            { "Reading ssh_config", Configurations, "ssh-config" },
            { "A Telnet session", TelnetSamples, "telnet-session" },
            { "A raw TCP session", TelnetSamples, "tcp-session" },
            { "Certificates", Certificates, "certificates" },
            { "Security keys", Certificates, "security-keys" },
            { "Old servers", OldServers, "old-servers" },
            { "What to tell the user", Here, "failures" },
        };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Samples))]
    public void Readme_sample_equals_the_test_body(string heading, string file, string marker)
    {
        (_, string[] sample) = Assert.Single(Blocks(), block => block.Heading == heading);
        Assert.NotEmpty(sample);
        Assert.Equal(BodyOf(file, marker), sample);
    }

    [Fact]
    public void Every_sample_of_the_readme_has_a_test_body() =>
        Assert.Equal(Samples.Select(row => (string)row[0]!), Blocks().Select(block => block.Heading));

    [Fact(Timeout = Limit)]
    public async Task A_command_on_a_host_that_is_new()
    {
        CancellationToken cancellationToken = Token;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserName = "deploy",
                Program = static async session =>
                {
                    await session.Output.WriteAsync("Linux build 6.12.0\n"u8.ToArray());
                    await session.ExitAsync(0);
                },
            }
        );
        await using var server = new LoopbackServer(peer);
        string host = server.Endpoint.Host;
        int port = server.Endpoint.Port;
        using var folder = new KnownHostsFolder();
        string knownHosts = folder.FilePath;

        // README:connect
        // One verifier for all connections. It keeps the keys that the user accepts in a file of the application.
        var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };

        var options = new SshConnectionOptions(host, "deploy", verifier)
        {
            Port = port,
            Authentication = [new SshPasswordAuthentication(AskForPasswordAsync)],
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

        SshCommandResult result = await connection.RunCommandAsync("uname -a", cancellationToken: cancellationToken);
        string text = Encoding.UTF8.GetString(result.StandardOutput.Span);
        // README:end

        Assert.Equal("Linux build 6.12.0\n", text);
        Assert.Equal(new TerminalExit(0), result.Exit);
        Assert.StartsWith($"[{host}]:{port} ssh-ed25519 ", folder.Read());
    }

    [Fact(Timeout = Limit)]
    public async Task A_host_behind_a_proxy()
    {
        CancellationToken cancellationToken = Token;
        await using var peer = new SshServerPeer(new SshServerPeerOptions { UserName = "deploy" });
        await using var server = new LoopbackServer(peer, OpenTunnelAsync);
        RemoteEndpoint proxy = server.Endpoint;
        var verifier = new StubVerifier();

        // README:proxy
        var options = new SshConnectionOptions("build.internal", "deploy", verifier)
        {
            Authentication = [new SshPasswordAuthentication(AskForPasswordAsync)],
            Route = new Socks5Route(proxy) { Credentials = AskForProxyLoginAsync },
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
        // README:end

        // The key is the host's and not the proxy's.
        Assert.Equal(new RemoteEndpoint("build.internal", 22), Assert.Single(verifier.Asked).Endpoint);

        // The proxy's half of RFC 1928 and RFC 1929.
        static async Task OpenTunnelAsync(Stream client, CancellationToken cancellationToken)
        {
            await ExpectAsync(client, [0x05, 0x02, 0x00, 0x02], cancellationToken);
            await client.WriteAsync(new byte[] { 0x05, 0x02 }, cancellationToken);
            await ExpectAsync(client, [0x01, 5, .. "guest"u8, 7, .. "letmein"u8], cancellationToken);
            await client.WriteAsync(new byte[] { 0x01, 0x00 }, cancellationToken);
            await ExpectAsync(client, [0x05, 0x01, 0x00, 0x03, 14, .. "build.internal"u8, 0, 22], cancellationToken);
            await client.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, cancellationToken);
        }

        static async Task ExpectAsync(Stream client, byte[] expected, CancellationToken cancellationToken)
        {
            byte[] received = new byte[expected.Length];
            await client.ReadExactlyAsync(received, cancellationToken);
            Assert.Equal(expected, received);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_new_host_is_asked_about_and_a_changed_one_is_refused()
    {
        var questions = new List<string>();
        using var folder = new KnownHostsFolder();

        // README:host-keys
        async ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
        {
            // Only a host that is not known gets here. One that shows another key than before is refused without a question.
            string question = $"{prompt.Context.Endpoint} is new. Is this its key? {prompt.Context.Fingerprint}";
            bool isRight = await AskUserAsync(question, cancellationToken);
            return isRight ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject;
        }
        // README:end

        var verifier = new KnownHostsVerifier(new KnownHostsFile(folder.FilePath), AskAboutKeyAsync) { ReadOnlyFiles = [] };
        await ConnectAsync(PeerKeys.Ed25519Host);
        await ConnectAsync(PeerKeys.Ed25519Host);
        Assert.Contains(PeerKeys.Ed25519Host.PublicKey.Fingerprint, Assert.Single(questions));

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            ConnectAsync(PeerKeys.OtherEd25519Host)
        );
        Assert.Equal(HostKeyStatus.Changed, refused.Status);
        Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey, refused.Context.Key);
        Assert.Single(questions);

        async Task ConnectAsync(SshPrivateKey hostKey)
        {
            await using var peer = new SshServerPeer(new SshServerPeerOptions { HostKeys = [hostKey] });
            SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
            options.HostKeyVerifier = verifier;
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        }

        Task<bool> AskUserAsync(string text, CancellationToken cancellationToken)
        {
            questions.Add(text);
            return Task.FromResult(true);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_new_key_is_taken_after_a_refused_connect_and_never_in_the_middle_of_a_connection()
    {
        var questions = new List<string>();
        using var folder = new KnownHostsFolder();

        // README:new-host-key
        // After a connect that was refused. True when the new key is stored: the next connect goes through.
        async Task<bool> TakeNewKeyAsync(KnownHostsFile file, SshHostKeyException refused, CancellationToken cancellationToken)
        {
            // Nobody has installed the host again while this side was connected to it.
            if (refused.Status != HostKeyStatus.Changed || refused.IsDuringConnection)
            {
                return false;
            }

            // The message has the fingerprints of the old keys, with the files and lines that hold them.
            string question =
                $"{refused.Message} Was the host installed again, and is this its key now? {refused.Context.Fingerprint}";
            if (!await AskUserAsync(question, cancellationToken))
            {
                return false;
            }

            // First all old keys go, of the other types too, and at once the key that the person has seen takes their place.
            await file.RemoveAsync(refused.Context.Endpoint, cancellationToken);
            await file.AddAsync(refused.Context.Endpoint, refused.Context.Key, cancellationToken: CancellationToken.None);
            return true;
        }
        // README:end

        SshPublicKey shown = PeerKeys.Ed25519Host.PublicKey;
        KnownHostsFile known = folder.Write(
            $"{SshFace.Host} {PeerKeys.OtherEd25519Host.PublicKey}\n{SshFace.Host} {PeerKeys.RsaHost.PublicKey}\n"
        );
        var verifier = new KnownHostsVerifier(known) { ReadOnlyFiles = [] };
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostKeys = [PeerKeys.Ed25519Host] });
        SshHostKeyException atConnect = await Assert.ThrowsAsync<SshHostKeyException>(() => ConnectAsync(peer));
        Assert.True(await TakeNewKeyAsync(known, atConnect, Token));
        string question = Assert.Single(questions);
        Assert.Contains(PeerKeys.RsaHost.PublicKey.Fingerprint, question, StringComparison.Ordinal);
        Assert.EndsWith(shown.Fingerprint, question, StringComparison.Ordinal);
        string stored = $"{SshFace.Host} {shown}\n";
        Assert.Equal(stored, folder.Read());

        await using var later = new SshServerPeer(new SshServerPeerOptions { HostKeys = [PeerKeys.Ed25519Host] });
        await using SshConnection connection = await ConnectAsync(later);
        later.HostKeys = [PeerKeys.OtherEd25519Host];
        await Assert.ThrowsAnyAsync<IOException>(() => later.RekeyAsync());
        SshHostKeyException inBetween = await Assert.ThrowsAsync<SshHostKeyException>(() => connection.Closed);
        Assert.Equal(HostKeyStatus.Changed, inBetween.Status);
        Assert.False(await TakeNewKeyAsync(known, inBetween, Token));
        Assert.Single(questions);
        Assert.Equal(stored, folder.Read());

        Task<SshConnection> ConnectAsync(SshServerPeer host)
        {
            SshConnectionOptions options = SshFace.OptionsFor(host.Route);
            options.HostKeyVerifier = verifier;
            return SshConnection.ConnectAsync(options, Token);
        }

        Task<bool> AskUserAsync(string text, CancellationToken cancellationToken)
        {
            questions.Add(text);
            return Task.FromResult(true);
        }
    }

    [Theory(Timeout = Limit)]
    [InlineData("publickey")]
    [InlineData("password")]
    public async Task A_login_with_whatever_the_server_takes(string method)
    {
        using var folder = new KnownHostsFolder();
        string keyFile = folder.PathOf("id_ed25519");
        await File.WriteAllTextAsync(keyFile, PeerKeys.Ed25519UserFile, Token);
        string[] keyFiles = [keyFile];
        var agent = new StubConnector(static _ => throw new IOException("Nobody listens there."));
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Methods = [method] });
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);

        // README:login
        options.Authentication =
        [
            new SshAgentAuthentication(agent),
            new SshPublicKeyAuthentication(keyFiles, AskForPassphraseAsync),
            new SshPasswordAuthentication(AskForPasswordAsync),
        ];
        // README:end

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(method, connection.Info.AuthenticationMethod);

        // The file is not encrypted.
        static ValueTask<RemoteSecret?> AskForPassphraseAsync(
            SshPassphraseRequest request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("There is no passphrase to ask for.");
    }

    [Fact(Timeout = Limit)]
    public async Task A_shell_in_a_window_that_grows()
    {
        CancellationToken cancellationToken = Token;
        PeerSession? seen = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    seen = session;
                    await session.Input.CopyToAsync(session.Output);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        // README:shell
        var options = new SshShellOptions
        {
            Terminal = new SshTerminalOptions { Size = new TerminalSize(120, 40) },
            Environment = new Dictionary<string, string> { ["LANG"] = "en_US.UTF-8" },
        };
        await using SshShell shell = await connection.OpenShellAsync(options, cancellationToken);

        // What the user types, and a window that the user has made wider.
        await shell.WriteAsync("ls\r"u8.ToArray(), cancellationToken);
        await shell.ResizeAsync(new TerminalSize(132, 40), cancellationToken);
        // README:end

        byte[] echo = new byte[16];
        int read = await shell.ReadAsync(echo, cancellationToken);
        Assert.Equal("ls\r", Encoding.ASCII.GetString(echo, 0, read));
        await peer.CatchUpAsync();
        Assert.NotNull(seen);
        Assert.Equal("shell", seen.Start);
        Assert.Equal(new TerminalSize(132, 40), seen.Size);
        Assert.Equal("en_US.UTF-8", seen.Environment["LANG"]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_command_that_reads_its_input()
    {
        (string sorted, string complaints, TerminalExit exit) = await SortAsync("pear\napple\n"u8.ToArray(), RunAsync);

        Assert.Equal("apple\npear\n", sorted);
        Assert.Empty(complaints);
        Assert.Equal(new TerminalExit(0), exit);

        static async Task RunAsync(PeerSession session)
        {
            using var input = new MemoryStream();
            await session.Input.CopyToAsync(input);
            string[] lines = Encoding.UTF8.GetString(input.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string sorted = string.Concat(lines.Order(StringComparer.Ordinal).Select(line => line + "\n"));
            await session.Output.WriteAsync(Encoding.UTF8.GetBytes(sorted));
            await session.ExitAsync(0);
        }
    }

    // The input is larger than what may be under way, so it cannot have left when the program ends.
    [Fact(Timeout = Limit)]
    public async Task A_command_that_ends_before_it_has_read_its_input()
    {
        (string sorted, string complaints, TerminalExit exit) = await SortAsync(new byte[32 * 1024 * 1024], RunAsync);

        Assert.Empty(sorted);
        Assert.Equal("sort: no space left\n", complaints);
        Assert.Equal(new TerminalExit(2), exit);

        static async Task RunAsync(PeerSession session)
        {
            await session.Error.WriteAsync("sort: no space left\n"u8.ToArray());
            await session.ExitAsync(2);
        }
    }

    // The sample, against a server that runs `program` as its sort.
    private static async Task<(string Sorted, string Complaints, TerminalExit Exit)> SortAsync(
        byte[] input,
        Func<PeerSession, Task> program
    )
    {
        CancellationToken cancellationToken = Token;
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = program });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        using var lines = new MemoryStream(input);
        using var sorted = new MemoryStream();
        using var complaints = new MemoryStream();

        // README:command
        await using SshCommand command = await connection.StartCommandAsync("sort", cancellationToken: cancellationToken);

        // Both outputs are read while the input is written: one that nobody reads would hold up the other.
        Task output = command.StandardOutput.CopyToAsync(sorted, cancellationToken);
        Task error = command.StandardError.CopyToAsync(complaints, cancellationToken);
        try
        {
            await lines.CopyToAsync(command.StandardInput, cancellationToken);
        }
        catch (SshChannelException e) when (e.Reason == SshChannelError.Closed)
        {
            // The command has ended before it had read everything. Its error output and its status say why.
        }

        // This ends the input, which sort waits for.
        await command.StandardInput.DisposeAsync();
        await Task.WhenAll(output, error);
        TerminalExit exit = await command.Completion;
        // README:end

        return (Encoding.UTF8.GetString(sorted.ToArray()), Encoding.UTF8.GetString(complaints.ToArray()), exit);
    }

    [Fact(Timeout = Limit)]
    public async Task A_page_that_only_the_host_can_reach()
    {
        CancellationToken cancellationToken = Token;
        RemoteEndpoint? reached = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    reached = session.Target;
                    await AnswerAsync(session);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        // README:tunnel
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, token) =>
            {
                var target = new RemoteEndpoint(context.DnsEndPoint.Host, context.DnsEndPoint.Port);
                return await connection.OpenTcpAsync(target, token);
            },
        };
        using var client = new HttpClient(handler);
        string page = await client.GetStringAsync(new Uri("http://wiki.internal/"), cancellationToken);
        // README:end

        Assert.Equal("hello", page);
        Assert.Equal(new RemoteEndpoint("wiki.internal", 80), reached);

        // Reads the head of one request, which is small, and answers it.
        static async Task AnswerAsync(PeerSession session)
        {
            byte[] buffer = new byte[4096];
            int length = 0;
            while (!buffer.AsSpan(0, length).EndsWith("\r\n\r\n"u8))
            {
                int read = await session.Input.ReadAsync(buffer.AsMemory(length));
                if (read == 0)
                {
                    return;
                }

                length += read;
            }

            await session.Output.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 5\r\n\r\nhello"u8.ToArray());
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_directory_of_the_host()
    {
        CancellationToken cancellationToken = Token;
        var host = new SftpPeerFiles();
        host.AddDirectory("projects/site");
        host.AddFile("projects/notes\u001B[2J.txt", "hello"u8);
        await using SshServerPeer peer = HostWith(host);
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var rows = new List<string>();

        // README:sftp-browse
        await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);

        // The path is relative, so it starts in the home directory of the user.
        await foreach (SftpEntry entry in files.EnumerateAsync("projects", cancellationToken))
        {
            // The name is the server's and can hold anything.
            ShowRow(RemoteText.Escape(entry.Name), entry.Attributes);
        }
        // README:end

        rows.Sort(StringComparer.Ordinal);
        Assert.Equal(["Directory site", "File notes\\u001B[2J.txt"], rows);

        void ShowRow(string name, SftpAttributes attributes) => rows.Add($"{attributes.Type} {name}");
    }

    [Fact(Timeout = Limit)]
    public async Task A_download_that_goes_on_where_it_was_cut_off()
    {
        CancellationToken cancellationToken = Token;
        byte[] content = new byte[1024 * 1024];
        SftpPeerFiles.FillPattern(0, content);
        var written = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var host = new SftpPeerFiles();
        host.AddFile("backup.tar", content, time: written);

        // At first nothing behind the middle of the file can be read.
        bool isBroken = true;
        var server = new SftpServerPeerOptions
        {
            Script = request =>
                isBroken && request.Type == SftpMessageType.Read && request.Offset > content.Length / 2
                    ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.Failure))
                    : null,
        };
        await using SshServerPeer peer = HostWith(host, server);
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);
        using var folder = new KnownHostsFolder();
        string localPath = folder.PathOf("backup.tar");
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Assert.ThrowsAsync<SftpException>(() => DownloadAsync());
        Assert.EndsWith(".part", Assert.Single(folder.Names), StringComparison.Ordinal);

        isBroken = false;
        SftpTransferResult resumed = await DownloadAsync();
        Assert.InRange(resumed.ResumedFrom, 1, content.Length - 1);
        Assert.Equal(["backup.tar"], folder.Names);
        Assert.Equal(content, await File.ReadAllBytesAsync(localPath, cancellationToken));
        Assert.Equal(written.UtcDateTime, File.GetLastWriteTimeUtc(localPath));
        await shown.Task.WaitAsync(cancellationToken);

        async Task<SftpTransferResult> DownloadAsync()
        {
            // README:sftp-download
            // A call that is cut off keeps what it has, and the next one goes on from there.
            var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
            var progress = new Progress<SftpProgress>(report => ShowProgress(report.FileBytes, report.FileLength));
            SftpTransferResult result = await files.DownloadFileAsync(
                "backup.tar",
                localPath,
                options,
                progress,
                cancellationToken
            );
            // README:end
            return result;
        }

        void ShowProgress(long bytes, long? length)
        {
            if (bytes == length)
            {
                shown.TrySetResult();
            }
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_tree_that_is_brought_up_to_date()
    {
        CancellationToken cancellationToken = Token;
        var host = new SftpPeerFiles();
        host.AddFile("site/index.html", "<p>hello</p>"u8);
        host.AddFile("site/images/logo.svg", "<svg/>"u8);
        host.AddLink("site/latest", "images");
        await using SshServerPeer peer = HostWith(host);
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);
        using var folder = new KnownHostsFolder();
        string localFolder = folder.PathOf("copy");
        var problems = new List<string>();

        SftpTreeResult first = await DownloadAsync();
        Assert.Equal((2, 0), (first.FileCount, first.UnchangedFileCount));
        Assert.Equal(["LinkSkipped: site/latest"], problems);
        string logo = Path.Combine(localFolder, "images", "logo.svg");
        Assert.Equal("<svg/>", await File.ReadAllTextAsync(logo, cancellationToken));

        SftpTreeResult second = await DownloadAsync();
        Assert.Equal((0, 2), (second.FileCount, second.UnchangedFileCount));

        async Task<SftpTreeResult> DownloadAsync()
        {
            // README:sftp-tree
            var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
            SftpTreeResult result = await files.DownloadTreeAsync(
                "site",
                localFolder,
                options,
                cancellationToken: cancellationToken
            );
            foreach (SftpTransferProblem problem in result.Problems)
            {
                // As in "LinkSkipped: site/latest". The path is made of the server's names.
                ShowProblem($"{problem.Kind}: {RemoteText.Escape(problem.Path)}");
            }
            // README:end
            return result;
        }

        void ShowProblem(string text) => problems.Add(text);
    }

    [Fact(Timeout = Limit)]
    public async Task Failures_in_words_for_the_user()
    {
        using var folder = new KnownHostsFolder();
        KnownHostsFile file = folder.Write($"{SshFace.Host} {KnownHostsKeys.Old}\n");
        (string changed, bool changedAgain) = await FailAsync(options =>
            options.HostKeyVerifier = new KnownHostsVerifier(file) { ReadOnlyFiles = [] }
        );
        Assert.Contains("another key than before", changed);
        Assert.False(changedAgain);

        (string unknown, bool unknownAgain) = await FailAsync(options =>
            options.HostKeyVerifier = new KnownHostsVerifier(null) { ReadOnlyFiles = [] }
        );
        Assert.Contains("was not accepted", unknown);
        Assert.False(unknownAgain);

        (string refused, bool refusedAgain) = await FailAsync(options =>
            options.Authentication = [new SshPasswordAuthentication(SshFace.WrongPassword)]
        );
        Assert.Contains(SshFace.Host, refused);
        Assert.False(refusedAgain);

        // A server that needs what is old, one that no profile reaches, and one that takes the user's key with SHA-1 alone.
        (string old, bool oldAgain) = await FailAsync(
            server: new SshServerPeerOptions { Macs = ["hmac-sha1"], Ciphers = ["aes256-ctr"] }
        );
        Assert.StartsWith($"{SshFace.Host}:22 is reached only with the settings for old servers.", old, StringComparison.Ordinal);
        Assert.False(oldAgain);
        (string tooOld, bool tooOldAgain) = await FailAsync(server: new SshServerPeerOptions { Ciphers = ["aes256-cbc"] });
        Assert.StartsWith($"{SshFace.Host}:22 is not reached safely. ", tooOld, StringComparison.Ordinal);
        Assert.Contains(" No profile of this module reaches it: it has no cipher ", tooOld, StringComparison.Ordinal);
        Assert.False(tooOldAgain);
        (string oldLogin, bool oldLoginAgain) = await FailAsync(
            static options => options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.RsaUser)],
            new SshServerPeerOptions { UserKeys = [PeerKeys.RsaUser.PublicKey], LoginAlgorithms = ["ssh-rsa"] }
        );
        Assert.EndsWith(" takes this key with the broken hash SHA-1 alone.", oldLogin, StringComparison.Ordinal);
        Assert.False(oldLoginAgain);

        await using var proxy = new ScriptedProxy(async session =>
        {
            await session.ExpectAsync([0x05, 0x02, 0x00, 0x02]);
            await session.SendAsync([0x05, 0x02]);
            await session.ExpectAsync([0x01, 5, .. "guest"u8, 7, .. "letmein"u8]);
            await session.SendAsync([0x01, 0x01]);
            await session.ExpectEndAsync();
        });
        (string turnedAway, bool turnedAwayAgain) = await FailAsync(options =>
            options.Route = new Socks5Route(proxy.Endpoint) { Credentials = AskForProxyLoginAsync }
        );
        Assert.Contains($"The proxy {proxy.Endpoint}", turnedAway);
        Assert.False(turnedAwayAgain);

        var slow = new RemoteTimeoutException("Late.", new RemoteEndpoint(SshFace.Host, 22)) { Phase = RemotePhase.KeyExchange };
        (string timedOut, bool timedOutAgain) = await FailAsync(options =>
            options.Route = new RecordingRoute((_, _) => throw slow)
        );
        Assert.Contains($"{SshFace.Host}:22 did not answer in time", timedOut);
        Assert.True(timedOutAgain);

        var unsaid = new RemoteTimeoutException("The tunnel took too long.");
        (string late, _) = await FailAsync(options => options.Route = new RecordingRoute((_, _) => throw unsaid));
        Assert.Equal("The tunnel took too long.", late);

        var gone = new RemoteConnectionException("Nobody is at home.", isTransient: true);
        (string lost, bool lostAgain) = await FailAsync(options => options.Route = new RecordingRoute((_, _) => throw gone));
        Assert.Equal("Nobody is at home.", lost);
        Assert.True(lostAgain);

        static async Task<(string Text, bool MayTryAgain)> FailAsync(
            Action<SshConnectionOptions>? change = null,
            SshServerPeerOptions? server = null
        )
        {
            await using var peer = new SshServerPeer(server);
            SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
            change?.Invoke(options);
            return Describe(await Assert.ThrowsAnyAsync<RemoteException>(() => SshConnection.ConnectAsync(options, Token)));
        }

        static (string Text, bool MayTryAgain) Describe(RemoteException failure)
        {
            // README:failures
            string text = failure switch
            {
                SshHostKeyException { Status: HostKeyStatus.Changed } =>
                    $"{failure.Endpoint} shows another key than before. Somebody may be in between.",
                SshHostKeyException => $"The key of {failure.Endpoint} was not accepted.",
                SshAlgorithmException { LegacyWouldHelp: true } =>
                    $"{failure.Endpoint} is reached only with the settings for old servers. It may be an old device, or "
                        + "somebody may be in between.",
                SshAlgorithmException => $"{failure.Endpoint} is not reached safely. {failure.Message}",
                SshAuthenticationException { LegacyMightHelp: true } =>
                    $"{failure.Message} The server may be so old that it takes this key with the broken hash SHA-1 alone.",
                SshAuthenticationException => failure.Message,
                RemoteAuthenticationException => $"The proxy {failure.Endpoint} did not take the login.",
                RemoteTimeoutException { Phase: { } phase } => $"{failure.Endpoint} did not answer in time ({phase}).",
                _ => failure.Message,
            };
            bool mayTryAgain = failure.IsTransient;
            // README:end
            return (text, mayTryAgain);
        }
    }

    // What the application of the samples has for its callbacks.
    private static ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken) =>
        ValueTask.FromResult(prompt.Status == HostKeyStatus.Unknown ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject);

    private static ValueTask<RemoteSecret?> AskForPasswordAsync(
        SshPasswordRequest request,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("password"));

    private static ValueTask<ProxyCredentials?> AskForProxyLoginAsync(
        ProxyCredentialsRequest request,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create("guest", "letmein"));

    // A host whose SFTP server is the scripted one, with these files.
    private static SshServerPeer HostWith(SftpPeerFiles files, SftpServerPeerOptions? options = null) =>
        new(new SshServerPeerOptions { Program = session => SftpServerPeer.ServeAsync(session, files, options) });

    // The C# blocks of the README, each with the heading that it stands under.
    private static List<(string Heading, string[] Lines)> Blocks()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path(Readme));
        var blocks = new List<(string Heading, string[] Lines)>();
        string heading = "";
        for (int i = 0; i < readme.Length; i++)
        {
            if (readme[i].StartsWith('#'))
            {
                heading = readme[i].TrimStart('#').Trim();
            }
            else if (readme[i].StartsWith("```", StringComparison.Ordinal))
            {
                int end = Array.IndexOf(readme, "```", i + 1);
                Assert.True(end > i, $"The block under \"{heading}\" has no end.");
                if (readme[i] == "```csharp")
                {
                    blocks.Add((heading, readme[(i + 1)..end]));
                }

                i = end;
            }
        }

        return blocks;
    }

    // The lines between the markers, as far in as the marker is.
    // A body in several parts, the usings of a whole program and its statements, has the marker at each. The README has an empty
    // line between them.
    private static string[] BodyOf(string file, string marker)
    {
        string[] source = File.ReadAllLines(RepositoryFiles.Path(file));
        List<string> body = [];
        int start = -1;
        while ((start = Array.FindIndex(source, start + 1, line => line.Trim() == $"// README:{marker}")) >= 0)
        {
            int end = Array.FindIndex(source, start, line => line.Trim() == "// README:end");
            Assert.True(end > start, $"The marker README:{marker} of {file} has no end.");
            int indentation = source[start].IndexOf('/');
            body.AddRange(body.Count > 0 ? [""] : []);
            body.AddRange(source[(start + 1)..end].Select(line => line.Length > indentation ? line[indentation..] : line.Trim()));
        }

        Assert.True(body.Count > 0, $"{file} has no marker README:{marker}.");
        return [.. body];
    }

    // A port of this machine that takes one connection and gives it to the scripted server, behind what a proxy says first.
    private sealed class LoopbackServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;

        public LoopbackServer(SshServerPeer peer, Func<Stream, CancellationToken, Task>? proxy = null)
        {
            _listener.Start();
            Endpoint = new RemoteEndpoint("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port);
            _serving = ServeAsync(peer, proxy);
        }

        public RemoteEndpoint Endpoint { get; }

        // Throws what went wrong at the server.
        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _serving;
            }
            catch (OperationCanceledException) { }

            _stop.Dispose();
        }

        private async Task ServeAsync(SshServerPeer peer, Func<Stream, CancellationToken, Task>? proxy)
        {
            Socket socket = await _listener.AcceptSocketAsync(_stop.Token);
            await using var stream = new NetworkStream(socket, ownsSocket: true);
            if (proxy is not null)
            {
                await proxy(stream, _stop.Token);
            }

            await peer.ServeAsync(stream, _stop.Token);
        }
    }
}
