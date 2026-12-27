using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The files that an Include names, and what the limits say to them.
public sealed class SshConfigurationIncludeTests
{
    // Each file sends a variable of its own name, so the names tell which files were read, in which order.
    [Fact]
    public async Task An_Include_reads_the_files_its_paths_match_in_ordinal_order()
    {
        string[] files =
        [
            "/home/alice/.ssh/conf.d/b",
            "/home/alice/.ssh/conf.d/a",
            "/home/alice/.ssh/conf.d/B",
            "/home/alice/.ssh/conf.d/10",
            "/home/alice/.ssh/conf.d/9",
            "/home/alice/.ssh/conf.d/.hidden",
            "/home/alice/.ssh/conf.d/a]",
            "/home/alice/.ssh/one/config",
            "/home/alice/.ssh/two/config",
            "/home/alice/more",
            "/srv/ssh/web",
        ];
        (string Paths, string Expected)[] rows =
        [
            ("conf.d/a", "conf.d/a"),
            ("conf.d/*", "conf.d/10 conf.d/9 conf.d/B conf.d/a conf.d/a] conf.d/b"),
            ("conf.d/.*", "conf.d/.hidden"),
            ("conf.d/?", "conf.d/9 conf.d/B conf.d/a conf.d/b"),
            ("conf.d/[ab]", "conf.d/a conf.d/b"),
            ("conf.d/[a-z]", "conf.d/a conf.d/b"),
            ("conf.d/[!a-z]", "conf.d/9 conf.d/B"),
            ("conf.d/[^a-z]", "conf.d/9 conf.d/B"),
            ("conf.d/[0-9]*", "conf.d/10 conf.d/9"),
            ("conf.d/a[]]", "conf.d/a]"),
            ("conf.d/[.]hidden", ""),
            ("conf.d/A", ""),
            ("*/config", "one/config two/config"),
            ("*/*[!.d]", "conf.d/10 conf.d/9 conf.d/B conf.d/a conf.d/a] conf.d/b one/config two/config"),
            ("t?o/con*", "two/config"),
            ("/srv/ssh/web", "/srv/ssh/web"),
            ("/srv/*/w*", "/srv/ssh/web"),
            ("~/more", "/home/alice/more"),
            ("~/.ssh/conf.d/a", "conf.d/a"),
            ("conf.d/b conf.d/a", "conf.d/b conf.d/a"),
            ("\"conf.d/a\" 'conf.d/b' # conf.d/9", "conf.d/a conf.d/b"),
            ("nothing", ""),
            ("nothing/* conf.d/a", "conf.d/a"),
            ("conf.d", ""),
            // Tokens and variables.
            ("/srv/ssh/%h", "/srv/ssh/web"),
            ("/srv/ssh/%n", "/srv/ssh/web"),
            ("%d/more", "/home/alice/more"),
            ("${WHERE}/web", "/srv/ssh/web"),
            ("${PART}/a", "conf.d/a"),
        ];
        List<string> wrong = [];
        foreach ((string paths, string expected) in rows)
        {
            var machine = new FakeMachine($"Include {paths}");
            machine.Variables["WHERE"] = "/srv/ssh";
            machine.Variables["PART"] = "conf.d";
            foreach (string file in files)
            {
                machine.Write(file, $"SendEnv {Name(file)}");
            }

            string read = string.Join(' ', Values(await machine.EvaluateAsync(), "SendEnv"));
            if (read != expected)
            {
                wrong.Add($"Include {paths} reads <{read}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));

        static string Name(string file)
        {
            const string folder = "/home/alice/.ssh/";
            return file.StartsWith(folder, StringComparison.Ordinal) ? file[folder.Length..] : file;
        }
    }

    [Fact]
    public async Task An_included_file_starts_in_the_state_of_its_block_and_ends_with_its_own()
    {
        var machine = new FakeMachine(
            """
            Host web
            Include inner
            Port 23
            Host other
            Include outer
            """
        );
        machine.Write("/home/alice/.ssh/inner", "User bob\nHost other\nPort 24\nTag red");
        machine.Write("/home/alice/.ssh/outer", "Tag blue\nHost web\nHostKeyAlias a\nMatch all\nHashKnownHosts yes");
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["User bob", "Port 23"], Show(read));
        Assert.Equal(("/home/alice/.ssh/inner", 1), (read.Directives[0].File, read.Directives[0].Line));
    }

    [Fact]
    public async Task A_relative_path_starts_beside_the_first_file()
    {
        var machine = new FakeMachine("Include deep/one", "Include deep/three");
        machine.Write("/home/alice/.ssh/deep/one", "Include deep/two");
        machine.Write("/home/alice/.ssh/deep/two", "User bob");
        machine.Write("/etc/ssh/deep/three", "Include four");
        machine.Write("/etc/ssh/four", "Port 23");
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["User bob", "Port 23"], Show(read));
        Assert.Equal([true, false], read.Directives.Select(static one => one.IsFromUserFile).ToArray());

        // Every file but one that the application named is checked before it is read.
        Assert.All(machine.Opened, static one => Assert.True(one.IsGuarded));
        Assert.Equal(6, machine.Opened.Count);
    }

    // Where a file lies says nothing of whose it is.
    [Fact]
    public async Task A_file_belongs_to_whoever_includes_it_at_every_depth()
    {
        var machine = new FakeMachine(
            "SendEnv a\nInclude /etc/ssh/one\nSendEnv d",
            "SendEnv e\nInclude /home/alice/.ssh/three\nSendEnv h"
        );
        machine.Write("/etc/ssh/one", "SendEnv b\nInclude /etc/ssh/two");
        machine.Write("/etc/ssh/two", "Match all\nSendEnv c");
        machine.Write("/home/alice/.ssh/three", "SendEnv f\nInclude /home/alice/.ssh/four");
        machine.Write("/home/alice/.ssh/four", "Host web\nSendEnv g");

        SshHostConfiguration read = await machine.EvaluateAsync();

        Assert.Equal(["a", "b", "c", "d", "e", "f", "g", "h"], Values(read, "SendEnv"));
        Assert.Equal(
            ["a", "b", "c", "d"],
            read.Directives.Where(one => one.IsFromUserFile).Select(one => one.Arguments[0]).ToArray()
        );
    }

    // The two sides may share a file, and each has its own lines of it then.
    [Fact]
    public async Task A_file_that_both_sides_include_is_the_users_one_time_and_the_systems_the_other()
    {
        var machine = new FakeMachine("Host db\nInclude /srv/shared", "Include /srv/shared");
        machine.Write("/srv/shared", "RequiredRSASize 1024");

        Assert.True(Assert.Single((await machine.EvaluateAsync("db")).Directives).IsFromUserFile);
        Assert.False(Assert.Single((await machine.EvaluateAsync()).Directives).IsFromUserFile);
    }

    [Fact]
    public async Task Only_a_file_of_the_user_has_a_home_directory()
    {
        var machine = new FakeMachine("", "\nInclude ~/more");
        Assert.StartsWith($"{SystemFile} line 2: ", await machine.FailAsync(), StringComparison.Ordinal);

        machine.Write(SystemFile, "Include more");
        machine.Write("/etc/ssh/more", "Host other\nInclude ~bob/x");
        Assert.StartsWith("/etc/ssh/more line 2: ", await machine.FailAsync(), StringComparison.Ordinal);
    }

    // A variable may hold the `~`, for ssh looks for that last.
    [Fact]
    public async Task A_variable_may_hold_the_home_directory_of_an_Include()
    {
        (string Path, string Expected)[] rows =
        [
            ("${TILDE}/more", "User bob"),
            ("${MORE}", "User bob"),
            ("${TILDE}bob/more", "!Include ${TILDE}bob/more"),
        ];
        foreach ((string path, string expected) in rows)
        {
            FakeMachine machine = Make($"Include {path}");
            SshHostConfiguration read = await machine.EvaluateAsync();
            Assert.Equal([expected], Show(read).Concat(ShowNotApplied(read)).ToArray());
        }

        // Still a file of the system has none.
        Assert.StartsWith(
            $"{SystemFile} line 1: ",
            await Make("", "Include ${TILDE}/more").FailAsync(),
            StringComparison.Ordinal
        );

        static FakeMachine Make(params string[] files)
        {
            var machine = files.Length == 1 ? new FakeMachine(files[0]) : new FakeMachine(files[0], files[1]);
            machine.Variables["TILDE"] = "~";
            machine.Variables["MORE"] = "~/more";
            machine.Write("/home/alice/more", "User bob");
            return machine;
        }
    }

    // The name of the host's key is another one here than in the other options: the alias as it is written, or the host that is
    // in effect at the line.
    [Fact]
    public async Task The_name_of_the_key_in_an_Include_is_that_of_ssh()
    {
        (string Lines, string Expected)[] rows =
        [
            ("Include hosts/%k", "User web"),
            ("Hostname real\nInclude hosts/%k", "User real"),
            ("Include hosts/%k\nHostname real", "User web"),
            ("Hostname real\nHostKeyAlias Key\nInclude hosts/%k", "User Key"),
        ];
        foreach ((string lines, string expected) in rows)
        {
            var machine = new FakeMachine(lines);
            foreach (string name in new[] { "web", "real", "Key", "key" })
            {
                machine.Write($"/home/alice/.ssh/hosts/{name}", $"User {name}");
            }

            Assert.Contains(expected, Show(await machine.EvaluateAsync()));
        }
    }

    [Fact]
    public async Task An_Include_whose_path_cannot_be_told_is_left_out_and_reported_once()
    {
        var machine = new FakeMachine(
            """
            Include ${NOPE}/a more
            Include %x
            Include ~bob/.ssh/config
            Match final
            Host other
            Include ${NOPE}
            """
        );
        machine.Write("/home/alice/.ssh/more", "User bob");
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["User bob"], Show(read));
        Assert.Equal(["!Include ${NOPE}/a|more", "!Include %x", "!Include ~bob/.ssh/config"], ShowNotApplied(read));
        Assert.Contains("NOPE", read.NotApplied[0].Reason, StringComparison.Ordinal);
        Assert.Contains("%x", read.NotApplied[1].Reason, StringComparison.Ordinal);
    }

    // The host comes from whoever asks for it, a link for instance. It names one file and does not search for others.
    [Fact]
    public async Task A_host_or_a_user_with_a_wildcard_picks_no_file()
    {
        SshConfigurationQuery[] queries = [new("*"), new("w?b"), new("[vw]eb"), new("[::1]"), new("web") { UserName = "*" }];
        foreach (SshConfigurationQuery query in queries)
        {
            string token = query.UserName is null ? "%h" : "%r";
            var machine = new FakeMachine($"Include hosts/{token}\nInclude hosts/x{token} hosts/all\n");
            machine.Write("/home/alice/.ssh/hosts/web", "User bob");
            machine.Write("/home/alice/.ssh/hosts/xweb", "User bob");
            machine.Write("/home/alice/.ssh/hosts/1", "User bob");
            machine.Write("/home/alice/.ssh/hosts/all", "Port 23");

            SshHostConfiguration read = await machine.EvaluateAsync(query);

            Assert.Equal(["Port 23"], Show(read));
            Assert.Equal([$"!Include hosts/{token}", $"!Include hosts/x{token}|hosts/all"], ShowNotApplied(read));
            Assert.Contains(token, read.NotApplied[0].Reason, StringComparison.Ordinal);
            Assert.Equal(3, machine.Opened.Count);
        }
    }

    [Fact]
    public async Task A_search_ends_when_it_is_cancelled()
    {
        using var source = new CancellationTokenSource();
        List<string> listed = [];
        var machine = new FakeMachine("Include */*");
        machine.Machine = machine.Machine with
        {
            ListDirectory = directory =>
            {
                listed.Add(directory);
                source.Cancel();
                return ["a", "b"];
            },
        };
        var configuration = new SshConfiguration { Machine = machine.Machine };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            configuration.EvaluateHereAsync(new SshConfigurationQuery("web"), source.Token)
        );

        Assert.Equal(["/home/alice/.ssh/"], listed);
    }

    [Fact]
    public async Task A_file_that_includes_itself_ends_at_a_limit()
    {
        var machine = new FakeMachine("Include config");
        Assert.Contains("MaxConfigurationDepth is 16", await machine.FailAsync(), StringComparison.Ordinal);

        // Two at a time come to the number of files long before that.
        machine.Write(UserFile, "Include config\nInclude config");
        machine.Limits = new RemoteLimits { MaxConfigurationFiles = 20, MaxConfigurationDepth = 30 };
        Assert.Contains("MaxConfigurationFiles is 20", await machine.FailAsync(), StringComparison.Ordinal);
        Assert.Equal(17 + 21, machine.Opened.Count);
    }

    [Fact]
    public async Task Each_limit_lets_through_what_it_says_and_no_more()
    {
        // Files in files: the first has the depth 0.
        FakeMachine machine = Chain(3);
        machine.Limits = new RemoteLimits { MaxConfigurationDepth = 3 };
        Assert.Equal(["User bob"], Show(await machine.EvaluateAsync()));
        machine.Limits = new RemoteLimits { MaxConfigurationDepth = 2 };
        Assert.StartsWith(
            "/home/alice/.ssh/2 line 1: MaxConfigurationDepth is 2;",
            await machine.FailAsync(),
            StringComparison.Ordinal
        );

        // Four files, and one that does not exist.
        machine.Limits = new RemoteLimits { MaxConfigurationFiles = 4 };
        Assert.Equal(["User bob"], Show(await machine.EvaluateAsync()));
        machine.Limits = new RemoteLimits { MaxConfigurationFiles = 3 };
        Assert.Contains("MaxConfigurationFiles is 3", await machine.FailAsync(), StringComparison.Ordinal);

        // A pattern that finds too many.
        machine = new FakeMachine("Include many/*") { Limits = new RemoteLimits { MaxConfigurationFiles = 3 } };
        foreach (int file in Enumerable.Range(0, 4))
        {
            machine.Write(string.Create(CultureInfo.InvariantCulture, $"/home/alice/.ssh/many/{file}"), "");
        }

        Assert.StartsWith($"{UserFile} line 1: MaxConfigurationFiles is 3;", await machine.FailAsync(), StringComparison.Ordinal);

        // The bytes of a line, comments too.
        machine = new FakeMachine("User b\u00FC") { Limits = new RemoteLimits { MaxConfigurationLineLength = 8 } };
        Assert.Equal(["User b\u00FC"], Show(await machine.EvaluateAsync()));
        machine.Write(UserFile, "\n#23456789");
        Assert.StartsWith(
            $"{UserFile} line 2: MaxConfigurationLineLength is 8;",
            await machine.FailAsync(),
            StringComparison.Ordinal
        );

        // The bytes of one pass over all files.
        machine = new FakeMachine("User bob\n", "Port 23\n") { Limits = new RemoteLimits { MaxConfigurationLength = 17 } };
        Assert.Equal(["User bob", "Port 23"], Show(await machine.EvaluateAsync()));
        machine.Write(UserFile, "User bob\nMatch final");
        machine.Limits = new RemoteLimits { MaxConfigurationLength = 28 };
        Assert.Equal(["User bob", "Port 23"], Show(await machine.EvaluateAsync()));
        machine.Limits = new RemoteLimits { MaxConfigurationLength = 27 };
        Assert.StartsWith($"{SystemFile}: MaxConfigurationLength is 27;", await machine.FailAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_directory_that_cannot_be_read_fails_with_its_line()
    {
        var failure = new UnauthorizedAccessException("no");
        var machine = new FakeMachine("\nInclude conf.d/*");
        machine.Machine = machine.Machine with { ListDirectory = _ => throw failure };
        SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() => machine.EvaluateAsync());
        Assert.StartsWith($"{UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        Assert.Same(failure, error.InnerException);
    }

    [Fact]
    public async Task A_path_of_Windows_has_two_separators_and_a_drive()
    {
        var machine = new FakeMachine();
        machine.Machine = machine.Machine with
        {
            Home = @"C:\Users\me",
            SystemDirectory = @"C:\ProgramData\ssh",
            IsWindows = true,
        };
        machine.Write(
            @"C:\Users\me\.ssh\config",
            """
            Include conf.d\one
            Include D:/more
            Include ~\two
            Include C:three
            IdentityFile ~\.ssh\%n
            """
        );
        machine.Write(@"C:\Users\me\.ssh\conf.d\one", "SendEnv one");
        machine.Write("D:/more", "SendEnv more");
        machine.Write(@"C:\Users\me\two", "SendEnv two");
        machine.Write(@"C:\ProgramData\ssh\ssh_config", "Include four");
        machine.Write(@"C:\ProgramData\ssh\four", "SendEnv four");
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["one", "more", "two", "four"], Values(read, "SendEnv"));
        Assert.Equal([@"C:\Users\me\.ssh\web"], Values(read, "IdentityFile"));
    }

    // A user's file that includes 1, which includes 2, and so on. The last one names a user.
    private static FakeMachine Chain(int length)
    {
        var machine = new FakeMachine("Include 1");
        for (int file = 1; file <= length; file++)
        {
            machine.Write(
                string.Create(CultureInfo.InvariantCulture, $"/home/alice/.ssh/{file}"),
                file < length ? string.Create(CultureInfo.InvariantCulture, $"Include {file + 1}") : "User bob"
            );
        }

        return machine;
    }
}
