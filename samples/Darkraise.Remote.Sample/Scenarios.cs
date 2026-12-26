using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Sample;

/// <summary>
/// The scenarios, in their order. Each makes its own connections and ends without an exception, with a
/// <see cref="ScenarioSkipped"/>, or with whatever went wrong, which is a <see cref="ScenarioFailure"/> for a result that is
/// not the expected one.
/// </summary>
/// <param name="arguments">The server, and what opens it.</param>
/// <param name="password">The account's password, or null when none was given.</param>
/// <remarks>One run of them after another, in their order: a later one relies on what an earlier one has found out.</remarks>
internal sealed class Scenarios(SampleArguments arguments, string? password)
{
    // The most bytes that are kept of an output. The server decides how much it sends.
    private const int MostOutput = 1024 * 1024;

    private const string TemporaryName = "darkraise-remote-sample-";

    private static readonly TimeSpan CleanUpTime = TimeSpan.FromSeconds(10);

    private readonly List<string> _leftBehind = [];

    // Of the file that --known-hosts names. It asks nobody to accept a host that the file does not have.
    private readonly UnknownHostPrompt _question = new(HostKeyAnswer.Reject);

    // One for all connections that share the file, as an application has it, made at the first of them.
    private KnownHostsVerifier? _knownHosts;

    private bool _isPasswordRefused;

    /// <summary>How the user's agent is reached: by default the one that <c>ssh</c> would ask.</summary>
    public SshAgentConnector Agent { get; init; } = SshAgentConnector.Default;

    /// <summary>
    /// Whether <c>known-host</c> has logged in. When it has not, every other scenario would send the same key again, and servers
    /// count each refusal against the address.
    /// </summary>
    public bool HasLoggedIn { get; private set; }

    /// <summary>What a scenario made and could not remove, on the server and here.</summary>
    public IReadOnlyList<string> LeftBehind => _leftBehind;

    private KnownHostsVerifier KnownHosts =>
        _knownHosts ??= new KnownHostsVerifier(new KnownHostsFile(arguments.KnownHosts), _question.AskAsync);

    public IReadOnlyList<(string Name, Func<CancellationToken, Task> RunAsync)> All =>
        [
            ("known-host", KnownHostAsync),
            ("new-host", NewHostAsync),
            ("refused-host-key", RefusedHostKeyAsync),
            ("password", PasswordAsync),
            ("keyboard-interactive", KeyboardInteractiveAsync),
            ("agent", AgentAsync),
            ("command", CommandAsync),
            ("shell", ShellAsync),
            ("sftp", SftpAsync),
            ("forward", ForwardAsync),
            ("jump", JumpAsync),
        ];

    private async Task KnownHostAsync(CancellationToken cancellationToken)
    {
        await using SshConnection connection = await ConnectAsync(cancellationToken);
        HasLoggedIn = true;
        Expect("questions about the host", "", _question.Asked);
        Expect("login method", "publickey", connection.Info.AuthenticationMethod);
        Expect("legacy algorithms", "", string.Join(", ", connection.Info.LegacyAlgorithms));
        await ExpectUserAsync(connection, cancellationToken);
    }

    private Task NewHostAsync(CancellationToken cancellationToken) =>
        WithNewFileAsync(async file =>
        {
            // An application puts this question to a person, with the fingerprint, and accepts nothing by itself: whoever
            // answers in the server's place at the first contact is trusted from then on.
            var question = new UnknownHostPrompt(HostKeyAnswer.AcceptAndRemember);
            var verifier = new KnownHostsVerifier(file, question.AskAsync);
            for (int i = 0; i < 2; i++)
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(
                    Options(arguments.Server, verifier, KeyFile()),
                    cancellationToken
                );
            }

            Expect("questions of two connects", nameof(HostKeyStatus.Unknown), question.Asked);
        });

    // The file has another key for the server, as if somebody were in between.
    private Task RefusedHostKeyAsync(CancellationToken cancellationToken) =>
        WithNewFileAsync(async file =>
        {
            await file.AddAsync(
                arguments.Server,
                await ReadPublicKeyAsync(cancellationToken),
                hashHost: false,
                cancellationToken
            );
            // Nobody asks it: a changed key is refused without a question.
            var question = new UnknownHostPrompt(HostKeyAnswer.AcceptOnce);
            var verifier = new KnownHostsVerifier(file, question.AskAsync);
            var phases = new PhaseRecorder();
            SshConnectionOptions options = Options(arguments.Server, verifier, KeyFile());
            options.Progress = phases;
            try
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
            }
            catch (SshHostKeyException refused)
            {
                Expect("questions about the host", "", question.Asked);
                Expect("what was known of the key", HostKeyStatus.Changed, refused.Status);
                Expect("host key looked at", true, phases.Saw(RemotePhase.HostKeyVerification));
                Expect("login begun", false, phases.Saw(RemotePhase.Authentication));
                return;
            }

            throw new ScenarioFailure("connect", "a refusal", "a connection");
        });

    private async Task PasswordAsync(CancellationToken cancellationToken)
    {
        string given = RequirePassword();
        // An application asks its user here, and only now is there a server that wants the answer. The login disposes the
        // secret. It asks once: servers count wrong ones against the address.
        var login = new SshPasswordAuthentication((_, _) => ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(given)))
        {
            MaxAttempts = 1,
        };
        try
        {
            await LogInAsync(login, cancellationToken);
        }
        catch (SshAuthenticationException refusal)
            when (refusal.Attempts.Any(attempt => attempt.Outcome == SshAuthenticationOutcome.Refused))
        {
            _isPasswordRefused = true;
            throw;
        }
    }

    private async Task KeyboardInteractiveAsync(CancellationToken cancellationToken)
    {
        var answer = new PasswordAnswer(RequirePassword());
        var login = new SshKeyboardInteractiveAuthentication(answer.AnswerAsync) { MaxAttempts = 1 };
        try
        {
            await LogInAsync(login, cancellationToken);
        }
        catch (SshAuthenticationException) when (answer.HasDeclined)
        {
            throw new ScenarioSkipped("the server asks for something else than one hidden answer");
        }
        catch (SshAuthenticationException) when (!answer.IsGiven)
        {
            throw new ScenarioSkipped("the server asks no question");
        }
    }

    private async Task AgentAsync(CancellationToken cancellationToken)
    {
        SshPublicKey key = await ReadPublicKeyAsync(cancellationToken);
        await RequireInAgentAsync(key, cancellationToken);
        await LogInAsync(new SshAgentAuthentication(Agent) { OnlyKeys = [key] }, cancellationToken);
    }

    private async Task CommandAsync(CancellationToken cancellationToken)
    {
        await using SshConnection connection = await ConnectAsync(cancellationToken);
        SshCommandResult result = await connection.RunCommandAsync(
            "echo out; echo err >&2; exit 7",
            cancellationToken: cancellationToken
        );
        Expect("end of the command", new TerminalExit(7), result.Exit);
        Expect("output", "out\n", Encoding.UTF8.GetString(result.StandardOutput.Span));
        Expect("error output", "err\n", Encoding.UTF8.GetString(result.StandardError.Span));

        byte[] sent = RandomNumberGenerator.GetBytes(300_000);
        await using SshCommand cat = await connection.StartCommandAsync("cat", cancellationToken: cancellationToken);
        await cat.StandardError.DisposeAsync();
        // Read while it is written: cat waits when nobody takes what it writes, and then it reads no more.
        Task<byte[]> echo = ReadToEndAsync(cat.StandardOutput.ReadAsync, cancellationToken);
        try
        {
            await cat.StandardInput.WriteAsync(sent, cancellationToken);
            await cat.StandardInput.DisposeAsync();
        }
        catch (SshChannelException)
        {
            // The program has ended before it read everything. Its status, and what it wrote until then, say more than this.
        }

        byte[] received = await echo;
        Expect("end of cat", new TerminalExit(0), await cat.Completion.WaitAsync(cancellationToken));
        Expect("echo of cat", sent, received);
    }

    private async Task ShellAsync(CancellationToken cancellationToken)
    {
        await using SshConnection connection = await ConnectAsync(cancellationToken);
        var options = new SshShellOptions { Terminal = new SshTerminalOptions { Size = new TerminalSize(100, 30) } };
        await using SshShell shell = await connection.OpenShellAsync(options, cancellationToken);
        await shell.ResizeAsync(new TerminalSize(120, 40), cancellationToken);
        await shell.WriteAsync("printf 'size=%s\\n' \"$(stty size)\"; exit 3\n"u8.ToArray(), cancellationToken);
        string output = Encoding.UTF8.GetString(await ReadToEndAsync(shell.ReadAsync, cancellationToken));
        if (!output.Contains("size=40 120", StringComparison.Ordinal))
        {
            throw new ScenarioFailure("output of the shell", "size=40 120 in it", output);
        }

        Expect("end of the shell", new TerminalExit(3), await shell.Completion.WaitAsync(cancellationToken));
    }

    private async Task SftpAsync(CancellationToken cancellationToken)
    {
        string directory = $"/tmp/{TemporaryName}{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
        // From the request on, because an answer may be lost, and until the server says that somebody else has a directory of this
        // name. That one and its files are left alone.
        bool mayBeOurs = false;
        try
        {
            await using SshConnection connection = await ConnectAsync(cancellationToken);
            await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);
            mayBeOurs = true;
            mayBeOurs = await files.CreateDirectoryAsync(
                directory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                cancellationToken
            );
            Expect("directory created", true, mayBeOurs);
            await TransferAsync(files, directory, cancellationToken);
        }
        catch when (mayBeOurs)
        {
            await RemoveAsync(directory);
            throw;
        }
    }

    private static async Task TransferAsync(SftpClient files, string directory, CancellationToken cancellationToken)
    {
        const string FinalName = "content.bin";
        byte[] content = RandomNumberGenerator.GetBytes(1024 * 1024);
        string first = SftpPath.Combine(directory, "upload.bin");
        string final = SftpPath.Combine(directory, FinalName);

        using var source = new MemoryStream(content);
        await files.UploadFileAsync(source, first, cancellationToken: cancellationToken);
        SftpAttributes attributes = await files.GetAttributesAsync(first, cancellationToken: cancellationToken);
        Expect<long?>("length of the file", content.Length, attributes.Length);

        await files.RenameAsync(first, final, cancellationToken: cancellationToken);
        int entries = 0;
        await foreach (SftpEntry entry in files.EnumerateAsync(directory, cancellationToken))
        {
            Expect("name in the directory", FinalName, entry.Name);
            entries++;
        }

        Expect("number of names", 1, entries);

        // It has the size of the upload and does not grow, whatever the server sends.
        byte[] copy = new byte[content.Length];
        using var destination = new MemoryStream(copy);
        SftpTransferResult download = await files.DownloadFileAsync(final, destination, cancellationToken: cancellationToken);
        Expect("length of the download", content.Length, download.Length);
        Expect("content of the download", content, copy);

        Expect("file deleted", true, await files.DeleteFileAsync(final, cancellationToken));
        Expect("directory deleted", true, await files.DeleteDirectoryAsync(directory, cancellationToken));
        SftpAttributes? left = await files.TryGetAttributesAsync(directory, cancellationToken: cancellationToken);
        Expect("directory gone", true, left is null);
    }

    // The target is the SSH port that --inner names, so its greeting comes through the port here.
    private async Task ForwardAsync(CancellationToken cancellationToken)
    {
        await using SshConnection connection = await ConnectAsync(cancellationToken);
        await using SshForward forward = connection.AddForward(
            SshForwardRequest.Local(
                SshForwardAddress.Tcp("127.0.0.1", 0),
                SshForwardAddress.Tcp(arguments.Inner.Host, arguments.Inner.Port)
            )
        );
        await forward.StartAsync(cancellationToken);
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, forward.BoundTo!.Port, cancellationToken);
            byte[] greeting = new byte["SSH-2.0-".Length];
            await client.GetStream().ReadExactlyAsync(greeting, cancellationToken);
            Expect("first bytes through the port", "SSH-2.0-", Encoding.ASCII.GetString(greeting));
        }

        await forward.StopAsync(cancellationToken);
        Expect("state of the forward", SshForwardState.Stopped, forward.State);
    }

    // The server is its own jump host: the second connection leads to it once more, through the first.
    private async Task JumpAsync(CancellationToken cancellationToken)
    {
        await using SshConnection first = await ConnectAsync(cancellationToken);
        SshConnectionOptions options = Options(arguments.Inner, new OneKeyVerifier(first.Info.HostKey), KeyFile());
        options.Route = new SshJumpRoute(first);
        await using SshConnection second = await SshConnection.ConnectAsync(options, cancellationToken);
        await ExpectUserAsync(second, cancellationToken);

        await first.DisposeAsync();
        try
        {
            await second.Closed.WaitAsync(cancellationToken);
        }
        catch (RemoteConnectionException)
        {
            return;
        }

        throw new ScenarioFailure("connection behind the jump host", "a loss", "an orderly end");
    }

    // A login by this method alone.
    private async Task LogInAsync(SshAuthenticationMethod login, CancellationToken cancellationToken)
    {
        SshConnection connection;
        try
        {
            connection = await SshConnection.ConnectAsync(Options(arguments.Server, KnownHosts, login), cancellationToken);
        }
        catch (SshAuthenticationException refusal) when (IsWithout(refusal, login.Name))
        {
            throw new ScenarioSkipped($"the server has no login by {login.Name}");
        }

        await using (connection)
        {
            Expect("login method", login.Name, connection.Info.AuthenticationMethod);
            await ExpectUserAsync(connection, cancellationToken);
        }
    }

    // Whether the server does not have the method. One that has judged an attempt has it, whatever it accepts after that, and
    // one that has listed nothing has not said.
    private static bool IsWithout(SshAuthenticationException refusal, string method) =>
        refusal.AcceptedMethods.Count > 0
        && !refusal.AcceptedMethods.Contains(method)
        && refusal.Attempts.All(attempt => attempt.Outcome == SshAuthenticationOutcome.NotTried);

    // A login passes over an agent that is not there or lacks the key, and goes on with the next method. Whether that is so is
    // asked first, because here it is no failure. An agent that says no, or answers nonsense, is one.
    private async Task RequireInAgentAsync(SshPublicKey key, CancellationToken cancellationToken)
    {
        IReadOnlyList<SshAgentIdentity> identities;
        try
        {
            await using SshAgentClient agent = await SshAgentClient.ConnectAsync(Agent, cancellationToken: cancellationToken);
            identities = await agent.GetIdentitiesAsync(cancellationToken);
        }
        catch (SshAgentException failure) when (failure.Reason == SshAgentError.Unavailable)
        {
            throw new ScenarioSkipped("no agent answers");
        }

        if (!identities.Any(identity => identity.Key == key))
        {
            throw new ScenarioSkipped("the agent does not have the key");
        }
    }

    // A password that was refused by one method is not sent by the other.
    private string RequirePassword() =>
        _isPasswordRefused
            ? throw new ScenarioSkipped("the server has refused the password")
            : password ?? throw new ScenarioSkipped($"no password in {SampleArguments.PasswordVariable}");

    private async Task<SshPublicKey> ReadPublicKeyAsync(CancellationToken cancellationToken)
    {
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(arguments.KeyFile, cancellationToken: cancellationToken);
        return key.PublicKey;
    }

    private SshPublicKeyAuthentication KeyFile() => new([arguments.KeyFile]);

    private SshConnectionOptions Options(RemoteEndpoint server, IHostKeyVerifier verifier, SshAuthenticationMethod login) =>
        new(server.Host, arguments.User, verifier) { Port = server.Port, Authentication = [login] };

    private Task<SshConnection> ConnectAsync(CancellationToken cancellationToken) =>
        SshConnection.ConnectAsync(Options(arguments.Server, KnownHosts, KeyFile()), cancellationToken);

    private async Task ExpectUserAsync(SshConnection connection, CancellationToken cancellationToken)
    {
        SshCommandResult result = await connection.RunCommandAsync("id -un", cancellationToken: cancellationToken);
        Expect("user", arguments.User + "\n", Encoding.UTF8.GetString(result.StandardOutput.Span));
    }

    // Removes what a failed scenario has left on the server. The connection and the time of the scenario may be what failed, or
    // somebody has cancelled it, so it has its own. The first failure is the one to report, and what stays is named beside it.
    private async Task RemoveAsync(string directory)
    {
        using var limit = new CancellationTokenSource(CleanUpTime);
        try
        {
            await using SshConnection connection = await ConnectAsync(limit.Token);
            await using SftpClient files = await SftpClient.OpenAsync(connection, limit.Token);
            await foreach (SftpEntry entry in files.EnumerateAsync(directory, limit.Token))
            {
                await files.DeleteFileAsync(entry.Path, limit.Token);
            }

            await files.DeleteDirectoryAsync(directory, limit.Token);
        }
        catch (SftpException error) when (error.Reason == SftpError.NoSuchFile)
        {
            // It was never made, or is gone.
        }
        catch (Exception error) when (error is RemoteException or OperationCanceledException)
        {
            _leftBehind.Add($"{directory} on the server");
        }
    }

    // Gives a known_hosts file that is not there yet, in a folder that is deleted afterwards.
    private async Task WithNewFileAsync(Func<KnownHostsFile, Task> runAsync)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory(TemporaryName);
        try
        {
            await runAsync(new KnownHostsFile(Path.Combine(folder.FullName, "known_hosts")));
        }
        finally
        {
            Remove(folder);
        }
    }

    // A folder that stays is named, and does not take the place of what the scenario has to report.
    private void Remove(DirectoryInfo folder)
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _leftBehind.Add($"{folder.FullName} on this machine");
        }
    }

    private static async Task<byte[]> ReadToEndAsync(
        Func<Memory<byte>, CancellationToken, ValueTask<int>> readAsync,
        CancellationToken cancellationToken
    )
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await readAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > MostOutput)
            {
                throw new ScenarioFailure("output", $"at most {MostOutput} bytes", "more");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static void Expect<T>(string what, T expected, T read)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, read))
        {
            throw new ScenarioFailure(what, expected?.ToString() ?? "", read?.ToString() ?? "");
        }
    }

    private static void Expect(string what, byte[] expected, byte[] read)
    {
        if (!read.AsSpan().SequenceEqual(expected))
        {
            throw new ScenarioFailure(what, $"the {expected.Length} bytes that were sent", $"{read.Length} others");
        }
    }

    // Progress<T> would report on another thread and later, perhaps after the connect has ended.
    private sealed class PhaseRecorder : IProgress<RemoteProgress>
    {
        private readonly ConcurrentQueue<RemotePhase> _phases = new();

        public bool Saw(RemotePhase phase) => _phases.Contains(phase);

        public void Report(RemoteProgress value) => _phases.Enqueue(value.Phase);
    }

    // An application that keeps host keys in a place of its own has a verifier of its own. This one knows a single key.
    private sealed class OneKeyVerifier(SshPublicKey known) : IHostKeyVerifier
    {
        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IReadOnlyList<string>>([known.KeyType]);

        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Key == known ? HostKeyDecision.Accept : HostKeyDecision.Reject);
    }
}

/// <summary>A result that is not the expected one.</summary>
internal sealed class ScenarioFailure(string what, string expected, string read)
    : Exception($"{what}: expected \"{Shown(expected)}\", read \"{Shown(read)}\"")
{
    // A server may have written the text, and as it came it could forge a line of the report or drive the terminal.
    private static string Shown(string text) => RemoteText.Escape(text, maxLength: 200);
}

/// <summary>A scenario that cannot run here. The message says what is missing.</summary>
internal sealed class ScenarioSkipped(string reason) : Exception(reason);
