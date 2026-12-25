using System.Net.NetworkInformation;
using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The criteria of a Match line. No command of one is ever run.
public sealed class SshConfigurationMatchTests
{
    private static readonly SshConfigurationQuery Query = new("web") { Tag = "blue", Command = "make all" };

    [Fact]
    public async Task A_Match_holds_when_every_criterion_does()
    {
        (string Criteria, bool Holds)[] rows =
        [
            ("all", true),
            ("!all", false),
            ("ALL", true),
            // The name in effect, without regard to case.
            ("host web.example.org", true),
            ("host WEB.*", true),
            ("HOST web.*", true),
            ("host web", false),
            ("!host web", true),
            ("!host web.*", false),
            ("host web,web.*", true),
            ("host *,!web.*", false),
            ("host !web.*,*", false),
            ("host !db", false),
            ("host=web.example.org", true),
            ("!host=web", true),
            // The name asked for.
            ("originalhost web", true),
            ("originalhost WEB", true),
            ("originalhost web.example.org", false),
            // These have a case.
            ("user alice", true),
            ("user Alice", false),
            ("user bob,al*", true),
            ("localuser alice", true),
            ("localuser Alice", false),
            ("tagged blue", true),
            ("tagged=blue", true),
            ("tagged Blue", false),
            ("tagged red,bl?e", true),
            ("tagged \"\"", false),
            ("!tagged \"\"", true),
            ("command \"make all\"", true),
            ("command make*", true),
            ("command Make*", false),
            ("command \"\"", false),
            ("sessiontype exec", true),
            ("sessiontype=exec", true),
            ("sessiontype shell,subsystem", false),
            ("version Darkraise_*", true),
            ("version OpenSSH_*", false),
            // The addresses are 127.0.0.1, 10.1.2.3 and 2001:db8:1::7.
            ("localnetwork 10.0.0.0/8", true),
            ("localnetwork 10.1.2.3", true),
            ("localnetwork 10.1.2.3/32", true),
            ("localnetwork 10.1.2.2/31", true),
            ("localnetwork 10.1.2.4/30", false),
            ("localnetwork 10.1.3.0/24", false),
            ("localnetwork 192.168.0.0/16,10.1.2.0/24", true),
            ("localnetwork 2001:db8:1::/48", true),
            ("localnetwork 2001:DB8:2::/48", false),
            ("localnetwork 0.0.0.0/0", true),
            ("localnetwork ::/0", true),
            ("!localnetwork 172.16.0.0/12", true),
            // Several.
            ("host web.* user alice", true),
            ("host web.* user bob", false),
            ("user bob host web.*", false),
            ("host web.* !user bob tagged blue", true),
            ("host web.* all", true),
            ("host db all", false),
            // There is no second pass here.
            ("canonical", false),
            ("!canonical", true),
            ("canonical all", false),
            ("!final host web.*", true),
        ];
        List<string> wrong = [];
        foreach ((string criteria, bool holds) in rows)
        {
            SshHostConfiguration read = await new FakeMachine(
                $"Hostname Web.Example.org\nMatch {criteria}\nPort 23"
            ).EvaluateAsync(Query);
            if (read.Port != (holds ? 23 : 22) || read.NotApplied.Count > 0)
            {
                wrong.Add(criteria);
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task An_empty_value_matches_where_there_is_no_tag_and_no_command()
    {
        foreach (string criterion in (string[])["tagged", "command"])
        {
            Assert.Equal(23, (await new FakeMachine($"Match {criterion} \"\"\nPort 23").EvaluateAsync()).Port);
            Assert.Equal(23, (await new FakeMachine($"Match {criterion}=\nPort 23").EvaluateAsync()).Port);
            Assert.Equal(22, (await new FakeMachine($"Match {criterion} *\nPort 23").EvaluateAsync()).Port);
        }
    }

    [Fact]
    public async Task The_type_of_the_session_is_that_of_the_query_or_follows_its_command()
    {
        (string Command, SshSessionType? Type, string Word)[] rows =
        [
            ("", null, "shell"),
            ("make all", null, "exec"),
            ("sftp", SshSessionType.Subsystem, "subsystem"),
            ("make all", SshSessionType.Shell, "shell"),
            ("", SshSessionType.Exec, "exec"),
            ("", SshSessionType.None, "none"),
        ];
        string[] words = ["shell", "exec", "subsystem", "none"];
        var machine = new FakeMachine(string.Concat(words.Select(static word => $"Match sessiontype {word}\n User a-{word}\n")));
        foreach ((string command, SshSessionType? type, string word) in rows)
        {
            var query = new SshConfigurationQuery("web") { Command = command, SessionType = type };

            Assert.Equal($"a-{word}", (await machine.EvaluateAsync(query)).UserName);
        }
    }

    [Fact]
    public async Task A_line_before_a_Match_counts_for_it()
    {
        SshHostConfiguration read = await new FakeMachine(
            """
            Match user bob
              Port 23
            Match tagged blue
              Port 24
            User bob
            Tag red
            Match user alice tagged red
              Hostname one.example.org
            Match tagged red
              Hostname two.example.org
            """
        ).EvaluateAsync();
        // User and Tag stand in a block that does not hold.
        Assert.Empty(read.Directives);

        read = await new FakeMachine(
            """
            Tag blue
            User bob
            Match user bob
              Port 23
            Match tagged blue
              Hostname one.example.org
            Match host one.*
              Tag red
              HostKeyAlias one
            """
        ).EvaluateAsync();
        Assert.Equal(["Tag blue", "User bob", "Port 23", "Hostname one.example.org", "HostKeyAlias one"], Show(read));
    }

    // What the tokens stand for is known only at the end, so a Match sees them as the file has them.
    [Fact]
    public async Task A_Match_compares_the_user_with_its_tokens()
    {
        SshHostConfiguration read = await new FakeMachine(
            "User a-%n\nMatch user a-web\n Port 23\nMatch user a-%n\n Tag blue"
        ).EvaluateAsync();
        Assert.Equal(("a-web", 22), (read.UserName, read.Port));
        Assert.Equal(["blue"], Values(read, "Tag"));
    }

    [Fact]
    public async Task A_malformed_Match_fails_wherever_it_stands()
    {
        string[] lines =
        [
            "host",
            "host=",
            "host \"\"",
            "user bob host",
            "user \"\"",
            "version \"\"",
            "exec",
            "localnetwork \"\"",
            "localnetwork 10.0.0.1/8",
            "localnetwork 10.0.0.0/33",
            "localnetwork 10.0.0.0/",
            "localnetwork 10.0.0.0/+8",
            "localnetwork 2001:db8::/129",
            "localnetwork web",
            "localnetwork 10.0.0.0/8,",
            "localnetwork 10.0.0.0/8 all host web",
            "all host web",
            "all all",
            "host a user b all",
            "all=yes",
            "canonical=yes",
            "final=yes",
        ];
        foreach (string line in lines)
        {
            string message = await new FakeMachine($"\nMatch {line}").FailAsync();
            Assert.StartsWith($"{UserFile} line 2: ", message, StringComparison.Ordinal);
            message = await new FakeMachine($"Host other\nMatch {line}").FailAsync();
            Assert.StartsWith($"{UserFile} line 2: ", message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task What_cannot_be_told_leaves_its_block_out_and_is_reported()
    {
        (string Criteria, bool IsReported)[] rows =
        [
            ("exec \"test -f /x\"", true),
            ("exec=true", true),
            ("!exec false", true),
            ("host web exec true", true),
            ("exec true host web", true),
            ("exec true all", true),
            ("exec true exec false", true),
            // The rest does not hold, so the command has no say.
            ("host db exec true", false),
            ("exec true host db", false),
            ("exec true !all", false),
            // A criterion of a later OpenSSH.
            ("weather sunny", true),
            ("weather=sunny", true),
            ("host web weather sunny", true),
            ("weather sunny host db", false),
        ];
        List<string> wrong = [];
        foreach ((string criteria, bool isReported) in rows)
        {
            SshHostConfiguration read = await new FakeMachine($"Match {criteria}\nPort 23\nMatch all\nUser bob").EvaluateAsync();
            SshUnappliedDirective? left = read.NotApplied.SingleOrDefault();
            if (
                !Show(read).SequenceEqual(["User bob"])
                || (left is not null) != isReported
                || left
                    is not (
                        null
                        or { Directive: { Keyword: "Match", File: UserFile, Line: 1 }, IsSecurityRelevant: true, Host: "web" }
                    )
            )
            {
                wrong.Add(criteria);
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_Match_that_was_left_out_is_reported_once_and_only_where_it_is_read_for_the_host()
    {
        var machine = new FakeMachine(
            """
            Match exec true
              Port 23
            Match final
              User bob
            Host other
              Include more
            """
        );
        machine.Write("/home/alice/.ssh/more", "Match exec false\nPort 24");
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(["User bob"], Show(read));
        Assert.Equal(["!Match exec|true"], ShowNotApplied(read));
    }

    [Fact]
    public async Task The_addresses_are_asked_for_once_and_a_failure_names_the_line()
    {
        int asked = 0;
        var machine = new FakeMachine("Match localnetwork 10.0.0.0/8\nMatch localnetwork ::/0,10.0.0.0/8\nMatch final");
        ConfigurationMachine working = machine.Machine;
        machine.Machine = working with
        {
            LocalAddresses = name =>
            {
                Assert.Null(name);
                asked++;
                return working.LocalAddresses(name);
            },
        };
        await machine.EvaluateAsync();
        Assert.Equal(1, asked);

        machine.Machine = working with { LocalAddresses = _ => throw new NetworkInformationException() };
        Assert.StartsWith($"{UserFile} line 1: ", await machine.FailAsync(), StringComparison.Ordinal);
    }
}
