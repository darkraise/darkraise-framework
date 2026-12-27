using Darkraise.Remote;
using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// What `%h`, `${NAME}` and `~` stand for: ssh_config(5), TOKENS and ENVIRONMENT VARIABLES.
public sealed class SshConfigurationTokenTests
{
    private const string Lines = """
        Hostname %h.example.org
        Port 2222
        User bob
        ProxyJump first,ops@gate:2200
        HostKeyAlias Web-Key

        """;

    [Fact]
    public async Task Each_option_takes_its_own_tokens()
    {
        // The hash is SHA-1 of desk.example.netweb.example.org2222bobgate, by Python's hashlib.
        const string Hash = "f35ff7fbb9ab13b7b9cd14c38a2cc3947513de9d";
        const string Sent = "%% %C %d %h %i %j %k %L %l %n %p %r %u";
        const string Read = $"% {Hash} /home/alice web.example.org 1000 gate web-key desk desk.example.net web 2222 bob alice";
        (string Line, string Keyword, string Expected)[] rows =
        [
            ($"RemoteCommand {Sent}", "RemoteCommand", Read),
            ("RemoteCommand %%h %%%h", "RemoteCommand", "%h %web.example.org"),
            ("RemoteCommand ${KEYS} ~ $ $x {}", "RemoteCommand", "${KEYS} ~ $ $x {}"),
            ($"IdentityFile \"/{Sent}\"", "IdentityFile", $"/{Read}"),
            ($"CertificateFile \"/{Sent}\"", "CertificateFile", $"/{Read}"),
            ($"IdentityAgent \"/{Sent}\"", "IdentityAgent", $"/{Read}"),
            ($"ForwardAgent \"/{Sent}\"", "ForwardAgent", $"/{Read}"),
            ($"UserKnownHostsFile \"/{Sent}\" /%h", "UserKnownHostsFile", $"/{Read}|/web.example.org"),
            ("GlobalKnownHostsFile ~/%h ${KEYS}", "GlobalKnownHostsFile", "/home/alice/%h|${KEYS}"),
            ($"SetEnv \"A={Sent}\" B%h=1 C=${{KEYS}} D=~", "SetEnv", $"A={Read}|B%h=1|C=/keys/%h|D=~"),
            // A `~` at the start alone, and before the tokens.
            ("IdentityFile ~/.ssh/%r@%h-%p", "IdentityFile", "/home/alice/.ssh/bob@web.example.org-2222"),
            ("IdentityFile ~", "IdentityFile", "/home/alice"),
            ("IdentityFile /a/~", "IdentityFile", "/a/~"),
            ("IdentityFile ${HOME_OF_KEYS}/a", "IdentityFile", "~/a"),
            ("IdentityFile none", "IdentityFile", "none"),
            ("CertificateFile ~/.ssh/%r-cert.pub", "CertificateFile", "/home/alice/.ssh/bob-cert.pub"),
            ("CertificateFile ${KEYS}/%n", "CertificateFile", "/keys/%h/web"),
            ("CertificateFile none", "CertificateFile", "none"),
            ("IdentityAgent SSH_AUTH_SOCK", "IdentityAgent", "SSH_AUTH_SOCK"),
            ("IdentityAgent $AGENT", "IdentityAgent", "$AGENT"),
            ("ForwardAgent yes", "ForwardAgent", "yes"),
            // What a variable holds is not looked at again.
            ("IdentityFile ${KEYS}/%n", "IdentityFile", "/keys/%h/web"),
            ("IdentityFile /${EMPTY}a", "IdentityFile", "/a"),
            // In a forward the tokens stand in the path of a socket alone, and a variable may hold the path.
            ("LocalForward /run/%h.sock /run/%%.sock", "LocalForward", "/run/web.example.org.sock|/run/%.sock"),
            ("LocalForward ${KEYS} ${DB}:5432", "LocalForward", "/keys/%h|db.example.org:5432"),
            ("LocalForward 80 %h:22", "LocalForward", "80|%h:22"),
            ("LocalForward ~/a a:22", "LocalForward", "~/a|a:22"),
            ("RemoteForward /run/%n ${DB}:5432", "RemoteForward", "/run/web|db.example.org:5432"),
            ("DynamicForward ${DB}:1080", "DynamicForward", "db.example.org:1080"),
            // The others take none.
            ("Tag %h", "Tag", "%h"),
            ("Ciphers %h", "Ciphers", "%h"),
        ];
        List<string> wrong = [];
        foreach ((string line, string keyword, string expected) in rows)
        {
            var machine = new FakeMachine(Lines + line);
            machine.Variables["KEYS"] = "/keys/%h";
            machine.Variables["HOME_OF_KEYS"] = "~";
            machine.Variables["DB"] = "db.example.org";
            machine.Variables["EMPTY"] = "";
            SshHostConfiguration read = await machine.EvaluateAsync();
            string value = string.Join(" and ", Values(read, keyword));
            if (value != expected)
            {
                wrong.Add($"{line} is <{value}> {string.Join(' ', ShowNotApplied(read))}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_host_without_any_of_it_has_the_defaults_for_tokens()
    {
        // SHA-1 of desk.example.netweb22alice, by Python's hashlib.
        SshHostConfiguration read = await new FakeMachine("RemoteCommand <%j> %k %r %p %h %C").EvaluateAsync();
        Assert.Equal(["<> web alice 22 web f8e7cbd83444e77ddb0b6bdf23328fe4b97d6709"], Values(read, "RemoteCommand"));
    }

    [Fact]
    public async Task The_tokens_stand_for_what_is_in_effect_at_the_end()
    {
        SshHostConfiguration read = await new FakeMachine(
            "IdentityFile /%h/%p/%r/%j\nHostname db\nPort 23\nUser bob\nProxyJump gate"
        ).EvaluateAsync();
        Assert.Equal(["/db/23/bob/gate"], Values(read, "IdentityFile"));

        // The key of the host goes by the name that was asked for.
        read = await new FakeMachine("RemoteCommand %k %h\nHostname db").EvaluateAsync();
        Assert.Equal(["web db"], Values(read, "RemoteCommand"));

        read = await new FakeMachine("RemoteCommand %r %p\nUser bob").EvaluateAsync(
            new SshConfigurationQuery("web") { UserName = "carol", Port = 24 }
        );
        Assert.Equal(["carol 24"], Values(read, "RemoteCommand"));
    }

    [Fact]
    public async Task The_host_the_user_and_the_jump_hosts_take_tokens()
    {
        (string Lines, string Host, string User, string? Jump)[] rows =
        [
            ("Hostname %h", "web", "alice", null),
            ("Hostname a-%h.example.org", "a-web.example.org", "alice", null),
            ("User %u-%n-%h-%p-%k-%L-%i%%", "web", "alice-web-web-22-web-desk-1000%", null),
            ("User ${NAME}", "web", "carol", null),
            ("Hostname db\nProxyJump %n-%h-%p", "db", "alice", "web-db-22"),
            ("User bob\nProxyJump %r@gate-%n:2200,ssh://x%40y@%h", "web", "bob", "bob@gate-web:2200,x@y@web"),
            ("ProxyJump ssh://gate:2200, [::1] ,[::1]:23,a:", "web", "alice", "gate:2200,[::1],[::1]:23,a"),
            ("User on-%j\nProxyJump gate", "web", "on-gate", "gate"),
        ];
        foreach ((string lines, string host, string user, string? jump) in rows)
        {
            var machine = new FakeMachine(lines);
            machine.Variables["NAME"] = "carol";
            SshHostConfiguration read = await machine.EvaluateAsync();
            Assert.Empty(ShowNotApplied(read));
            Assert.Equal((host, user, jump), (read.HostName, read.UserName, Values(read, "ProxyJump").SingleOrDefault()));
        }
    }

    [Fact]
    public async Task A_line_with_a_value_that_is_missing_is_left_out()
    {
        (string Line, string Missing)[] rows =
        [
            ("Hostname %n", "%n"),
            ("Hostname %r", "%r"),
            ("Hostname a%", "%"),
            ("ProxyJump gate-%u", "%u"),
            ("ProxyJump %C@gate", "%C"),
            ("User %r", "%r"),
            ("User %C", "%C"),
            ("User ${NOPE}", "${NOPE}"),
            ("User ${NOPE", "${"),
            ("IdentityFile /%x", "%x"),
            ("IdentityFile /%T", "%T"),
            ("IdentityFile /a%", "%"),
            ("IdentityFile ${NOPE}/a", "${NOPE}"),
            ("IdentityFile ~bob/.ssh/id", "another user"),
            ("CertificateFile /%x", "%x"),
            ("CertificateFile ${NOPE}/a", "${NOPE}"),
            ("CertificateFile ~bob/a", "another user"),
            ("UserKnownHostsFile /a /%x", "%x"),
            ("UserKnownHostsFile ${NOPE}", "${NOPE}"),
            ("GlobalKnownHostsFile ~bob/a", "another user"),
            ("ForwardAgent ${NOPE}", "${NOPE}"),
            ("SetEnv A=1 B=%x", "%x"),
            ("RemoteCommand echo %x", "%x"),
            ("LocalForward /a/%x a:22", "%x"),
            ("LocalForward 80 ${NOPE}:22", "${NOPE}"),
        ];
        List<string> wrong = [];
        foreach ((string line, string missing) in rows)
        {
            SshHostConfiguration read = await new FakeMachine(line).EvaluateAsync();
            string keyword = line.Split(' ')[0];
            bool isRelevant = keyword is "Hostname" or "ProxyJump" or "User" or "UserKnownHostsFile" or "GlobalKnownHostsFile";
            SshUnappliedDirective? left = read.NotApplied.SingleOrDefault();
            // The line is shown as the file has it.
            if (
                read.Directives.Count > 0
                || (read.HostName, read.UserName) != ("web", "alice")
                || left is not { Directive.Line: 1, Host: "web" }
                || left.IsSecurityRelevant != isRelevant
                || !left.Reason.Contains(missing, StringComparison.Ordinal)
                || line != $"{keyword} {string.Join(' ', left.Directive.Arguments)}"
            )
            {
                wrong.Add(
                    $"{line}: {string.Join(' ', Show(read))} {string.Join(' ', read.NotApplied.Select(one => one.Reason))}"
                );
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task Without_a_home_directory_or_an_id_what_needs_them_is_left_out()
    {
        var machine = new FakeMachine("", "IdentityFile ~/a\nIdentityFile %d/b\nIdentityFile /c%i\nIdentityFile /d");
        machine.Machine = machine.Machine with { Home = null, UserId = null };
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["IdentityFile /d"], Show(read));
        Assert.Equal(["IdentityFile ~/a", "IdentityFile %d/b", "IdentityFile /c%i"], ShowNotApplied(read));

        // There is no file of the user either.
        Assert.Equal([(SystemFile, true)], machine.Opened);
    }

    [Fact]
    public async Task A_user_and_a_jump_host_that_need_each_other_are_both_left_out()
    {
        SshHostConfiguration read = await new FakeMachine(
            "User %j\nProxyJump gate-%r\nIdentityFile /%r\nIdentityFile /%C\nIdentityFile /a"
        ).EvaluateAsync();
        Assert.Equal("alice", read.UserName);
        Assert.Equal(["IdentityFile /a"], Show(read));
        Assert.Equal(["!User %j", "!ProxyJump gate-%r", "IdentityFile /%r", "IdentityFile /%C"], ShowNotApplied(read));
    }

    [Fact]
    public async Task The_value_of_a_token_makes_no_other_host()
    {
        // Each user is one that a server may have.
        foreach (string user in (string[])["a,b", "a, evil.example"])
        {
            var machine = new FakeMachine("\nProxyJump %r@gate");
            SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() =>
                machine.EvaluateAsync(new SshConfigurationQuery("web") { UserName = user })
            );
            Assert.StartsWith($"{UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        }

        SshHostConfiguration read = await new FakeMachine("ProxyJump %r@gate").EvaluateAsync(
            new SshConfigurationQuery("web") { UserName = "bob@corp.example" }
        );
        Assert.Equal(["bob@corp.example@gate"], Values(read, "ProxyJump"));
    }

    [Fact]
    public async Task What_the_tokens_stand_for_comes_to_no_more_than_a_file_may()
    {
        var machine = new FakeMachine("User 0123456789\nRemoteCommand %r%r%r")
        {
            Limits = new RemoteLimits { MaxConfigurationLineLength = 30 },
        };
        Assert.Equal(["012345678901234567890123456789"], Values(await machine.EvaluateAsync(), "RemoteCommand"));
        machine.Limits = new RemoteLimits { MaxConfigurationLineLength = 29 };
        Assert.StartsWith(
            $"{UserFile} line 2: MaxConfigurationLineLength is 29;",
            await machine.FailAsync(),
            StringComparison.Ordinal
        );

        // The file is 256 bytes long, and what its tokens stand for comes to more than twice that.
        machine = new FakeMachine(
            "User 0123456789\n" + string.Concat(Enumerable.Range(10, 10).Select(static n => $"IdentityFile /{n}/%r%r%r\n"))
        )
        {
            Limits = new RemoteLimits { MaxConfigurationLength = 300 },
        };
        Assert.Contains("MaxConfigurationLength is 300;", await machine.FailAsync(), StringComparison.Ordinal);
        machine.Limits = RemoteLimits.Default;
        Assert.Equal(10, Values(await machine.EvaluateAsync(), "IdentityFile").Length);
    }
}
