using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The second pass over the files, and the name that DNS gives a host.
public sealed class SshConfigurationCanonicalTests
{
    [Fact]
    public async Task The_second_pass_adds_values_and_sees_the_host_in_effect()
    {
        var machine = new FakeMachine(
            """
            Hostname WEB.Example.ORG
            Host web.example.org
              Port 23
            Host web
              User bob
              Port 24
            Match final host web.example.org
              Tag blue
              User carol
              Hostname other.example.org
            Match canonical
              IdentityFile /a
            Match !final
              IdentityFile /b
            Match !canonical host *
              IdentityFile /c
            """
        );
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal("web.example.org", read.HostName);
        Assert.Equal("web", read.OriginalHost);
        Assert.Equal(
            [
                "Hostname WEB.Example.ORG",
                "User bob",
                "Port 24",
                "IdentityFile /b",
                "IdentityFile /c",
                "Tag blue",
                "IdentityFile /a",
            ],
            Show(read)
        );
        Assert.Empty(machine.LookedUp);

        // The files are read twice.
        Assert.Equal([UserFile, SystemFile, UserFile, SystemFile], machine.Opened.Select(one => one.Path));
    }

    [Fact]
    public async Task A_Match_final_asks_for_the_second_pass_wherever_it_stands()
    {
        const string Rest = "\nHost web.example.org\nPort 23";
        (string Lines, int Port)[] rows =
        [
            ("Match final", 23),
            ("Match host other final", 23),
            ("Host other\nInclude more", 23),
            ("Match exec x final", 23),
            ("Match !final", 22),
            ("Match canonical", 22),
            ("Match all", 22),
        ];
        foreach ((string lines, int port) in rows)
        {
            var machine = new FakeMachine($"Hostname web.example.org\n{lines}{Rest}");
            machine.Write("/home/alice/.ssh/more", "Match final\nTag blue");
            SshHostConfiguration read = await machine.EvaluateAsync();
            Assert.Equal((lines, port), (lines, read.Port));
            Assert.Empty(Values(read, "Tag"));
        }
    }

    [Fact]
    public async Task An_address_is_compared_in_its_shortest_form()
    {
        (string Host, string Name)[] rows =
        [
            ("2001:DB8:0:0::1", "2001:db8::1"),
            ("::FFFF:10.0.0.1", "::ffff:10.0.0.1"),
            ("10.0.0.1", "10.0.0.1"),
            ("FE80::1%Eth0", "FE80::1%Eth0"),
            ("[2001:DB8::1]", "[2001:DB8::1]"),
        ];
        foreach ((string host, string name) in rows)
        {
            var machine = new FakeMachine(
                $"CanonicalizeHostname yes\nCanonicalDomains a.example\nCanonicalizePermittedCNAMEs *\nHost {name}\nPort 23"
            );
            SshHostConfiguration read = await machine.EvaluateAsync(host);
            Assert.Equal((name, 23), (read.HostName, read.Port));
            Assert.Empty(machine.LookedUp);
        }
    }

    [Fact]
    public async Task A_short_name_becomes_the_first_one_that_resolves_under_a_domain()
    {
        const string Domains = "CanonicalDomains A.example b.example.\n";
        (string Lines, string Host, string Name, string[] LookedUp)[] rows =
        [
            ("CanonicalizeHostname yes", "web", "web.b.example", ["web.a.example.", "web.b.example."]),
            ("CanonicalizeHostname always", "web", "web.b.example", ["web.a.example.", "web.b.example."]),
            ("CanonicalizeHostname true", "WEB", "web.b.example", ["web.a.example.", "web.b.example."]),
            ("CanonicalizeHostname no", "WEB", "web", []),
            ("", "WEB", "web", []),
            // One dot is not more than one.
            ("CanonicalizeHostname yes", "web.sub", "web.sub.a.example", ["web.sub.a.example."]),
            ("CanonicalizeHostname yes", "web.sub.x", "web.sub.x", []),
            ("CanonicalizeHostname yes\nCanonicalizeMaxDots 0", "web.sub", "web.sub", []),
            (
                "CanonicalizeHostname yes\nCanonicalizeMaxDots 2",
                "web.sub.x",
                "web.sub.x",
                ["web.sub.x.a.example.", "web.sub.x.b.example."]
            ),
            // A name that is whole already.
            ("CanonicalizeHostname yes", "one.two.three.", "one.two.three", ["one.two.three."]),
            ("CanonicalizeHostname yes", "nobody.", "nobody.", ["nobody."]),
            // Nothing is found.
            ("CanonicalizeHostname yes", "nobody", "nobody", ["nobody.a.example.", "nobody.b.example."]),
            (
                "CanonicalizeHostname yes\nCanonicalizeFallbackLocal yes",
                "nobody",
                "nobody",
                ["nobody.a.example.", "nobody.b.example."]
            ),
            // A proxy looks names up by itself.
            ("CanonicalizeHostname yes\nProxyJump gate", "web", "web", []),
            ("CanonicalizeHostname yes\nProxyCommand x", "web", "web", []),
            ("CanonicalizeHostname yes\nProxyJump none", "web", "web.b.example", ["web.a.example.", "web.b.example."]),
            ("CanonicalizeHostname always\nProxyJump gate", "web", "web.b.example", ["web.a.example.", "web.b.example."]),
            // The name in effect is the one looked up.
            ("CanonicalizeHostname yes\nHostname db", "web", "db.a.example", ["db.a.example."]),
        ];
        List<string> wrong = [];
        foreach ((string lines, string host, string name, string[] lookedUp) in rows)
        {
            var machine = new FakeMachine($"{Domains}{lines}");
            foreach (string known in (string[])["web.b.example.", "web.sub.a.example.", "one.two.three.", "db.a.example."])
            {
                machine.Names[known] = known;
            }

            SshHostConfiguration read = await machine.EvaluateAsync(host);
            if (read.HostName != name || !machine.LookedUp.SequenceEqual(lookedUp))
            {
                wrong.Add($"{lines} for {host}: {read.HostName}, asked for {string.Join(' ', machine.LookedUp)}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task Without_a_domain_nothing_is_looked_up()
    {
        foreach (string domains in (string[])["", "CanonicalDomains none"])
        {
            var machine = new FakeMachine($"CanonicalizeHostname yes\n{domains}");
            Assert.Equal("web", (await machine.EvaluateAsync()).HostName);
            Assert.Empty(machine.LookedUp);
        }
    }

    [Fact]
    public async Task The_second_pass_reads_the_blocks_of_the_whole_name()
    {
        var machine = new FakeMachine(
            """
            CanonicalizeHostname yes
            CanonicalDomains example.org
            Host web
              Port 23
            Host web.example.org
              Port 24
              User bob
            Match canonical originalhost web
              Tag blue
            """
        );
        machine.Names["web.example.org."] = "web.example.org";
        SshHostConfiguration read = await machine.EvaluateAsync();
        Assert.Equal(("web", "web.example.org", "bob", 23), (read.OriginalHost, read.HostName, read.UserName, read.Port));
        Assert.Equal(["blue"], Values(read, "Tag"));

        // Also when the name stays as it was.
        machine.Names.Clear();
        read = await machine.EvaluateAsync();
        Assert.Equal(("web", "alice"), (read.HostName, read.UserName));
        Assert.Equal(["blue"], Values(read, "Tag"));
    }

    [Fact]
    public async Task A_name_that_is_not_found_fails_where_the_file_says_so()
    {
        var machine = new FakeMachine("CanonicalizeHostname yes\nCanonicalDomains a.example\nCanonicalizeFallbackLocal no");
        Assert.StartsWith($"{UserFile} line 3: ", await machine.FailAsync(), StringComparison.Ordinal);

        // Names that are not looked up have nothing to fall back from.
        Assert.Equal("web.example.org", (await machine.EvaluateAsync("web.example.org")).HostName);
        Assert.Equal("10.0.0.1", (await machine.EvaluateAsync("10.0.0.1")).HostName);
    }

    [Fact]
    public async Task An_alias_is_followed_where_a_pair_permits_it()
    {
        // The alias of web.a.example, and what comes of it.
        (string Permitted, string Alias, string Name)[] rows =
        [
            ("*", "host7.b.example", "host7.b.example"),
            ("*", "HOST7.B.example.", "host7.b.example"),
            ("*.a.example:*.b.example", "host7.b.example", "host7.b.example"),
            ("*.A.example:*.B.example", "host7.b.example", "host7.b.example"),
            ("*.a.example:*.b.example", "host7.c.example", "web.a.example"),
            ("*.c.example:*.b.example", "host7.b.example", "web.a.example"),
            ("*.c.example,web.*:*.d.example,*.b.example", "host7.b.example", "host7.b.example"),
            ("*:*,!*.b.example", "host7.b.example", "web.a.example"),
            ("x:y *.a.example:*.b.example", "host7.b.example", "host7.b.example"),
            ("none", "host7.b.example", "web.a.example"),
            ("*", "web.a.example.", "web.a.example"),
            // DNS may answer with anything, and the name of a host goes into paths.
            ("*", "../../etc", "web.a.example"),
            ("*", "a/b.example", "web.a.example"),
            ("*", "a b", "web.a.example"),
            ("*", "-oProxyCommand", "web.a.example"),
            ("*", "a..b", "web.a.example"),
            ("*", "a.-b", "web.a.example"),
            ("*", "", "web.a.example"),
            ("*", ".", "web.a.example"),
            ("*", "b\u00FCcher.example", "web.a.example"),
            ("*", "a_b-c.example", "a_b-c.example"),
        ];
        List<string> wrong = [];
        foreach ((string permitted, string alias, string name) in rows)
        {
            var machine = new FakeMachine(
                $"CanonicalizeHostname yes\nCanonicalDomains a.example\nCanonicalizePermittedCNAMEs {permitted}"
            );
            machine.Names["web.a.example."] = alias;
            string found = (await machine.EvaluateAsync()).HostName;
            if (found != name)
            {
                wrong.Add($"{permitted} with {alias}: {found}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task The_alias_of_a_name_that_stays_is_followed_too()
    {
        (string Lines, string Host, string Name, string[] LookedUp)[] rows =
        [
            ("CanonicalizeHostname yes", "www.x.example", "host7.b.example", ["www.x.example"]),
            ("CanonicalizeHostname yes", "nobody", "nobody", ["nobody.a.example.", "nobody"]),
            ("CanonicalizeHostname yes", "nobody.x.example", "nobody.x.example", ["nobody.x.example"]),
            ("CanonicalizeHostname yes\nProxyJump gate", "www.x.example", "www.x.example", []),
            ("CanonicalizeHostname always\nProxyJump gate", "www.x.example", "host7.b.example", ["www.x.example"]),
            ("CanonicalizeHostname no", "www.x.example", "www.x.example", []),
        ];
        foreach ((string lines, string host, string name, string[] lookedUp) in rows)
        {
            var machine = new FakeMachine($"{lines}\nCanonicalDomains a.example\nCanonicalizePermittedCNAMEs *");
            machine.Names["www.x.example"] = "host7.b.example.";
            Assert.Equal(name, (await machine.EvaluateAsync(host)).HostName);
            Assert.Equal(lookedUp, machine.LookedUp);
        }
    }
}
