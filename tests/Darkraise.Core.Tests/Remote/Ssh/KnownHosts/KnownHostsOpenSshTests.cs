using System.Diagnostics;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// The user's own OpenSSH reads and writes the same file: ssh-keygen -F says which lines it finds a host in, and -H hashes the
// names of a file.
public sealed class KnownHostsOpenSshTests : IDisposable
{
    private const string Host = "host.example.org";

    // ssh-keygen takes a fraction of a second. The limit ends one that waits for something.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static readonly string? SshKeygen = FindSshKeygen();

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_finds_a_host_in_the_same_lines()
    {
        Assert.SkipWhen(SshKeygen is null, "ssh-keygen is not on PATH.");
        // Each line gets a key of its own, whose fingerprint tells the line.
        string[] lists =
        [
            Host,
            "HOST.Example.ORG",
            "a.example.org,host.example.org,192.0.2.1",
            ",,host.example.org,,",
            "[host.example.org]:2222",
            "[host.example.org]:22",
            "*",
            "*.example.org",
            "*.EXAMPLE.org",
            "[*.example.org]:22??",
            "[*]:*",
            "hos?.example.org",
            "host?.example.org",
            "**h*t*.org",
            "?",
            "*.example.org,!host.example.org",
            "!HOST.example.org,*.example.org",
            "*.example.org,!!host.example.org",
            "*.example.org,!",
            "!other.example.org",
            "2001:db8::1",
            "2001:DB8::1",
            "[2001:db8::1]:2222",
            HashedHost,
            HashedHostOn2222,
            HashedHost + ",*",
            "*," + HashedHost,
            "|1|AAECAwQFBgcICQoLDA0ODxAREg==|oZb1eXg6DD0iRZHttvrIuH3iuXE=",
            "|1|AAECAwQFBgcICQoLDA0ODxAREhM=",
            "  \thost.example.org",
            "#host.example.org",
            "@other host.example.org",
            "@revoked @revoked host.example.org",
            "",
        ];
        KnownHostsFile file = _folder.Write(string.Concat(lists.Select((hosts, line) => $"{hosts} {KeyOf(line)}\n")));

        RemoteEndpoint[] endpoints =
        [
            new(Host, 22),
            new(Host, 2222),
            new("other.example.org", 22),
            new("2001:db8::1", 22),
            new("2001:db8::1", 2222),
        ];
        string[][] found = await Task.WhenAll(endpoints.Select(FindAsync));

        List<string> wrong = [];
        for (int i = 0; i < endpoints.Length; i++)
        {
            string theirs = string.Join('\n', found[i]);
            string ours = string.Join('\n', (await file.GetKeysAsync(endpoints[i], Token)).Select(key => key.Fingerprint));
            if (theirs != ours)
            {
                wrong.Add($"{endpoints[i]}: ssh-keygen finds\n{theirs}\nand this side\n{ours}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact(Timeout = 60_000)]
    public async Task Each_side_finds_the_names_that_the_other_hashed()
    {
        Assert.SkipWhen(SshKeygen is null, "ssh-keygen is not on PATH.");
        var file = new KnownHostsFile(_folder.FilePath);
        RemoteEndpoint[] endpoints = [new(Host, 22), new("HOST.example.org", 2222), new("2001:db8::1", 22)];
        foreach (RemoteEndpoint endpoint in endpoints)
        {
            await file.AddAsync(endpoint, Key(New), hashHost: true, Token);
        }

        string[][] found = await Task.WhenAll(endpoints.Select(FindAsync));
        Assert.All(found, fingerprints => Assert.Equal([NewFingerprint], fingerprints));

        // Theirs: a list of names becomes a line for each.
        _folder.Write($"{Host},[{Host}]:2222,2001:db8::1 {New}\n");
        (int exitCode, string output) = await RunAsync("-H", "-f", _folder.FilePath);
        Assert.True(exitCode == 0, output);
        Assert.DoesNotContain("example", _folder.Read(), StringComparison.Ordinal);
        foreach (RemoteEndpoint endpoint in endpoints)
        {
            Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(endpoint, Key(New), Token));
        }
    }

    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_reads_an_edited_file_as_this_side_does()
    {
        Assert.SkipWhen(SshKeygen is null, "ssh-keygen is not on PATH.");
        KnownHostsFile file = _folder.Write($"*.example.org {Old}\r\nhost.example.org,#,other.example.org {Third}");
        var host = new RemoteEndpoint(Host, 22);
        var other = new RemoteEndpoint("other.example.org", 22);
        string[] before = await FindAsync(other);
        Assert.Equal(2, before.Length);

        await file.AddAsync(host, Key(New), hashHost: false, Token);

        string[][] added = await Task.WhenAll(FindAsync(host), FindAsync(other));
        Assert.Equal([NewFingerprint], added[0]);
        Assert.Equal(before, added[1]);
        await file.RemoveAsync(host, Token);
        string[][] removed = await Task.WhenAll(FindAsync(host), FindAsync(other));
        Assert.Empty(removed[0]);
        Assert.Equal(before, removed[1]);
    }

    private static string KeyOf(int line)
    {
        // An Ed25519 key of 32 equal bytes, in the wire form that the blob of a line has.
        byte[] blob = [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32, .. Enumerable.Repeat((byte)line, 32)];
        return $"ssh-ed25519 {Convert.ToBase64String(blob)}";
    }

    // The fingerprints of the keys in the lines that ssh-keygen finds a host in, those with a marker left out. For each line it
    // prints `# Host NAME found: line NUMBER MARKER`, and behind it `NAME TYPE FINGERPRINT COMMENT`.
    private async Task<string[]> FindAsync(RemoteEndpoint endpoint)
    {
        string name = endpoint.Port == 22 ? endpoint.Host : $"[{endpoint.Host}]:{endpoint.Port}";
        // The search itself lowers no letters before it hashes. ssh does that before it looks.
        (_, string output) = await RunAsync("-l", "-F", name.ToLowerInvariant(), "-f", _folder.FilePath);
        string[] lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length % 2 == 0, output);
        return
        [
            .. lines
                .Chunk(2)
                .Where(pair => char.IsAsciiDigit(pair[0][^1]) && pair[0].StartsWith("# Host ", StringComparison.Ordinal))
                .Select(pair => pair[1].Split(' ')[2]),
        ];
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(SshKeygen!, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(Limit);
        try
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, await output + await error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(Limit, CancellationToken.None);
            }
        }
    }

    private static string? FindSshKeygen()
    {
        string name = OperatingSystem.IsWindows() ? "ssh-keygen.exe" : "ssh-keygen";
        string[] folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries
        );
        return folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }
}
