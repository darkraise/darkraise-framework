using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// What a write leaves of a file, and how it replaces it.
public sealed class KnownHostsFileWriteTests : IDisposable
{
    private const string Host = "host.example.org";

    private static readonly RemoteEndpoint Endpoint = new(Host, 22);

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Adding_a_key_replaces_the_hosts_other_keys_of_the_type_and_changes_nothing_else()
    {
        const string entry = $"{Host} {New}\n";
        (string Name, string Before, string After)[] rows =
        [
            ("an empty file", "", entry),
            ("another host", $"other.example.org {Old}\n", $"other.example.org {Old}\n{entry}"),
            ("a last line without its end", $"other.example.org {Old}", $"other.example.org {Old}\n{entry}"),
            (
                "lines that end in CR LF",
                $"# mine\r\n\r\nother.example.org {Old}\r\n",
                $"# mine\r\n\r\nother.example.org {Old}\r\n{entry}"
            ),
            (
                "another key of the type",
                $"# mine\n{Host} {Old} a comment\r\nother.example.org {Old}\n",
                $"# mine\n{entry}other.example.org {Old}\n"
            ),
            ("two other keys of the type", $"{Host} {Old}\n# between\n{Host} {Third}", $"{entry}# between\n"),
            ("keys of other types", $"{Host} {Rsa}\n{Host} {Ecdsa}\n", $"{Host} {Rsa}\n{Host} {Ecdsa}\n{entry}"),
            ("the key itself", $"{Host}  {New} a comment\r\n", $"{Host}  {New} a comment\r\n"),
            ("the key itself, by a wildcard", $"*.example.org {New}\n", $"*.example.org {New}\n"),
            ("the key itself, hashed", $"{HashedHost} {New}\n", $"{HashedHost} {New}\n"),
            ("the key itself and another", $"{Host} {Old}\n{Host} {New}\n", entry),
            (
                "a list",
                $"a.example.org,HOST.example.org,192.0.2.1\t{Old}  a comment\r\n",
                $"a.example.org,192.0.2.1\t{Old}  a comment\r\n{entry}"
            ),
            ("a wildcard", $" \t*.example.org {Old}\n", $" \t*.example.org,!{Host} {Old}\n{entry}"),
            ("a wildcard without its end", $"*.example.org {Old}", $"*.example.org,!{Host} {Old}\n{entry}"),
            ("a name and a wildcard", $"{Host},*.Example.org {Old}\n", $"*.Example.org,!{Host} {Old}\n{entry}"),
            ("a name and an exception", $"{Host},!other.example.org {Old}\n", entry),
            ("a name twice", $"{Host},{Host}, {Old}\n", entry),
            ("a hashed name", $"{HashedHost} {Old}\n", entry),
            ("another port", $"[{Host}]:2222 {Old}\n", $"[{Host}]:2222 {Old}\n{entry}"),
            ("a revocation", $"@revoked {Host} {Old}\n", $"@revoked {Host} {Old}\n{entry}"),
            ("an authority", $"@cert-authority *.example.org {Old}\n", $"@cert-authority *.example.org {Old}\n{entry}"),
            (
                "lines that cannot be read",
                $"{Host} ssh-ed25519 !!!!\n@other {Host} {Old}\n{Host}\n\n \t\n",
                $"{Host} ssh-ed25519 !!!!\n@other {Host} {Old}\n{Host}\n\n \t\n{entry}"
            ),
            ("bytes that are no text", "\u00FF\u0000\u0080 \u00C3\n", $"\u00FF\u0000\u0080 \u00C3\n{entry}"),
            // Without the empty pattern the line would turn into a comment, and the other host would be forgotten.
            (
                "a pattern that must not come first",
                $"{Host},#,other.example.org {Old}\n",
                $",#,other.example.org {Old}\n{entry}"
            ),
        ];

        List<string> wrong = [];
        foreach ((string name, string before, string after) in rows)
        {
            KnownHostsFile file = _folder.Write(before);
            string neighbours = Neighbours(file);

            await file.AddAsync(Endpoint, Key(New), hashHost: false, Token);

            Check(name, after, _folder.Read(), wrong);
            Check(name + ", neighbours", neighbours, Neighbours(file), wrong);
            Check(
                name + ", new key",
                nameof(HostKeyStatus.Trusted),
                $"{await file.LookupAsync(Endpoint, Key(New), Token)}",
                wrong
            );
            if (await file.LookupAsync(Endpoint, Key(Old), Token) == HostKeyStatus.Trusted)
            {
                wrong.Add($"{name}: the old key is still trusted");
            }

            await file.AddAsync(Endpoint, Key(New), hashHost: true, Token);
            Check(name + ", again", after, _folder.Read(), wrong);
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task Removing_a_host_takes_it_out_of_every_line_of_its_own()
    {
        // Null: the file stays as it is.
        (string Name, string Before, string? After, int Count)[] rows =
        [
            ("a host that is not known", $"other.example.org {Old}", null, 0),
            ("keys of every type", $"# mine\n{Host} {Old}\r\n{HashedHost} {Rsa}\n{Host} {Dss}\n", "# mine\n", 3),
            ("the last line", $"other.example.org {Old}\n{Host} {Old}", $"other.example.org {Old}\n", 1),
            ("a list", $"{Host},a.example.org {Old}\r\n", $"a.example.org {Old}\r\n", 1),
            ("a wildcard", $"* {Old}\n", $"*,!{Host} {Old}\n", 1),
            ("a wildcard with an exception", $"*,!other.example.org {Old}\n", $"*,!other.example.org,!{Host} {Old}\n", 1),
            ("an exception already", $"*,!{Host} {Old}\n", null, 0),
            ("another port", $"[{Host}]:2222 {Old}\n", null, 0),
            ("lines with a marker", $"@revoked {Host} {Old}\n@cert-authority * {Old}\n", null, 0),
            ("lines that cannot be read", $"{Host} {Old[..^4]}\n{Host}\n", null, 0),
            ("a hashed name behind this one", $"{Host},{HashedHost} {Old}\n", $",{HashedHost} {Old}\n", 1),
        ];

        List<string> wrong = [];
        foreach ((string name, string before, string? after, int count) in rows)
        {
            KnownHostsFile file = _folder.Write(before);
            string neighbours = Neighbours(file);

            int removed = await file.RemoveAsync(Endpoint, Token);

            Check(name, after ?? before, _folder.Read(), wrong);
            Check(name + ", lines", $"{count}", $"{removed}", wrong);
            Check(name + ", neighbours", neighbours, Neighbours(file), wrong);
            if ((await file.GetKeysAsync(Endpoint, Token)).Count != 0)
            {
                wrong.Add($"{name}: the host is still known");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_host_on_another_port_or_with_an_address_is_listed_as_openssh_does()
    {
        var file = new KnownHostsFile(_folder.FilePath);
        foreach (
            RemoteEndpoint endpoint in new RemoteEndpoint[]
            {
                new("HOST.Example.org", 2222),
                new("[2001:DB8:0:0::1]", 22),
                new("2001:db8::1", 2222),
                new("192.0.2.1", 22),
                new("[FE80:0::1%eth0]", 22),
            }
        )
        {
            await file.AddAsync(endpoint, Key(New), hashHost: false, Token);
        }

        string[] names = [$"[{Host}]:2222", "2001:db8::1", "[2001:db8::1]:2222", "192.0.2.1", "fe80::1%eth0"];
        Assert.Equal(string.Concat(names.Select(name => $"{name} {New}\n")), _folder.Read());
    }

    [Fact]
    public async Task A_hashed_entry_hides_the_name_under_a_salt_of_its_own()
    {
        var file = new KnownHostsFile(_folder.FilePath);
        RemoteEndpoint[] endpoints = [Endpoint, new(Host, 2222), new("other.example.org", 22)];
        foreach (RemoteEndpoint endpoint in endpoints)
        {
            await file.AddAsync(endpoint, Key(New), hashHost: true, Token);
        }

        string content = _folder.Read();
        string[] lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.All(lines, line => Assert.EndsWith($"= {New}", line, StringComparison.Ordinal));
        Assert.DoesNotContain("example", content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, lines.Select(line => line.Split('|')[2]).Distinct().Count());
        foreach (RemoteEndpoint endpoint in endpoints)
        {
            Assert.Equal([Key(New)], await file.GetKeysAsync(endpoint, Token));
        }
    }

    [Fact]
    public async Task A_file_that_holds_the_key_already_is_not_written()
    {
        KnownHostsFile file = _folder.Write($"*.example.org {New}\n");
        var past = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_folder.FilePath, past);

        await file.AddAsync(Endpoint, Key(New), hashHost: false, Token);
        await file.RemoveAsync(new RemoteEndpoint("host.example.com", 22), Token);

        Assert.Equal(past, File.GetLastWriteTimeUtc(_folder.FilePath));
    }

    [Fact]
    public async Task What_would_pass_a_limit_is_not_written()
    {
        // The exception that the wildcard gets, `,!host.example.org`, makes its line 18 characters longer.
        string content = $"*.example.org {Old}\n";
        int length = content.Length - 1;
        KnownHostsFile file = _folder.Write(content, new RemoteLimits { MaxKnownHostsLineLength = length + 17 });
        RemoteException error = await Assert.ThrowsAsync<RemoteException>(() => file.RemoveAsync(Endpoint, Token));
        Assert.False(error.IsTransient);
        Assert.StartsWith("MaxKnownHostsLineLength is ", error.Message, StringComparison.Ordinal);
        Assert.Equal(content, _folder.Read());

        file = _folder.Write(content, new RemoteLimits { MaxKnownHostsFileLength = content.Length + 100 });
        error = await Assert.ThrowsAsync<RemoteException>(() => file.AddAsync(Endpoint, Key(New), hashHost: false, Token));
        Assert.StartsWith("MaxKnownHostsFileLength is ", error.Message, StringComparison.Ordinal);
        Assert.Equal(content, _folder.Read());
        Assert.Equal(["known_hosts"], _folder.Names);

        file = _folder.Write(content, new RemoteLimits { MaxKnownHostsLineLength = length + 18 });
        Assert.Equal(1, await file.RemoveAsync(Endpoint, Token));
    }

    // Each object reads the file and replaces it: without the turns some of the keys would be lost, and on Windows a file that
    // somebody reads could not be replaced.
    [Fact(Timeout = 30_000)]
    public async Task Writes_and_reads_of_one_file_take_turns()
    {
        RemoteEndpoint[] endpoints = [.. Enumerable.Range(0, 16).Select(i => new RemoteEndpoint($"host{i}.example.org", 22))];

        await Task.WhenAll(
            endpoints.Select(endpoint =>
                Task.Run(
                    async () =>
                    {
                        var file = new KnownHostsFile(_folder.FilePath);
                        await file.AddAsync(endpoint, Key(New), hashHost: false, Token);
                        Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(endpoint, Key(New), Token));
                    },
                    Token
                )
            )
        );

        Assert.Equal(
            endpoints.Select(endpoint => $"{endpoint.Host} {New}").Order(StringComparer.Ordinal).ToArray(),
            _folder.Read().Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToArray()
        );
        Assert.Equal(["known_hosts"], _folder.Names);
    }

    [Fact]
    public async Task A_new_file_and_its_directory_are_for_their_owner_alone()
    {
        string directory = _folder.PathOf(".ssh");
        string path = Path.Combine(directory, "known_hosts");
        await new KnownHostsFile(path).AddAsync(Endpoint, Key(New), hashHost: false, Token);

        Assert.Equal($"{Host} {New}\n", File.ReadAllText(path));
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(owner, File.GetUnixFileMode(path));
            Assert.Equal(owner | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        }
    }

    [Fact]
    public async Task The_new_file_keeps_the_mode_of_the_old_one()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no file modes.");
            return;
        }

        const UnixFileMode mode =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherRead;
        KnownHostsFile file = _folder.Write("# mine\n");
        File.SetUnixFileMode(_folder.FilePath, mode);

        await file.AddAsync(Endpoint, Key(New), hashHost: false, Token);

        Assert.Equal(mode, File.GetUnixFileMode(_folder.FilePath));
        Assert.Equal($"# mine\n{Host} {New}\n", _folder.Read());
    }

    [Fact]
    public async Task A_symbolic_link_stays_and_the_file_it_names_is_replaced()
    {
        string target = _folder.PathOf("dotfiles");
        File.WriteAllText(target, $"other.example.org {Old}\n");
        try
        {
            File.CreateSymbolicLink(_folder.PathOf("between"), "dotfiles");
            File.CreateSymbolicLink(_folder.FilePath, "between");
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("This user may not make symbolic links.");
        }

        var file = new KnownHostsFile(_folder.FilePath);
        await file.AddAsync(Endpoint, Key(New), hashHost: false, Token);

        Assert.Equal("between", new FileInfo(_folder.FilePath).LinkTarget);
        Assert.Equal($"other.example.org {Old}\n{Host} {New}\n", File.ReadAllText(target));
        Assert.Equal(["between", "dotfiles", "known_hosts"], _folder.Names);
        Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(Endpoint, Key(New), Token));
    }

    // A rename does not ask for the right to write the file it replaces, so on Unix this is a rule of the module.
    [Fact(Timeout = 30_000)]
    public async Task A_read_only_file_is_left_alone()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Nothing is read-only to root.");
        string content = $"other.example.org {Old}\n";
        _folder.Write(content);
        File.SetAttributes(_folder.FilePath, FileAttributes.ReadOnly);
        try
        {
            var clock = new ManualClock();
            var file = new KnownHostsFile(_folder.FilePath) { Time = clock };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AdvanceUntilDoneAsync(file.AddAsync(Endpoint, Key(New), hashHost: false, Token), clock)
            );
        }
        finally
        {
            File.SetAttributes(_folder.FilePath, FileAttributes.Normal);
        }

        Assert.Equal(content, _folder.Read());
        Assert.Equal(["known_hosts"], _folder.Names);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_that_another_program_has_open_is_tried_again_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over an open file.");
        string content = $"other.example.org {Old}\n";
        var clock = new ManualClock();
        _folder.Write(content);
        var file = new KnownHostsFile(_folder.FilePath) { Time = clock };

        using (Open())
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                AdvanceUntilDoneAsync(file.AddAsync(Endpoint, Key(New), hashHost: false, Token), clock)
            );
        }

        Assert.Equal(content, _folder.Read());
        Assert.Equal(["known_hosts"], _folder.Names);

        Task adding;
        using (Open())
        {
            adding = file.AddAsync(Endpoint, Key(New), hashHost: false, Token);
            // Moves no time: it only waits until the first try has failed.
            await clock.AdvanceWhenArmedAsync(TimeSpan.Zero);
        }

        await AdvanceUntilDoneAsync(adding, clock);
        Assert.Equal(content + $"{Host} {New}\n", _folder.Read());
        Assert.Equal(["known_hosts"], _folder.Names);

        FileStream Open() => new(_folder.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    // The pauses between the tries pass on the manual clock, and only Windows has them.
    private static async Task AdvanceUntilDoneAsync(Task task, ManualClock clock)
    {
        while (!task.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, Token);
        }

        await task;
    }

    // What the file knows about every other host that the lines of these tests name.
    private string Neighbours(KnownHostsFile file)
    {
        RemoteEndpoint[] neighbours =
        [
            new(Host, 2222),
            new("other.example.org", 22),
            new("a.example.org", 22),
            new("192.0.2.1", 22),
            new("elsewhere.example.com", 22),
        ];
        byte[] content = File.ReadAllBytes(_folder.FilePath);
        List<string> known = [];
        foreach (RemoteEndpoint neighbour in neighbours)
        {
            var finding = new KnownHostsFileFinding(neighbour, Key(Old));
            finding.Read(content, file, Token);
            known.Add($"{neighbour}: {finding.Status}, {string.Join(", ", finding.Keys)}");
        }

        return string.Join('\n', known);
    }

    private static void Check(string name, string expected, string actual, List<string> wrong)
    {
        if (actual != expected)
        {
            wrong.Add($"{name}: expected\n{expected}\nbut found\n{actual}");
        }
    }
}
