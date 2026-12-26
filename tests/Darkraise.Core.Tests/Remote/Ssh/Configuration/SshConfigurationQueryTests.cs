using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// What may be asked for. The host and the user go into paths and names, by %h and %r.
public sealed class SshConfigurationQueryTests
{
    [Fact]
    public void A_query_has_what_the_command_line_of_ssh_says_when_it_says_nothing()
    {
        var query = new SshConfigurationQuery("web");
        Assert.Equal("web", query.Host);
        Assert.Null(query.UserName);
        Assert.Null(query.Port);
        Assert.Null(query.Tag);
        Assert.Null(query.Command);
        Assert.Null(query.SessionType);
    }

    [Fact]
    public void A_host_that_a_path_or_a_shell_would_read_otherwise_is_refused()
    {
        string[] taken =
        [
            "web",
            "WEB.example.org",
            "web.",
            "10.0.0.1",
            "2001:db8::1",
            "fe80::1%eth0",
            "a_b-c",
            "b\u00FCcher",
            "*",
            "a..b",
        ];
        foreach (string host in taken)
        {
            Assert.Equal(host, new SshConfigurationQuery(host).Host);
        }

        string[] refused =
        [
            "",
            "-web",
            "-oProxyCommand=x",
            ".",
            "..",
            "a b",
            "a\tb",
            "a\nb",
            "a\0b",
            "a\u007Fb",
            "a\u00A0b",
            "a\u202Eb",
            .. "'\"`$\\;&<>|(){},/".Select(static c => $"a{c}b"),
        ];
        Assert.Empty(
            refused.Where(static host =>
                Record.Exception(() => new SshConfigurationQuery(host)) is not ArgumentException { ParamName: "host" }
            )
        );
        Assert.Throws<ArgumentNullException>(() => new SshConfigurationQuery(null!));
    }

    [Fact]
    public void A_user_that_a_path_would_read_otherwise_is_refused()
    {
        string[] taken = ["bob", @"CORP\bob", "bob@corp.example", "b ob", "b-ob", "bob.", "...", "$bob", @"\bob"];
        foreach (string user in taken)
        {
            Assert.Equal(user, new SshConfigurationQuery("web") { UserName = user }.UserName);
        }

        string[] refused =
        [
            "",
            "-bob",
            "a/b",
            "../bob",
            ".",
            "..",
            @"..\bob",
            @"CORP\..",
            @"CORP\.",
            @"a\b\c",
            "b\nob",
            "b\0ob",
            "b\u001Bob",
            "b\u202Eob",
        ];
        Assert.Empty(
            refused.Where(static user =>
                Record.Exception(() => new SshConfigurationQuery("web") { UserName = user })
                    is not ArgumentException { ParamName: "UserName" }
            )
        );
    }

    [Fact]
    public void The_other_members_take_only_what_they_can_mean()
    {
        foreach (int port in (int[])[0, -1, 65536])
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new SshConfigurationQuery("web") { Port = port }
            );
            Assert.Equal("Port", error.ParamName);
        }

        foreach (SshSessionType type in Enum.GetValues<SshSessionType>())
        {
            Assert.Equal<SshSessionType?>(type, new SshConfigurationQuery("web") { SessionType = type }.SessionType);
        }

        foreach (SshSessionType type in (SshSessionType[])[(SshSessionType)(-1), SshSessionType.None + 1])
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new SshConfigurationQuery("web") { SessionType = type }
            );
            Assert.Equal("SessionType", error.ParamName);
        }
    }

    // It may hold a secret, and a query is easily written into a log.
    [Fact]
    public void The_text_of_a_query_never_shows_the_command()
    {
        var query = new SshConfigurationQuery("web")
        {
            UserName = "bob",
            Port = 2222,
            Tag = "work",
            Command = "login --token s3cret",
            SessionType = SshSessionType.Exec,
        };
        Assert.Equal(
            "SshConfigurationQuery { Host = web, UserName = bob, Port = 2222, Tag = work, Command = (not shown), SessionType = Exec }",
            query.ToString()
        );
        Assert.EndsWith(" Command = , SessionType =  }", new SshConfigurationQuery("web").ToString(), StringComparison.Ordinal);
    }
}
