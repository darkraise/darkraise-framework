using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// Which line of which file is in effect for a host.
public sealed class SshConfigurationTests : IDisposable
{
    private readonly string _folder = Path.GetFullPath(Directory.CreateTempSubdirectory("darkraise-ssh-config-").FullName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Without_a_file_a_host_has_its_own_name_and_the_local_user()
    {
        var machine = new FakeMachine();
        machine.Delete(UserFile);
        SshHostConfiguration read = await machine.EvaluateAsync("Web");
        Assert.Equal("Web", read.OriginalHost);
        Assert.Equal("web", read.HostName);
        Assert.Equal("alice", read.UserName);
        Assert.Equal(22, read.Port);
        Assert.Empty(read.Directives);
        Assert.Empty(read.NotApplied);
        Assert.Equal([(UserFile, true), (SystemFile, true)], machine.Opened);
    }

    [Fact]
    public async Task The_first_value_wins_the_query_before_the_users_file_before_the_systems()
    {
        var machine = new FakeMachine(
            """
            Port 23
            Port 24
            Hostname one.example.org
            User bob
            """,
            """
            Hostname two.example.org
            User carol
            Compression yes
            """
        );
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(("one.example.org", "bob", 23), (read.HostName, read.UserName, read.Port));
        Assert.Equal(["Port 23", "Hostname one.example.org", "User bob"], Show(read));
        Assert.Equal((UserFile, 1), (read.Directives[0].File, read.Directives[0].Line));
        SshUnappliedDirective compression = Assert.Single(read.NotApplied);
        Assert.Equal((SystemFile, 3), (compression.Directive.File, compression.Directive.Line));

        read = await machine.EvaluateAsync(new SshConfigurationQuery("web") { UserName = "dave", Port = 25 });
        Assert.Equal(("one.example.org", "dave", 25), (read.HostName, read.UserName, read.Port));
        Assert.Equal(["Hostname one.example.org"], Show(read));
    }

    [Fact]
    public async Task Some_options_add_up_and_the_rest_does_not()
    {
        SshHostConfiguration read = await new FakeMachine(
            """
            IdentityFile /a
            IdentityFile /b
            IdentityFile /a
            CertificateFile /c
            CertificateFile /d
            CertificateFile /c
            LocalForward 80 a:22
            LocalForward 81 a:22
            LocalForward 80 a:22
            RemoteForward 80 a:22
            RemoteForward 1080
            DynamicForward 1080
            DynamicForward 1081
            UserKnownHostsFile /one
            UserKnownHostsFile /two
            SetEnv A=1 B=2 A=3
            SetEnv C=4
            """,
            "IdentityFile /e\nIdentityFile /b\nCertificateFile /f\nCertificateFile /d"
        ).EvaluateAsync();
        Assert.Equal(["/a", "/b", "/e"], Values(read, "IdentityFile"));
        Assert.Equal(["/c", "/d", "/f"], Values(read, "CertificateFile"));
        Assert.Equal(["80|a:22", "81|a:22"], Values(read, "LocalForward"));
        Assert.Equal(["80|a:22", "1080"], Values(read, "RemoteForward"));
        Assert.Equal(["1080", "1081"], Values(read, "DynamicForward"));
        Assert.Equal(["/one"], Values(read, "UserKnownHostsFile"));
        Assert.Equal(["A=1|B=2"], Values(read, "SetEnv"));
        Assert.Empty(read.NotApplied);
    }

    [Fact]
    public async Task SendEnv_adds_up_and_a_hyphen_takes_away()
    {
        (string Lines, string[] Expected)[] rows =
        [
            ("SendEnv A B\nSendEnv C", ["A|B", "C"]),
            ("SendEnv A B\nSendEnv B C", ["A|B", "C"]),
            ("SendEnv A B\nSendEnv A", ["A|B"]),
            ("SendEnv A B\nSendEnv -A", ["B"]),
            ("SendEnv LC_* LANG\nSendEnv -LC_?? -LA*", ["LC_*"]),
            ("SendEnv A* B -A? C", ["B|C"]),
            ("SendEnv A -* B", ["B"]),
            ("SendEnv -A\nSendEnv A", ["A"]),
            ("SendEnv a\nSendEnv -A", ["a"]),
            ("SendEnv A\nSendEnv -A", []),
            // The second pass reads the lines again.
            ("SendEnv A B\nSendEnv -A\nMatch final\nSendEnv C", ["B", "C"]),
        ];
        foreach ((string lines, string[] expected) in rows)
        {
            Assert.Equal(expected, Values(await new FakeMachine(lines).EvaluateAsync(), "SendEnv"));
        }
    }

    [Fact]
    public async Task A_jump_and_a_command_close_each_other_out()
    {
        (string Lines, string[] Applied, string[] NotApplied)[] rows =
        [
            ("ProxyJump a\nProxyCommand x", ["ProxyJump a"], []),
            ("ProxyCommand x\nProxyJump a", [], ["!ProxyCommand x"]),
            ("ProxyCommand none\nProxyJump a", ["ProxyCommand none"], []),
            ("ProxyCommand x\nProxyJump none", [], ["!ProxyCommand x"]),
            ("ProxyJump none\nProxyCommand x", ["ProxyJump none"], ["!ProxyCommand x"]),
            ("ProxyJump none\nProxyJump a", ["ProxyJump none"], []),
            ("ProxyJump NONE\nProxyCommand none", ["ProxyJump NONE", "ProxyCommand none"], []),
        ];
        foreach ((string lines, string[] applied, string[] notApplied) in rows)
        {
            SshHostConfiguration read = await new FakeMachine(lines).EvaluateAsync();
            Assert.Equal(applied, Show(read));
            Assert.Equal(notApplied, ShowNotApplied(read));
        }
    }

    [Fact]
    public async Task A_Host_line_holds_for_the_names_its_patterns_match()
    {
        (string Patterns, string Host, bool Holds)[] rows =
        [
            ("web", "web", true),
            ("web", "Web", false),
            ("Web", "web", false),
            ("web", "web2", false),
            ("other web", "web", true),
            ("*", "web", true),
            ("w*", "web", true),
            ("w?b", "web", true),
            ("w?", "web", false),
            ("*.example.org", "a.b.example.org", true),
            ("*.example.org", "example.org", false),
            ("* !web", "web", false),
            ("!web *", "web", false),
            ("!web *", "db", true),
            ("!web", "db", false),
            ("!w* web", "web", false),
            // A comma is a character like any other here.
            ("web,db", "web", false),
            ("\"web\"", "web", true),
            ("2001:db8::*", "2001:db8::1", true),
        ];
        List<string> wrong = [];
        foreach ((string patterns, string host, bool holds) in rows)
        {
            SshHostConfiguration read = await new FakeMachine($"Host {patterns}\nPort 23").EvaluateAsync(host);
            if (read.Port != (holds ? 23 : 22))
            {
                wrong.Add($"Host {patterns} for {host}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_block_ends_at_the_next_Host_or_Match_and_with_its_file()
    {
        SshHostConfiguration read = await new FakeMachine(
            """
            Host web
            Port 23
            Host other
            User bob
            Match all
            Tag blue
            Host other
            """,
            "User carol"
        ).EvaluateAsync();
        Assert.Equal(["Port 23", "Tag blue", "User carol"], Show(read));
    }

    [Fact]
    public async Task A_host_in_the_files_that_no_host_can_be_is_told_with_its_line()
    {
        string[] lines =
        [
            "Hostname -web",
            "Hostname a/../b",
            "Hostname a,b",
            "Hostname \"a b\"",
            "Hostname a:22",
            "Hostname \u202Eweb",
            "HostKeyAlias *",
            "HostKeyAlias a,b",
            "ProxyJump -web",
            "ProxyJump \"a|b\"",
            "ProxyJump -bob@web",
            "ProxyJump ../bob@web",
            "ProxyJump ssh://a%2Fb@web",
        ];
        foreach (string line in lines)
        {
            string message = await new FakeMachine($"\n\n{line}").FailAsync();
            Assert.StartsWith($"{UserFile} line 3: ", message, StringComparison.Ordinal);
        }

        // Where the line is not in effect it says nothing.
        Assert.Equal(["Hostname a"], Show(await new FakeMachine("Hostname a\nHostname a,b").EvaluateAsync()));
    }

    [Fact]
    public async Task A_named_file_has_to_exist_and_takes_the_place_of_both()
    {
        string user = Path.Combine(_folder, "config");
        string system = Path.Combine(_folder, "ssh_config");
        await File.WriteAllTextAsync(user, "Port 23", Token);

        SshHostConfiguration read = await new SshConfiguration(user).EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal(["Port 23"], Show(read));
        Assert.Equal(user, read.Directives[0].File);

        SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() =>
            new SshConfiguration(user, system).EvaluateAsync(new SshConfigurationQuery("web"), Token)
        );
        Assert.Contains(system, error.Message, StringComparison.Ordinal);

        await File.WriteAllTextAsync(system, "Port 24\nUser bob", Token);
        read = await new SshConfiguration(user, system).EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal(["Port 23", "User bob"], Show(read));

        // It is read again each time.
        await File.WriteAllTextAsync(user, "Port 25", Token);
        read = await new SshConfiguration(user).EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal(["Port 25"], Show(read));

        // A directory is no file.
        await Assert.ThrowsAsync<SshConfigurationException>(() =>
            new SshConfiguration(_folder).EvaluateAsync(new SshConfigurationQuery("web"), Token)
        );
    }

    [Fact]
    public async Task A_named_file_is_not_checked_and_what_it_includes_is()
    {
        string user = Path.Combine(_folder, "config");
        string system = Path.Combine(_folder, "ssh_config");
        var opened = new List<(string Path, bool IsGuarded)>();
        ConfigurationMachine machine = ConfigurationMachine.Current with
        {
            OpenFile = (path, isGuarded) =>
            {
                opened.Add((path, isGuarded));
                return path == user || path == system ? new MemoryStream([.. "Include /nowhere/more"u8]) : null;
            },
        };
        await new SshConfiguration(user, system) { Machine = machine }.EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal([(user, false), ("/nowhere/more", true), (system, false), ("/nowhere/more", true)], opened);
    }

    [Fact]
    public async Task A_file_that_exists_and_cannot_be_read_fails_with_the_systems_exception_inside()
    {
        Exception[] failures =
        [
            new UnauthorizedAccessException("no"),
            new SecurityException("no"),
            new IOException("no"),
            new NotSupportedException("no"),
            new InvalidOperationException("no"),
        ];
        foreach (Exception failure in failures)
        {
            var machine = new FakeMachine();
            machine.Machine = machine.Machine with { OpenFile = (_, _) => throw failure };
            SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() => machine.EvaluateAsync());
            Assert.Same(failure, error.InnerException);
            Assert.Contains(UserFile, error.Message, StringComparison.Ordinal);
            Assert.Contains(failure.GetType().Name, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Each_file_that_is_read_is_logged()
    {
        var machine = new FakeMachine("Include more nothing", "Port 23");
        machine.Write("/home/alice/.ssh/more", "User bob");
        await machine.EvaluateAsync();
        Assert.Equal(
            [$"Reading {UserFile} for web.", "Reading /home/alice/.ssh/more for web.", $"Reading {SystemFile} for web."],
            machine.Logger.Lines
        );
    }

    // A SetEnv may hold a password, and whoever rents the buffer next would read it.
    [Fact]
    public async Task The_buffer_that_a_file_is_read_into_is_cleared()
    {
        byte[] content = [.. "SetEnv PASSWORD=pr0b3-0f-th3-buff3r"u8];
        using var file = new LentBufferStream(content);
        var machine = new FakeMachine();
        machine.Machine = machine.Machine with { OpenFile = (path, _) => path == UserFile ? file : null };

        Assert.Equal(["PASSWORD=pr0b3-0f-th3-buff3r"], Values(await machine.EvaluateAsync(), "SetEnv"));

        Assert.NotEmpty(file.Lent);
        Assert.All(file.Lent, buffer => Assert.Equal(-1, buffer.AsSpan().IndexOf(content)));
    }

    [Fact]
    public async Task A_cancelled_evaluation_ends()
    {
        var machine = new FakeMachine("Port 23");
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var configuration = new SshConfiguration { Machine = machine.Machine };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            configuration.EvaluateAsync(new SshConfigurationQuery("web"), source.Token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            configuration.EvaluateHereAsync(new SshConfigurationQuery("web"), source.Token)
        );
        Assert.Empty(machine.Opened);
    }

    // Whoever opens a named pipe that nobody writes to waits for ever, and a file on a server that has gone holds up as long.
    [Fact(Timeout = 60_000)]
    public async Task A_cancelled_evaluation_ends_although_a_file_does_not_open()
    {
        CancellationToken token = Token;
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var machine = new FakeMachine();
        machine.Machine = machine.Machine with
        {
            OpenFile = (_, _) =>
            {
                opening.TrySetResult();
                opened.Task.Wait(token);
                return null;
            },
        };
        using var source = new CancellationTokenSource();
        Task<SshHostConfiguration> evaluation = new SshConfiguration { Machine = machine.Machine }.EvaluateAsync(
            new SshConfigurationQuery("web"),
            source.Token
        );
        try
        {
            await opening.Task.WaitAsync(token);
            Assert.False(evaluation.IsCompleted);

            await source.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => evaluation);
        }
        finally
        {
            opened.TrySetResult();
        }
    }

    // Each text is as long as the limits allow, and together they would keep a processor busy for hours.
    [Fact]
    public async Task Too_many_long_names_against_too_many_long_patterns_are_refused()
    {
        string name = new('a', 60_000);
        string pattern = new('?', 5_000);
        string sent = string.Join('\n', Enumerable.Range(0, 50).Select(static i => $"SendEnv {new string('a', 60_000 - i)}"));
        (string Lines, int Line)[] rows =
        [
            ($"{sent}\nSendEnv -{pattern[..100]}", 51),
            ($"IgnoreUnknown {name}\n{new string('x', 5_000)} 1", 2),
            ($"User {name}\nMatch user {pattern}", 2),
            ($"Tag {name}\nMatch tagged {pattern}", 2),
            ($"Include [{name[..30_000]}]", 1),
        ];
        string[] names = [.. Enumerable.Repeat(new string('b', 99), 100)];
        foreach ((string lines, int line) in rows)
        {
            var machine = new FakeMachine(lines);
            machine.Machine = machine.Machine with { ListDirectory = _ => names };
            Assert.Equal(
                $"{UserFile} line {line}: the files compare too many long names with too many long patterns.",
                await machine.FailAsync()
            );
        }
    }

    [Fact]
    public async Task A_file_with_hundreds_of_names_and_patterns_is_read()
    {
        string sent = string.Concat(
            Enumerable.Range(0, 300).Select(static i => string.Create(CultureInfo.InvariantCulture, $"SendEnv NAME_{i}\n"))
        );
        string taken = string.Concat(
            Enumerable.Range(0, 300).Select(static i => string.Create(CultureInfo.InvariantCulture, $"SendEnv -*_{i + 1}\n"))
        );
        Assert.Equal(["NAME_0"], Values(await new FakeMachine(sent + taken).EvaluateAsync(), "SendEnv"));
    }

    // The message goes into a log, and the value may be a password.
    [Fact]
    public async Task A_malformed_SetEnv_is_refused_without_its_value()
    {
        string message = await new FakeMachine("SetEnv A=1 hunter2").FailAsync();
        Assert.StartsWith($"{UserFile} line 1: SetEnv ", message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", message, StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_no_argument_is_refused()
    {
        Assert.Equal("userFile", Assert.Throws<ArgumentNullException>(() => new SshConfiguration(null!)).ParamName);
        Assert.Equal("userFile", Assert.Throws<ArgumentException>(() => new SshConfiguration("")).ParamName);
        Assert.Throws<ArgumentException>(() => new SshConfiguration("config", ""));
        Assert.Equal("Limits", Assert.Throws<ArgumentNullException>(() => new SshConfiguration { Limits = null! }).ParamName);
        Assert.Equal(
            "query",
            Assert.Throws<ArgumentNullException>(() => _ = new SshConfiguration().EvaluateAsync(null!, default)).ParamName
        );
    }

    // Keeps the buffers that it was read into.
    private sealed class LentBufferStream(byte[] content) : MemoryStream(content, writable: false)
    {
        public List<byte[]> Lent { get; } = [];

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Assert.True(MemoryMarshal.TryGetArray(buffer, out ArraySegment<byte> lent));
            Lent.Add(lent.Array!);
            return base.ReadAsync(buffer, cancellationToken);
        }
    }
}
