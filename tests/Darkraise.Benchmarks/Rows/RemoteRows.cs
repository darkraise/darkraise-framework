using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Benchmarks;

// The Remote module's side of the remote.* rows, over its public API: the units of work and the forced algorithms of
// tools/benchmarks/openssh_bench.py against the same server, which the one input, the connection file, describes.
internal static class RemoteRows
{
    public const string ConnectEd25519Id = "remote.connect-ed25519";
    public const string ConnectMlKemId = "remote.connect-mlkem";
    public const string DownloadAes256GcmId = "remote.sftp-download-aes256gcm";
    public const string UploadAes256GcmId = "remote.sftp-upload-aes256gcm";
    public const string DownloadChaCha20Id = "remote.sftp-download-chacha20";
    public const string UploadChaCha20Id = "remote.sftp-upload-chacha20";
    public const string KeystrokeId = "remote.keystroke";
    public const string ChannelsId = "remote.channels";
    public const string RekeyCurve25519Id = "remote.rekey-curve25519";
    public const string RekeyMlKemId = "remote.rekey-mlkem";
    public const string RekeyNistP256Id = "remote.rekey-nistp256";

    // What the files of a pass are called in the scratch folder, in front of what tells them apart.
    private const string OutputPrefix = "managed-";

    // The rows that move data report their allocations for each so many bytes, which is what one packet carries at most.
    private const double PacketData = 32 * 1024;

    // The reference has RekeyLimit=1M. It is the least that the options take.
    private const long RekeyBytes = 1024 * 1024;

    private static readonly byte[] LineEnd = [(byte)'\n'];

    // A pass connects so many times, one after another: check the host key, log in, run true, disconnect.
    public static async Task<RowResult> ConnectAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int connections = DriverRows.Option(options, "connections");
        SshKeyExchangeAlgorithm kex = KeyExchange(options);
        using JsonDocument file = ConnectionFile(inputs);
        SshConnectionInfo? last = null;
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                warmup,
                passes,
                null,
                async () =>
                {
                    for (int i = 0; i < connections; i++)
                    {
                        last = await ConnectOnceAsync(ConnectionOptions(file.RootElement, kex)).ConfigureAwait(false);
                    }
                }
            )
            .ConfigureAwait(false);
        return Measured(
            timed,
            Checksum(Encoding.ASCII.GetBytes(NegotiatedNames(last!))),
            (double)timed.AllocatedBytes / ((long)passes * connections)
        );
    }

    // A pass connects, moves the payload from the server into a new file, and disconnects.
    public static Task<RowResult> DownloadAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) =>
        TransferAsync(
            inputs,
            options,
            warmup,
            passes,
            static (files, payload, arrived) => files.DownloadFileAsync(payload, arrived)
        );

    // The same to the server, which is on this machine: both ways end in a file that this process can read.
    public static Task<RowResult> UploadAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) =>
        TransferAsync(
            inputs,
            options,
            warmup,
            passes,
            static (files, payload, arrived) => files.UploadFileAsync(payload, arrived)
        );

    // A pass writes so many single bytes, each after the echo of the one before it, into a terminal that was opened before the
    // timing. The echo is the kernel's.
    public static async Task<RowResult> KeystrokeAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int roundTrips = DriverRows.Option(options, "roundTrips");
        using JsonDocument file = ConnectionFile(inputs);
        byte[] sent = [.. Enumerable.Range(0, roundTrips).Select(i => (byte)('a' + (i % 26)))];
        byte[] echoed = new byte[roundTrips];

        // A canonical line ends at 4,096 bytes and a terminal passes no end of input on: hence -icanon, and a command that ends
        // by itself behind the last byte of all passes.
        long total = ((long)warmup + passes) * roundTrips;
        string command = string.Create(
            CultureInfo.InvariantCulture,
            $"stty -icanon; echo ready; exec head -c {total} >/dev/null"
        );
        SshConnection connection = await SshConnection.ConnectAsync(ConnectionOptions(file.RootElement)).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            SshShell shell = await connection.OpenShellAsync(new SshShellOptions { Command = command }).ConfigureAwait(false);
            await using (shell.ConfigureAwait(false))
            {
                await ExpectReadyAsync(shell).ConfigureAwait(false);
                TimedPasses timed = await BenchProtocol
                    .TimeAsync(warmup, passes, null, () => EchoEachAsync(shell, sent, echoed))
                    .ConfigureAwait(false);
                if (await shell.ReadAsync(new byte[1]).ConfigureAwait(false) != 0)
                {
                    throw new InvalidOperationException("the terminal wrote more than the echoes");
                }

                RequireSuccess(command, await shell.Completion.ConfigureAwait(false));
                return Measured(timed, Checksum(echoed), (double)timed.AllocatedBytes / ((long)passes * roundTrips));
            }
        }
    }

    // A pass runs so many commands at once on a connection that was made before the timing, each with its output in a file.
    public static async Task<RowResult> ChannelsAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        string[] outputs = new string[DriverRows.Option(options, "channels")];
        int length = DriverRows.Option(options, "bytes");
        using JsonDocument file = ConnectionFile(inputs);
        string payload = Text(file.RootElement, "payload");
        string command = string.Create(CultureInfo.InvariantCulture, $"head -c {length} {payload}");
        string scratch = Text(file.RootElement, "scratch");
        int pass = 0;
        SshConnection connection = await SshConnection.ConnectAsync(ConnectionOptions(file.RootElement)).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            try
            {
                TimedPasses timed = await BenchProtocol
                    .TimeAsync(
                        warmup,
                        passes,
                        () =>
                        {
                            RemoveOutputs(scratch);
                            for (int channel = 0; channel < outputs.Length; channel++)
                            {
                                outputs[channel] = OutputPath(scratch, $"{pass}-{channel}");
                            }

                            pass++;
                            return Task.CompletedTask;
                        },
                        () => Task.WhenAll(outputs.Select(path => RunIntoFileAsync(connection, command, path, length)))
                    )
                    .ConfigureAwait(false);
                byte[] expected = StartOf(payload, length);
                if (!outputs.All(path => File.ReadAllBytes(path).AsSpan().SequenceEqual(expected)))
                {
                    throw new InvalidOperationException("a command gave something else than the payload");
                }

                return Measured(
                    timed,
                    DigestOf(outputs)[..16],
                    timed.AllocatedBytes / (length / PacketData * outputs.Length * passes)
                );
            }
            finally
            {
                RemoveOutputs(scratch);
            }
        }
    }

    // On a command that was started before the timing a pass so many times writes a line and reads what the command answers. That
    // is as much as the keys are kept for, so both sides replace them once a turn.
    public static Task<RowResult> RekeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => RekeyAsync(inputs, options, warmup, passes, RekeyBytes);

    internal static async Task<RowResult> RekeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        long rekeyAfterBytes
    )
    {
        int turns = DriverRows.Option(options, "turns");
        int turnBytes = DriverRows.Option(options, "turnBytes");
        SshKeyExchangeAlgorithm kex = KeyExchange(options);
        using JsonDocument file = ConnectionFile(inputs);
        byte[] arrived = new byte[turnBytes];
        string payload = Text(file.RootElement, "payload");
        string command = string.Create(CultureInfo.InvariantCulture, $"while read -r _; do head -c {turnBytes} {payload}; done");
        TimedPasses? timed = null;
        await OnSourceAsync(
                null,
                async source =>
                    timed = await BenchProtocol
                        .TimeAsync(warmup, passes, null, () => TakeTurnsAsync(source, turns, arrived))
                        .ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        if (!arrived.AsSpan().SequenceEqual(StartOf(payload, turnBytes)))
        {
            throw new InvalidOperationException("a turn gave something else than the payload");
        }

        // One pass more, untimed and on a connection of its own, whose log tells of each exchange: else a row whose keys stay the
        // same would time plain data and nobody would see it. The end of the command comes behind the last turn's exchange. The line
        // of a turn can leave before the offer of new keys: the old ones then carry a part of its answer, and the next exchange
        // comes a turn later.
        var exchanges = new KeyExchangeCounter();
        await OnSourceAsync(exchanges, source => TakeTurnsAsync(source, turns, arrived)).ConfigureAwait(false);
        if (exchanges.Later * 2 < turns)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"{exchanges.Later} key exchanges in a pass of {turns} turns")
            );
        }

        return Measured(timed!, Checksum(arrived), (double)timed!.AllocatedBytes / ((long)passes * turns));

        async Task OnSourceAsync(ISimpleLogger? logger, Func<SshCommand, Task> work)
        {
            SshConnectionOptions settings = ConnectionOptions(file.RootElement, kex);
            settings.RekeyAfterBytes = rekeyAfterBytes;
            settings.Logger = logger;
            SshConnection connection = await SshConnection.ConnectAsync(settings).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                SshCommand source = await connection.StartCommandAsync(command).ConfigureAwait(false);
                await using (source.ConfigureAwait(false))
                {
                    await source.StandardError.DisposeAsync().ConfigureAwait(false);
                    await work(source).ConfigureAwait(false);

                    // The end of its input ends the command.
                    await source.StandardInput.DisposeAsync().ConfigureAwait(false);
                    if (await source.StandardOutput.ReadAsync(new byte[1]).ConfigureAwait(false) != 0)
                    {
                        throw new InvalidOperationException("the command wrote more than it was asked for");
                    }

                    RequireSuccess(command, await source.Completion.ConfigureAwait(false));
                }
            }
        }
    }

    private static RowResult Measured(TimedPasses timed, string checksum, double allocBytesPerOp) =>
        new(timed.PassesMs, checksum, null, allocBytesPerOp)
        {
            CpuSecondsPerPass = timed.CpuTime.TotalSeconds / timed.PassesMs.Length,
        };

    private static async Task<SshConnectionInfo> ConnectOnceAsync(SshConnectionOptions options)
    {
        SshConnection connection = await SshConnection.ConnectAsync(options).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            SshCommandResult result = await connection.RunCommandAsync("true").ConfigureAwait(false);
            RequireSuccess("true", result.Exit);
            return connection.Info;
        }
    }

    private static async Task<RowResult> TransferAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        Func<SftpClient, string, string, Task> move
    )
    {
        SshCipherAlgorithm cipher = Cipher(options);
        using JsonDocument file = ConnectionFile(inputs);
        string payload = Text(file.RootElement, "payload");
        string scratch = Text(file.RootElement, "scratch");
        string arrived = "";
        int pass = 0;
        try
        {
            TimedPasses timed = await BenchProtocol
                .TimeAsync(
                    warmup,
                    passes,
                    () =>
                    {
                        RemoveOutputs(scratch);
                        arrived = OutputPath(scratch, $"{pass}");
                        pass++;
                        return Task.CompletedTask;
                    },
                    () => TransferOnceAsync(ConnectionOptions(file.RootElement, cipher: cipher), move, payload, arrived)
                )
                .ConfigureAwait(false);
            string digest = DigestOf(arrived);
            if (digest != Text(file.RootElement, "payloadSha256"))
            {
                throw new InvalidOperationException("the file that arrived is not the payload");
            }

            return Measured(timed, digest[..16], timed.AllocatedBytes / (new FileInfo(arrived).Length / PacketData * passes));
        }
        finally
        {
            RemoveOutputs(scratch);
        }
    }

    private static async Task TransferOnceAsync(
        SshConnectionOptions options,
        Func<SftpClient, string, string, Task> move,
        string payload,
        string arrived
    )
    {
        SshConnection connection = await SshConnection.ConnectAsync(options).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            SftpClient files = await SftpClient.OpenAsync(connection).ConfigureAwait(false);
            await using (files.ConfigureAwait(false))
            {
                await move(files, payload, arrived).ConfigureAwait(false);
            }
        }
    }

    // Reads the first line of the terminal, which ends every line with two bytes. Until it is there, stty may not have run.
    private static async Task ExpectReadyAsync(SshShell shell)
    {
        byte[] line = new byte["ready\r\n".Length];
        int length = 0;
        while (length < line.Length)
        {
            int read = await shell.ReadAsync(line.AsMemory(length)).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (!line.AsSpan(0, length).SequenceEqual("ready\r\n"u8))
        {
            throw new InvalidOperationException("the terminal's first line is not ready");
        }
    }

    private static async Task EchoEachAsync(SshShell shell, byte[] sent, byte[] echoed)
    {
        for (int i = 0; i < sent.Length; i++)
        {
            await shell.WriteAsync(sent.AsMemory(i, 1)).ConfigureAwait(false);
            int read = await shell.ReadAsync(echoed.AsMemory(i, 1)).ConfigureAwait(false);
            if (read == 0 || echoed[i] != sent[i])
            {
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"byte {i} came back as another one, or not at all")
                );
            }
        }
    }

    private static async Task RunIntoFileAsync(SshConnection connection, string command, string path, int length)
    {
        SshCommand running = await connection.StartCommandAsync(command).ConfigureAwait(false);
        await using (running.ConfigureAwait(false))
        {
            // Nobody reads this output, and its bytes would hold up the other one.
            await running.StandardError.DisposeAsync().ConfigureAwait(false);
            long written;
            var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, useAsync: true);
            await using (file.ConfigureAwait(false))
            {
                await running.StandardOutput.CopyToAsync(file).ConfigureAwait(false);
                written = file.Position;
            }

            RequireSuccess(command, await running.Completion.ConfigureAwait(false));
            if (written != length)
            {
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"a command gave {written} bytes and not {length}")
                );
            }
        }
    }

    private static async Task TakeTurnsAsync(SshCommand source, int turns, byte[] arrived)
    {
        for (int turn = 0; turn < turns; turn++)
        {
            await source.StandardInput.WriteAsync(LineEnd).ConfigureAwait(false);
            await source.StandardOutput.ReadExactlyAsync(arrived).ConfigureAwait(false);
        }
    }

    private static void RequireSuccess(string command, TerminalExit exit)
    {
        if (exit.ExitCode != 0)
        {
            throw new InvalidOperationException("the command " + command + " ended with " + exit);
        }
    }

    // What both sides force where the options of the row name nothing else. The key is given by its path because ssh, too, reads
    // the file at each connect.
    private static SshConnectionOptions ConnectionOptions(
        JsonElement file,
        SshKeyExchangeAlgorithm kex = SshKeyExchangeAlgorithm.Curve25519Sha256,
        SshCipherAlgorithm cipher = SshCipherAlgorithm.Aes256Gcm
    ) =>
        new(
            Text(file, "host"),
            Text(file, "user"),
            new KnownHostsVerifier(new KnownHostsFile(Text(file, "knownHosts"))) { ReadOnlyFiles = [] }
        )
        {
            Port = file.GetProperty("port").GetInt32(),
            Authentication = [new SshPublicKeyAuthentication([Text(file, "keyFile")])],
            Algorithms = new SshAlgorithms
            {
                KeyExchanges = [kex],
                HostKeys = [SshSignatureAlgorithm.Ed25519],
                Ciphers = [cipher],
            },
            KeepAliveInterval = TimeSpan.Zero,
        };

    private static string NegotiatedNames(SshConnectionInfo info) =>
        SshAlgorithms.NameOf(info.KeyExchange)
        + "\n"
        + SshAlgorithms.NameOf(info.HostKeyAlgorithm)
        + "\n"
        + SshAlgorithms.NameOf(info.CipherToClient)
        + "\n"
        + SshAlgorithms.NameOf(info.CipherToServer)
        + "\n";

    private static SshKeyExchangeAlgorithm KeyExchange(string options) =>
        Named<SshKeyExchangeAlgorithm>(options, "kex", "a key exchange method", SshAlgorithms.NameOf);

    private static SshCipherAlgorithm Cipher(string options) =>
        Named<SshCipherAlgorithm>(options, "cipher", "a cipher", SshAlgorithms.NameOf);

    private static T Named<T>(string options, string name, string what, Func<T, string> nameOf)
        where T : struct, Enum
    {
        using JsonDocument document = JsonDocument.Parse(options);
        if (document.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
        {
            foreach (T algorithm in Enum.GetValues<T>())
            {
                if (value.ValueEquals(nameOf(algorithm)))
                {
                    return algorithm;
                }
            }
        }

        throw new BenchUsageException("option " + name + " must be the wire name of " + what);
    }

    private static JsonDocument ConnectionFile(IReadOnlyList<byte[]> inputs)
    {
        if (inputs.Count != 1)
        {
            throw new BenchUsageException("a remote row takes one input, the connection file");
        }

        return DriverRows.Parse(inputs[0]);
    }

    private static string Text(JsonElement file, string name) => file.GetProperty(name).GetString()!;

    private static string OutputPath(string scratch, string name) => Path.Combine(scratch, OutputPrefix + name);

    // The folder is in memory, which the files of all passes of two sides would fill. An unfinished transfer begins with the
    // name of its target, so it goes with them.
    private static void RemoveOutputs(string scratch)
    {
        foreach (string path in Directory.GetFiles(scratch, OutputPrefix + "*"))
        {
            File.Delete(path);
        }
    }

    private static string DigestOf(params ReadOnlySpan<string> paths)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] block = new byte[1024 * 1024];
        foreach (string path in paths)
        {
            using FileStream file = File.OpenRead(path);
            int read = file.Read(block);
            while (read > 0)
            {
                hash.AppendData(block, 0, read);
                read = file.Read(block);
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // The server is on this machine, so its payload is a file that this process can read.
    private static byte[] StartOf(string payload, int length)
    {
        byte[] start = new byte[length];
        using FileStream file = File.OpenRead(payload);
        file.ReadExactly(start);
        return start;
    }

    private static string Checksum(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..16];

    // Counts the exchanges of one connection in its log, which has a line for each at the level of debugging.
    private sealed class KeyExchangeCounter : ISimpleLogger
    {
        private int _count;

        // Behind the first, which every connection begins with.
        public int Later => Volatile.Read(ref _count) - 1;

        public string CategoryName => "";

        public bool IsEnabled(LogLevel level) => level == LogLevel.Debug;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (message.EndsWith(" has new keys.", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.MessageTemplate, logEvent.Exception);
    }
}
