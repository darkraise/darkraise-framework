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

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_finds_a_host_in_the_same_lines()
    {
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

    // ssh looks for an authority and for a revoked key under the name with the port first, and then without it.
    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_finds_a_host_in_the_same_marked_lines()
    {
        string[] lists =
        [
            $"@cert-authority {Host}",
            "@cert-authority *",
            $"@cert-authority *.example.org,!{Host}",
            $"@cert-authority [{Host}]:2222",
            "@cert-authority [*.example.org]:22??",
            $"@cert-authority {HashedHost}",
            $"@cert-authority {HashedHostOn2222}",
            $"@cert-authority #,{Host}",
            $"  @cert-authority {Host}",
            "@cert-authority  ,HOST.Example.ORG",
            "@cert-authority 2001:db8::1",
            $"@cert-authority @revoked {Host}",
            $"@revoked @cert-authority {Host}",
            $"@Cert-Authority {Host}",
            $"@cert-authority: {Host}",
            $"#@cert-authority {Host}",
            $"@revoked {Host}",
            $"@revoked #,{Host}",
            $"@revoked [{Host}]:2222",
            Host,
        ];
        KnownHostsFile file = _folder.Write(string.Concat(lists.Select((hosts, line) => $"{hosts} {KeyOf(line)}\n")));
        SshPublicKey[] keys = [.. lists.Select((_, line) => Key(KeyOf(line)))];

        List<string> wrong = [];
        foreach (string host in new[] { Host, "other.example.org" })
        {
            (string Marker, string Fingerprint)[] bare = await FindLinesAsync(new RemoteEndpoint(host, 22));
            (string Marker, string Fingerprint)[] withPort = await FindLinesAsync(new RemoteEndpoint(host, 2222));
            await CompareAsync(new RemoteEndpoint(host, 22), bare);
            await CompareAsync(new RemoteEndpoint(host, 2222), [.. bare, .. withPort]);
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));

        async Task CompareAsync(RemoteEndpoint endpoint, (string Marker, string Fingerprint)[] found)
        {
            var finding = new KnownHostsFileFinding(endpoint, offered: null);
            await file.ReadAsync(finding, Token);
            string authorities = InOrder(finding.Authorities);
            string revoked = InOrder(keys.Where(key => finding.WhereRevoked(key) is not null));
            string theirAuthorities = InOrder(keys.Where(key => found.Contains(("CA", key.Fingerprint))));
            string theirRevoked = InOrder(keys.Where(key => found.Contains(("REVOKED", key.Fingerprint))));
            if (authorities != theirAuthorities || revoked != theirRevoked)
            {
                wrong.Add($"{endpoint}: ssh-keygen finds the authorities {theirAuthorities} and revoked {theirRevoked}, ");
                wrong.Add($"and this side {authorities} and {revoked}");
            }
        }

        // The lines that hold the keys, counted from 1.
        string InOrder(IEnumerable<SshPublicKey> some) =>
            string.Join(' ', some.Select(key => Array.IndexOf(keys, key) + 1).Order());
    }

    [Fact(Timeout = 60_000)]
    public async Task Each_side_finds_the_names_that_the_other_hashed()
    {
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
        LimitedProgramResult hashed = await RunAsync("-H", "-f", _folder.FilePath);
        Assert.True(hashed.ExitCode == 0, hashed.Text);
        Assert.DoesNotContain("example", _folder.Read(), StringComparison.Ordinal);
        foreach (RemoteEndpoint endpoint in endpoints)
        {
            Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(endpoint, Key(New), Token));
        }
    }

    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_reads_an_edited_file_as_this_side_does()
    {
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

    // ssh writes a host under the name that -G shows. It connects to nothing for that, and -F none has it read no configuration.
    [Fact(Timeout = 60_000)]
    public async Task Ssh_writes_an_address_as_this_side_does()
    {
        LimitedProgram ssh = LimitedProgram.Require("ssh");
        string[] addresses =
        [
            "2001:DB8:0:0::1",
            "::ffff:c000:201",
            "::ffff:0:c000:201",
            "fe80::5efe:c000:201",
            "2001:db8:1:2:0:5efe:c000:201",
            "64:ff9b::192.0.2.1",
        ];
        string[] theirs = await Task.WhenAll(addresses.Select(WrittenAsync));
        string[] ours = [.. addresses.Select(address => KnownHostsFileName.Of(new RemoteEndpoint(address, 22)).Text)];
        Assert.Equal(theirs, ours);

        async Task<string> WrittenAsync(string address)
        {
            LimitedProgramResult shown = await ssh.RunAsync([], ["-F", "none", "-G", address]);
            const string Name = "hostname ";
            string[] lines = shown.Text.Split('\n', StringSplitOptions.TrimEntries);
            return Assert.Single(lines, line => line.StartsWith(Name, StringComparison.Ordinal))[Name.Length..];
        }
    }

    private static string KeyOf(int line)
    {
        // An Ed25519 key of 32 equal bytes, in the wire form that the blob of a line has.
        byte[] blob = [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32, .. Enumerable.Repeat((byte)line, 32)];
        return $"ssh-ed25519 {Convert.ToBase64String(blob)}";
    }

    // The fingerprints of the keys in the lines without a marker that ssh-keygen finds a host in.
    private async Task<string[]> FindAsync(RemoteEndpoint endpoint) =>
        [.. (await FindLinesAsync(endpoint)).Where(line => line.Marker.Length == 0).Select(line => line.Fingerprint)];

    // The lines that ssh-keygen finds a host in. For each it prints `# Host NAME found: line NUMBER MARKER`, the marker being CA,
    // REVOKED or nothing, and behind it `NAME TYPE FINGERPRINT COMMENT`.
    private async Task<(string Marker, string Fingerprint)[]> FindLinesAsync(RemoteEndpoint endpoint)
    {
        string name = endpoint.Port == 22 ? endpoint.Host : $"[{endpoint.Host}]:{endpoint.Port}";
        // The search itself lowers no letters before it hashes. ssh does that before it looks.
        LimitedProgramResult found = await RunAsync("-l", "-F", name.ToLowerInvariant(), "-f", _folder.FilePath);
        string[] lines = found.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length % 2 == 0, found.Text);
        return
        [
            .. lines
                .Chunk(2)
                .Where(pair => pair[0].StartsWith("# Host ", StringComparison.Ordinal))
                .Select(pair => (string.Join(' ', pair[0].Split(' ').Skip(6)), pair[1].Split(' ')[2])),
        ];
    }

    private static Task<LimitedProgramResult> RunAsync(params string[] arguments) =>
        LimitedProgram.Require("ssh-keygen").RunAsync([], arguments);
}
