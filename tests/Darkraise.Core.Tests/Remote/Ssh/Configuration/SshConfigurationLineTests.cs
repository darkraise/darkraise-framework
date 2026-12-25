using System.Text;
using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// How a line of a file is read: ssh_config(5), and what ssh -G of OpenSSH 10.6 makes of the same lines.
public sealed class SshConfigurationLineTests
{
    [Fact]
    public async Task A_line_is_a_keyword_and_its_arguments()
    {
        (string Line, string Expected)[] rows =
        [
            ("User bob", "User bob"),
            ("user bob", "User bob"),
            ("USER\tbob", "User bob"),
            ("  \t User \t bob \t ", "User bob"),
            ("User=bob", "User bob"),
            ("User = bob", "User bob"),
            ("User =\tbob", "User bob"),
            ("User bob\r", "User bob"),
            ("User bob\f", "User bob"),
            ("User bob # me", "User bob"),
            ("User bob #", "User bob"),
            ("User b#b", "User b#b"),
            // Quotes, which start and end anywhere.
            ("User \"bob\"", "User bob"),
            ("User\"bob\"", "User bob"),
            ("User='bob'", "User bob"),
            ("User b\"o\"b", "User bob"),
            ("User \"b o b\"", "User b o b"),
            ("User 'b # b'", "User b # b"),
            ("User '\"'\"'\"", "User \"'"),
            // A backslash.
            (@"User CORP\bob", @"User CORP\bob"),
            (@"User CORP\\bob", @"User CORP\bob"),
            (@"User b\ o\ b", "User b o b"),
            (@"User ""b\ b""", @"User b\ b"),
            (@"User ""b\""b""", "User b\"b"),
            (@"User b\""b", "User b\"b"),
            (@"User 'b\'b'", "User b'b"),
            (@"User bob\", @"User bob\"),
            (@"IdentityFile C:\Users\me\.ssh\id", @"IdentityFile C:\Users\me\.ssh\id"),
            // The rest of the line, whatever is in it.
            ("RemoteCommand echo \"it's\" # yes  ", "RemoteCommand echo \"it's\" # yes"),
            ("RemoteCommand = tmux a", "RemoteCommand tmux a"),
            ("ProxyJump a,b # c", "ProxyJump a,b"),
            ("ProxyJump a , b", "ProxyJump a,b"),
            // Several arguments.
            ("UserKnownHostsFile \"/a b\" /c /d # e", "UserKnownHostsFile /a b|/c|/d"),
            ("LocalForward 80 [::1]:22", "LocalForward 80|[::1]:22"),
            ("RekeyLimit 1G", "RekeyLimit 1G"),
            ("RekeyLimit 1G 1h", "RekeyLimit 1G|1h"),
            ("RemoteForward 1080", "RemoteForward 1080"),
            ("RemoteForward 80 a:22", "RemoteForward 80|a:22"),
        ];

        List<string> wrong = [];
        foreach ((string line, string expected) in rows)
        {
            string[] read = Show(await new FakeMachine($"# a comment\n\n{line}\n").EvaluateAsync());
            if (!read.SequenceEqual([expected]))
            {
                wrong.Add($"<{line}> is <{string.Join(" and ", read)}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_malformed_line_in_effect_fails_with_its_file_and_number()
    {
        string[] lines =
        [
            // A quote without an end.
            "User \"bob",
            "User bob'",
            "Host \"web",
            "SendEnv A 'B",
            // No argument, an empty one, one too many.
            "User",
            "User =",
            "User # bob",
            "User \"\"",
            "User a b",
            "User = = bob",
            "Compression",
            "LocalForward 80",
            "LocalForward 80 a:22 b",
            "RemoteForward 80 a:22 b",
            "RekeyLimit 1G 1h 1",
            "Host",
            "Host \"\"",
            "Match",
            "Match # all",
            "Include",
            "Include \"\"",
            "UserKnownHostsFile",
            "GlobalKnownHostsFile",
            "CanonicalDomains",
            "CanonicalizePermittedCNAMEs",
            "SendEnv",
            "SetEnv",
            "ProxyJump",
            "ProxyJump # a",
            "RemoteCommand",
            "ConnectTimeout 1 2",
            // No keyword.
            "= bob",
            "\"User\" bob",
            // A value that the evaluation needs and cannot read.
            "Port ssh",
            "Port 0",
            "Port 65536",
            "Port -1",
            "Port == 22",
            "SetEnv A",
            "SetEnv =1",
            "SendEnv A=1",
            "ProxyJump a,,b",
            "ProxyJump a:x",
            "ProxyJump a:0",
            "ProxyJump ::1",
            "ProxyJump @a",
            "ProxyJump a/22",
            "ProxyJump a b",
            "CanonicalizeHostname maybe",
            "CanonicalizeMaxDots some",
            "CanonicalizeFallbackLocal maybe",
            "CanonicalDomains none example.org",
            "CanonicalDomains a..b",
            "CanonicalDomains ../a",
            "CanonicalizePermittedCNAMEs none a:b",
            "CanonicalizePermittedCNAMEs a",
            "CanonicalizePermittedCNAMEs a:",
            "UserKnownHostsFile none /a",
            // Not text.
            "User b\0b",
        ];

        List<string> wrong = [];
        foreach (string line in lines)
        {
            Exception? error = await Record.ExceptionAsync(() => new FakeMachine($"\n{line}\nCompression yes").EvaluateAsync());
            if (
                error is not SshConfigurationException { IsTransient: false, Directives.Count: 0 }
                || !error.Message.StartsWith($"{UserFile} line 2: ", StringComparison.Ordinal)
            )
            {
                wrong.Add($"<{line}>: {error?.Message ?? "no failure"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // What stands behind the = may be a secret, and the message goes into logs.
    [Theory]
    [InlineData("SendEnv LANG TOKEN=hunter2", "TOKEN")]
    [InlineData("SendEnv \"A\e[2J=hunter2\"", @"A\u001B[2J")]
    [InlineData("SendEnv \"=hunter2\"", "SendEnv")]
    [InlineData("SetEnv \"=hunter2\"", "SetEnv")]
    public async Task The_value_of_a_variable_is_not_in_the_message(string line, string named)
    {
        string message = await new FakeMachine(line).FailAsync();

        Assert.Contains(named, message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", message, StringComparison.Ordinal);
        Assert.DoesNotContain("\e", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_malformed_line_of_a_block_that_does_not_hold_is_passed_over_unless_it_shapes_the_reading()
    {
        SshHostConfiguration read = await new FakeMachine(
            """
            Host other
              User "bob
              Port ssh
              NoSuchOption
            Host web
              User bob
            """
        ).EvaluateAsync();
        Assert.Equal(["User bob"], Show(read));
        Assert.Empty(read.NotApplied);

        string[] shaping = ["Host \"a", "Match user bob host", "Match host \"a", "Include \"a", "Include"];
        foreach (string line in shaping)
        {
            string message = await new FakeMachine($"Host other\n{line}\n").FailAsync();
            Assert.StartsWith($"{UserFile} line 2: ", message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_line_is_text_in_UTF8_and_a_comment_may_be_anything()
    {
        var machine = new FakeMachine();
        machine.Write(UserFile, [0xEF, 0xBB, 0xBF, .. "User b\u00FCrger\r\nPort 23"u8]);
        Assert.Equal(["User b\u00FCrger", "Port 23"], Show(await machine.EvaluateAsync()));

        // Latin-1, in a comment and in a block that does not hold, and then where it counts.
        machine.Write(UserFile, Encoding.Latin1.GetBytes("# b\u00FCrger\0\nHost other\nUser b\u00FCrger\n"));
        Assert.Empty(Show(await machine.EvaluateAsync()));
        machine.Write(UserFile, Encoding.Latin1.GetBytes("User b\u00FCrger\n"));
        Assert.StartsWith($"{UserFile} line 1: ", await machine.FailAsync(), StringComparison.Ordinal);

        // What Windows PowerShell writes with a `>`.
        machine.Write(UserFile, [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("User bob\r\n")]);
        Assert.StartsWith($"{UserFile} line 1: ", await machine.FailAsync(), StringComparison.Ordinal);
    }

    // A command is the text that a shell reads, so its quotes and its `#` are its own.
    [Fact]
    public async Task An_option_that_holds_a_command_takes_the_rest_of_its_line()
    {
        foreach (string name in (string[])["ProxyCommand", "KnownHostsCommand", "LocalCommand", "VersionAddendum"])
        {
            SshHostConfiguration read = await new FakeMachine($"{name} = a \"b  c\" 'd # e  \nUser bob").EvaluateAsync();
            SshUnappliedDirective left = Assert.Single(read.NotApplied);
            Assert.Equal((name, "a \"b  c\" 'd # e"), (left.Directive.Keyword, Assert.Single(left.Directive.Arguments)));
            Assert.Equal(["User bob"], Show(read));
        }
    }

    [Fact]
    public async Task An_older_name_of_an_option_is_the_option()
    {
        (string Older, string Name)[] applied =
        [
            ("ChallengeResponseAuthentication", "KbdInteractiveAuthentication"),
            ("SkeyAuthentication", "KbdInteractiveAuthentication"),
            ("TISAuthentication", "KbdInteractiveAuthentication"),
            ("DSAAuthentication", "PubkeyAuthentication"),
            ("PubkeyAcceptedKeyTypes", "PubkeyAcceptedAlgorithms"),
            ("IdentityFile2", "IdentityFile"),
        ];
        foreach ((string older, string name) in applied)
        {
            Assert.Equal([$"{name} yes"], Show(await new FakeMachine($"{older} yes").EvaluateAsync()));
        }

        (string Older, string Name)[] reported =
        [
            ("HostbasedKeyTypes", "HostbasedAcceptedAlgorithms"),
            ("KeepAlive", "TCPKeepAlive"),
            ("SmartcardDevice", "PKCS11Provider"),
        ];
        foreach ((string older, string name) in reported)
        {
            Assert.Equal([$"{name} yes"], ShowNotApplied(await new FakeMachine($"{older} yes").EvaluateAsync()));
        }

        // The first of the two wins, whatever each is called.
        SshHostConfiguration both = await new FakeMachine(
            "SkeyAuthentication no\nKbdInteractiveAuthentication yes"
        ).EvaluateAsync();
        Assert.Equal(["KbdInteractiveAuthentication no"], Show(both));
    }

    [Fact]
    public async Task A_message_escapes_what_it_quotes()
    {
        string message = await new FakeMachine("ProxyJump \u001B[2J:x").FailAsync();
        Assert.DoesNotContain("\u001B", message, StringComparison.Ordinal);
        Assert.Contains(@"\u001B[2J:x", message, StringComparison.Ordinal);

        SshHostConfiguration read = await new FakeMachine("RefuseConnection \u001B[2J").EvaluateAsync();
        SshUnappliedDirective refused = Assert.Single(read.NotApplied);
        Assert.Contains(@"\u001B[2J", refused.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001B", refused.Reason, StringComparison.Ordinal);
    }
}
