using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// PuTTY's own Pageant with one key, started for a test on GitHub's runner and ended with it. A computer has one Pageant for each
// user, so the tests that start it stand in one collection.
[Experimental("DRREMOTE001")]
internal sealed class RunningPageant : IAsyncDisposable
{
    public const string Collection = "Pageant";

    // The two files hold the same key, and the second asks for a passphrase.
    public const string PlainKey = "Key.PuTTY3.Ed25519.ppk";
    public const string EncryptedKey = "Key.PuTTY3.Ed25519.Encrypted.Argon2id.12345.ppk";

    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(5);

    private readonly Process _process;
    private readonly DirectoryInfo _folder;

    private RunningPageant(Process process, DirectoryInfo folder, SshPublicKey key)
    {
        _process = process;
        _folder = folder;
        Key = key;
    }

    public SshPublicKey Key { get; }

    // Pageant as it is reached by its pipe alone, and by its window alone: the other way fails the test.
    public static PageantConnector Pipe { get; } =
        new(
            PageantPipes.Find,
            static () => throw new InvalidOperationException("The window was looked for."),
            PageantWindow.Send
        );

    public static PageantConnector Window { get; } =
        new(static () => [], static () => PageantWindow.Find("Pageant", "Pageant"), PageantWindow.Send);

    // Returns once Pageant lists the key, which comes after its pipe. `{0}` in an argument is the folder of the test.
    public static async Task<RunningPageant> StartAsync(
        string keyFile,
        CancellationToken cancellationToken,
        params string[] arguments
    )
    {
        await WaitForTheEndOfTheLastOneAsync(cancellationToken);
        byte[] content = ReadKeyFile(keyFile);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-pageant-");
        string path = Path.Combine(folder.FullName, "key.ppk");
        await File.WriteAllBytesAsync(path, content, cancellationToken);
        string[] all =
        [
            .. arguments.Select(argument => argument.Replace("{0}", folder.FullName, StringComparison.Ordinal)),
            path,
        ];
        Process process =
            Process.Start(new ProcessStartInfo(Path.Combine(RunnerMachine.Programs, "pageant.exe"), all))
            ?? throw new InvalidOperationException("Pageant did not start.");
        var pageant = new RunningPageant(process, folder, PublicKeyOf(content));
        try
        {
            await pageant.WaitForKeyAsync(cancellationToken);
            return pageant;
        }
        catch
        {
            await pageant.DisposeAsync();
            throw;
        }
    }

    public static async Task<IReadOnlyList<SshAgentIdentity>> ListAsync(
        SshAgentConnector connector,
        CancellationToken cancellationToken
    )
    {
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(connector, null, cancellationToken);
        return await client.GetIdentitiesAsync(cancellationToken);
    }

    public string PathOf(string name) => Path.Combine(_folder.FullName, name);

    // Ends the process that StartAsync started and no other, and returns when it is gone.
    public void End()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        Assert.True(_process.WaitForExit(StartLimit), "Pageant did not end.");
    }

    public async ValueTask DisposeAsync()
    {
        using (_process)
        {
            if (!_process.HasExited)
            {
                _process.Kill();
            }

            await _process.WaitForExitAsync(CancellationToken.None).WaitAsync(StartLimit, CancellationToken.None);
        }

        _folder.Delete(recursive: true);
    }

    // Windows was seen to list the pipe of a Pageant for a moment after its process had ended. One that stays is a Pageant that
    // no test has started, or one that was not ended.
    private static async Task WaitForTheEndOfTheLastOneAsync(CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        while (PageantPipes.Find() is { Count: > 0 } pipes)
        {
            Assert.True(
                Stopwatch.GetElapsedTime(start) < EndLimit,
                $"Before the start there is still {string.Join(", ", pipes)}; processes of Pageant: "
                    + $"[{string.Join(", ", Process.GetProcessesByName("pageant").Select(static process => process.Id))}]."
            );
            await Task.Delay(10, cancellationToken);
        }
    }

    private async Task WaitForKeyAsync(CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        string seen = "nothing";
        while (Stopwatch.GetElapsedTime(start) < StartLimit)
        {
            if (_process.HasExited)
            {
                throw new InvalidOperationException($"Pageant ended with {_process.ExitCode} before it had its key.");
            }

            try
            {
                IReadOnlyList<SshAgentIdentity> keys = await ListAsync(Pipe, cancellationToken)
                    .WaitAsync(StartLimit, cancellationToken);
                if (keys.Any(key => key.Key.Fingerprint == Key.Fingerprint))
                {
                    return;
                }

                seen = $"{keys.Count} keys";
            }
            catch (RemoteException error)
            {
                seen = error.ToString();
            }

            await Task.Delay(50, cancellationToken);
        }

        throw new InvalidOperationException($"Pageant had no key after {StartLimit.TotalSeconds} s: {seen}.");
    }

    // PuTTYgen's own files, from the vectors of the module (origin and licence stand there).
    private static byte[] ReadKeyFile(string name)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Darkraise Framework.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        string path = Path.Combine(root.FullName, "tests", "assets", "verification", "remote-vectors", "ppk.json");
        using JsonDocument vectors = JsonDocument.Parse(File.ReadAllBytes(path));
        return vectors
            .RootElement.GetProperty("files")
            .EnumerateArray()
            .Single(file => file.GetProperty("name").GetString() == name)
            .GetProperty("content")
            .GetBytesFromBase64();
    }

    // The lines behind "Public-Lines: <their number>" are the key's blob.
    private static SshPublicKey PublicKeyOf(byte[] file)
    {
        string[] lines = Encoding.ASCII.GetString(file).Split('\n', StringSplitOptions.TrimEntries);
        int at = Array.FindIndex(lines, static line => line.StartsWith("Public-Lines: ", StringComparison.Ordinal));
        int count = int.Parse(lines[at]["Public-Lines: ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        return SshPublicKey.Parse($"ssh-ed25519 {string.Concat(lines.Skip(at + 1).Take(count))}");
    }
}
