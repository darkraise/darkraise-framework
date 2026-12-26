using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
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
internal sealed class Scenarios(SampleArguments arguments, string? password)
{
    // The most bytes that are kept of an output. The server decides how much it sends.
    private const int MostOutput = 1024 * 1024;

    private const string TemporaryName = "darkraise-remote-sample-";

    private static readonly TimeSpan CleanUpTime = TimeSpan.FromSeconds(10);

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
        var prompt = new Prompt(HostKeyAnswer.Reject);
        var verifier = new KnownHostsVerifier(new KnownHostsFile(arguments.KnownHosts), prompt.AskAsync);
        await using SshConnection connection = await SshConnection.ConnectAsync(
            Options(arguments.Server, verifier, KeyFile()),
            cancellationToken
        );
        Expect("questions about the host", "", prompt.Questions);
        Expect("login method", "publickey", connection.Info.AuthenticationMethod);
        Expect("legacy algorithms", "", string.Join(", ", connection.Info.LegacyAlgorithms));
        await ExpectUserAsync(connection, cancellationToken);
    }

    private Task NewHostAsync(CancellationToken cancellationToken) =>
        WithNewFileAsync(async file =>
        {
            // An application puts this question to a person, with the fingerprint, and accepts nothing by itself: whoever
            // answers in the server's place at the first contact is trusted from then on.
            var prompt = new Prompt(HostKeyAnswer.AcceptAndRemember);
            var verifier = new KnownHostsVerifier(file, prompt.AskAsync) { ReadOnlyFiles = [] };
            for (int i = 0; i < 2; i++)
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(
                    Options(arguments.Server, verifier, KeyFile()),
                    cancellationToken
                );
            }

            Expect("questions of two connects", nameof(HostKeyStatus.Unknown), prompt.Questions);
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
            // It would let the server in, if anybody asked it.
            var prompt = new Prompt(HostKeyAnswer.AcceptOnce);
            var verifier = new KnownHostsVerifier(file, prompt.AskAsync) { ReadOnlyFiles = [] };
            var phases = new PhaseRecorder();
            SshConnectionOptions options = Options(arguments.Server, verifier, KeyFile());
            options.Progress = phases;
            try
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
            }
            catch (SshHostKeyException refused)
            {
                Expect("questions about the host", "", prompt.Questions);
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
        await LogInAsync(login, cancellationToken);
    }

    private async Task KeyboardInteractiveAsync(CancellationToken cancellationToken)
    {
        string answer = RequirePassword();
        bool isAsked = false;
        // The login disposes the answers. It asks once here, too. The server writes the prompts, so an application shows them
        // to its user and does not send a password to whatever they ask for, as this does.
        var login = new SshKeyboardInteractiveAuthentication(
            (request, _) =>
            {
                isAsked = true;
                RemoteSecret[] answers = [.. request.Prompts.Select(prompt => RemoteSecret.FromText(answer))];
                return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(answers);
            }
        )
        {
            MaxAttempts = 1,
        };
        try
        {
            await LogInAsync(login, cancellationToken);
        }
        catch (SshAuthenticationException) when (!isAsked)
        {
            throw new ScenarioSkipped("the server asks no question");
        }
    }

    private async Task AgentAsync(CancellationToken cancellationToken)
    {
        SshPublicKey key = await ReadPublicKeyAsync(cancellationToken);
        await RequireInAgentAsync(key, cancellationToken);
        await LogInAsync(new SshAgentAuthentication { OnlyKeys = [key] }, cancellationToken);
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
        await cat.StandardInput.WriteAsync(sent, cancellationToken);
        await cat.StandardInput.DisposeAsync();
        Expect("echo of cat", sent, await echo);
        Expect("end of cat", new TerminalExit(0), await cat.Completion.WaitAsync(cancellationToken));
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
        // Until the server says that somebody else has a directory of this name. That one and its files are left alone.
        bool isOurs = true;
        try
        {
            await using SshConnection connection = await ConnectAsync(cancellationToken);
            await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);
            isOurs = await files.CreateDirectoryAsync(
                directory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                cancellationToken
            );
            Expect("directory created", true, isOurs);
            await TransferAsync(files, directory, cancellationToken);
        }
        catch when (isOurs)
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
            connection = await SshConnection.ConnectAsync(Options(arguments.Server, KnownHosts(), login), cancellationToken);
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

    // A login passes over an agent that does not answer and does not say so, so the agent is asked first.
    private static async Task RequireInAgentAsync(SshPublicKey key, CancellationToken cancellationToken)
    {
        IReadOnlyList<SshAgentIdentity> identities;
        try
        {
            await using SshAgentClient agent = await SshAgentClient.ConnectAsync(cancellationToken: cancellationToken);
            identities = await agent.GetIdentitiesAsync(cancellationToken);
        }
        catch (SshAgentException)
        {
            throw new ScenarioSkipped("no agent answers");
        }

        if (!identities.Any(identity => identity.Key == key))
        {
            throw new ScenarioSkipped("the agent does not have the key");
        }
    }

    private string RequirePassword() =>
        password ?? throw new ScenarioSkipped($"no password in {SampleArguments.PasswordVariable}");

    private async Task<SshPublicKey> ReadPublicKeyAsync(CancellationToken cancellationToken)
    {
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(arguments.KeyFile, cancellationToken: cancellationToken);
        return key.PublicKey;
    }

    // Without a prompt it refuses every host that the file does not know.
    private KnownHostsVerifier KnownHosts() => new(new KnownHostsFile(arguments.KnownHosts));

    private SshPublicKeyAuthentication KeyFile() => new([arguments.KeyFile]);

    private SshConnectionOptions Options(RemoteEndpoint server, IHostKeyVerifier verifier, SshAuthenticationMethod login) =>
        new(server.Host, arguments.User, verifier) { Port = server.Port, Authentication = [login] };

    private Task<SshConnection> ConnectAsync(CancellationToken cancellationToken) =>
        SshConnection.ConnectAsync(Options(arguments.Server, KnownHosts(), KeyFile()), cancellationToken);

    private async Task ExpectUserAsync(SshConnection connection, CancellationToken cancellationToken)
    {
        SshCommandResult result = await connection.RunCommandAsync("id -un", cancellationToken: cancellationToken);
        Expect("user", arguments.User + "\n", Encoding.UTF8.GetString(result.StandardOutput.Span));
    }

    // Removes what a failed scenario has left on the server. The connection and the time of the scenario may be what failed, so
    // it has its own, and it says nothing: the first failure is the one to report.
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
        catch (Exception error) when (error is RemoteException or OperationCanceledException) { }
    }

    // Gives a known_hosts file that is not there yet, in a folder that is deleted afterwards.
    private static async Task WithNewFileAsync(Func<KnownHostsFile, Task> runAsync)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory(TemporaryName);
        try
        {
            await runAsync(new KnownHostsFile(Path.Combine(folder.FullName, "known_hosts")));
        }
        finally
        {
            folder.Delete(recursive: true);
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

    // Gives one answer to every question about a host key, and keeps what the questions were about.
    private sealed class Prompt(HostKeyAnswer answer)
    {
        private readonly List<HostKeyStatus> _asked = [];

        public string Questions => string.Join(", ", _asked);

        public ValueTask<HostKeyAnswer> AskAsync(HostKeyPrompt question, CancellationToken cancellationToken)
        {
            _asked.Add(question.Status);
            return ValueTask.FromResult(answer);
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
