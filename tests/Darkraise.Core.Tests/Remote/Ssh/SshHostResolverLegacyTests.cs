using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// What only SshAlgorithms.Legacy holds. A host gets it where a line of the user's ssh_config(5) writes its name out, and never by
// a line of the system's file. Each such line is a warning. What the lists look like then is in SshHostResolverAlgorithmsTests.
public sealed class SshHostResolverLegacyTests
{
    // SSH_MSG_KEXINIT and its 16 random bytes (RFC 4253 section 7.1).
    private const int CookieEnd = 17;

    private const string Kex = "KexAlgorithms";
    private const string HostKeys = "HostKeyAlgorithms";
    private const string UserKeys = "PubkeyAcceptedAlgorithms";
    private const string RsaSize = "RequiredRSASize";

    // A line for each kind of algorithm that the server below needs.
    private const string WhatItNeeds =
        "KexAlgorithms +diffie-hellman-group14-sha1\nHostKeyAlgorithms +ssh-rsa\nMACs +hmac-sha1\n";

    private static readonly string[] OldCiphers =
    [
        "aes128-ctr",
        "3des-ctr",
        "aes256-ctr",
        "aes128-cbc",
        "3des-cbc",
        "aes256-cbc",
    ];
    private static readonly string[] OldMacs = ["hmac-sha1-96", "hmac-sha1", "hmac-md5"];

    // Dropbear 2013.60, which stands for the network devices of its time.
    private static readonly KexLists OldServer = new()
    {
        KeyExchanges = ["diffie-hellman-group1-sha1", "diffie-hellman-group14-sha1", "kexguess2@matt.ucc.asn.au"],
        HostKeys = ["ssh-rsa"],
        CiphersToServer = OldCiphers,
        CiphersToClient = OldCiphers,
        MacsToServer = OldMacs,
        MacsToClient = OldMacs,
    };

    // The line, and what the warning about it names: the option as the manual spells it, and what is allowed.
    private static readonly (string Line, string Option, string Allowed)[] Rows =
    [
        ("KexAlgorithms +diffie-hellman-group16-sha512", Kex, "diffie-hellman-group16-sha512"),
        ("KexAlgorithms +diffie-hellman-group18-sha512", Kex, "diffie-hellman-group18-sha512"),
        ("KexAlgorithms +diffie-hellman-group14-sha256", Kex, "diffie-hellman-group14-sha256"),
        ("KexAlgorithms +diffie-hellman-group-exchange-sha256", Kex, "diffie-hellman-group-exchange-sha256"),
        ("KexAlgorithms +diffie-hellman-group14-sha1", Kex, "diffie-hellman-group14-sha1"),
        ("MACs +hmac-sha1-etm@openssh.com", "MACs", "hmac-sha1-etm@openssh.com"),
        ("MACs ^hmac-sha2-512", "MACs", "hmac-sha2-512"),
        ("MACs hmac-sha2-256", "MACs", "hmac-sha2-256"),
        ("MACs +hmac-sha1", "MACs", "hmac-sha1"),
        ("HostKeyAlgorithms +ssh-rsa", HostKeys, "ssh-rsa"),
        ("HostKeyAlgorithms ssh-rsa", HostKeys, "ssh-rsa"),
        ("HostKeyAlgorithms ssh-*,ssh-rsa", HostKeys, "ssh-rsa"),
        ("PubkeyAcceptedAlgorithms +ssh-rsa", UserKeys, "ssh-rsa"),
        ("PubkeyAcceptedKeyTypes ^ssh-rsa", UserKeys, "ssh-rsa"),
        // One line is one warning, and what Modern holds too is not in it.
        ("MACs +hmac-sha2-512,hmac-sha1", "MACs", "hmac-sha2-512, hmac-sha1"),
        (
            "KexAlgorithms diffie-hellman-group14-sha1,curve25519-sha256,diffie-hellman-group14-sha256",
            Kex,
            "diffie-hellman-group14-sha1, diffie-hellman-group14-sha256"
        ),
        ("RequiredRSASize 1024", RsaSize, "RSA keys of 1024 bits"),
        ("RequiredRSASize 2047", RsaSize, "RSA keys of 2047 bits"),
    ];

    // The line of the system's file, the option as the manual spells it, and what the line does not get.
    private static readonly (string Line, string Option, string Refused)[] SystemRows =
    [
        ("KexAlgorithms +diffie-hellman-group14-sha1", Kex, "diffie-hellman-group14-sha1"),
        ("KexAlgorithms diffie-hellman-group-exchange-sha256", Kex, "diffie-hellman-group-exchange-sha256"),
        (
            "KexAlgorithms ^diffie-hellman-group18-sha512,diffie-hellman-group16-sha512",
            Kex,
            "diffie-hellman-group18-sha512, diffie-hellman-group16-sha512"
        ),
        ("MACs +hmac-sha1,hmac-sha1-etm@openssh.com", "MACs", "hmac-sha1, hmac-sha1-etm@openssh.com"),
        ("MACs hmac-sha2-256", "MACs", "hmac-sha2-256"),
        ("MACs hmac-md5,hmac-sha1", "MACs", "hmac-sha1"),
        ("HostKeyAlgorithms +ssh-rsa", HostKeys, "ssh-rsa"),
        ("HostKeyAlgorithms ^ssh-rsa", HostKeys, "ssh-rsa"),
        ("HostKeyAlgorithms ssh-rsa", HostKeys, "ssh-rsa"),
        ("HostKeyAlgorithms *,ssh-rsa", HostKeys, "ssh-rsa"),
        ("PubkeyAcceptedAlgorithms +ssh-rsa", UserKeys, "ssh-rsa"),
        ("PubkeyAcceptedKeyTypes ssh-rsa", UserKeys, "ssh-rsa"),
        ("RequiredRSASize 0", RsaSize, "RSA keys of less than 2048 bits"),
        ("RequiredRSASize 1024", RsaSize, "RSA keys of less than 2048 bits"),
        ("RequiredRSASize 2047", RsaSize, "RSA keys of less than 2048 bits"),
    ];

    [Fact]
    public async Task A_line_that_names_one_is_applied_with_one_warning()
    {
        List<string> wrong = [];
        foreach ((string line, string option, string allowed) in Rows)
        {
            var machine = new FakeMachine($"Host web\n  {line}\n");

            SshResolvedHost host = await machine.ResolveAsync();

            string expected = $"Warning: {UserFile} line 2: {option} allows what only an old server needs: {allowed}.";
            string found = string.Join('\n', Warnings(machine));
            string reported = string.Join(", ", ShowLines(host.NotApplied));
            if (found != expected || reported.Length > 0)
            {
                wrong.Add($"{line}\n  warns <{found}>\n  and reports <{reported}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Nobody who uses the application wrote the system's file. The host is resolved all the same, and AllowUnapplied, which lets
    // a host pass whose lines are not applied, does not apply them either.
    [Fact]
    public async Task A_line_of_the_system_allows_nothing_and_says_who_can()
    {
        List<string> wrong = [];
        foreach ((string line, string option, string refused) in SystemRows)
        {
            foreach (bool allowsUnapplied in new[] { false, true })
            {
                var machine = new FakeMachine("", $"Host web\n  {line}\n");

                SshResolvedHost host = await machine
                    .MakeResolver(allowsUnapplied)
                    .ResolveAsync("web", TestContext.Current.CancellationToken);

                string expected =
                    $"Warning: {SystemFile} line 2: {option} names what only an old server needs: {refused}. "
                    + "A file of the system cannot allow that. The same line in the user's own file can, "
                    + "and so can the application with SshAlgorithms.Legacy.";
                string found = string.Join('\n', Warnings(machine));
                string reported = string.Join(", ", ShowLines(host.NotApplied));
                string reason = string.Join(' ', host.NotApplied.Select(static one => one.Reason));
                if (
                    !IsModern(host.Options.Algorithms)
                    || found != expected
                    || reported != $"web {option} {line.Split(' ')[1]}"
                    || !reason.Contains(refused, StringComparison.Ordinal)
                )
                {
                    wrong.Add($"{line}\n  warns <{found}>\n  and reports <{reported}> because <{reason}>");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // ssh takes the first value of an option, and the user's file comes first.
    [Theory]
    [InlineData("HostKeyAlgorithms +ssh-rsa", "", true)]
    [InlineData("HostKeyAlgorithms +ssh-rsa", "HostKeyAlgorithms +ssh-rsa", true)]
    [InlineData("HostKeyAlgorithms +ssh-rsa", "HostKeyAlgorithms ssh-ed25519", true)]
    [InlineData("HostKeyAlgorithms ssh-ed25519", "HostKeyAlgorithms +ssh-rsa", false)]
    public async Task The_line_of_the_user_counts_and_hides_that_of_the_system(string user, string system, bool isAllowed)
    {
        var machine = new FakeMachine(user, system);

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(isAllowed, host.Options.Algorithms.HostKeys.Contains(SshSignatureAlgorithm.RsaSha1));
        Assert.Empty(host.NotApplied);
        string warning = $"Warning: {UserFile} line 1: HostKeyAlgorithms allows what only an old server needs: ssh-rsa.";
        Assert.Equal(isAllowed ? warning : "", string.Join('\n', Warnings(machine)));
    }

    // The size in the user's file, that in the system's, "" for none, what counts, and what a warning says of it.
    [Theory]
    [InlineData("", "1024", 2_048, "names")]
    [InlineData("", "768", 2_048, "names")]
    [InlineData("", "2048", 2_048, "")]
    [InlineData("", "3072", 3_072, "")]
    [InlineData("3072", "1024", 3_072, "")]
    [InlineData("2048", "1024", 2_048, "")]
    [InlineData("1024", "", 1_024, "allows")]
    [InlineData("1024", "3072", 1_024, "allows")]
    [InlineData("1536", "1024", 1_536, "allows")]
    public async Task The_least_RSA_key_goes_below_the_modules_own_for_the_user_alone(
        string user,
        string system,
        int expected,
        string warns
    )
    {
        var machine = new FakeMachine(Line(user), Line(system));

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(expected, host.Options.Algorithms.MinimumRsaKeySize);
        Assert.Equal(warns == "names" ? 1 : 0, host.NotApplied.Count);
        Assert.DoesNotContain(host.NotApplied, static one => one.IsSecurityRelevant);
        Assert.Equal(warns.Length == 0 ? 0 : 1, Warnings(machine).Length);
        Assert.All(Warnings(machine), one => Assert.Contains($": RequiredRSASize {warns} ", one, StringComparison.Ordinal));

        static string Line(string size) => size.Length == 0 ? "" : $"RequiredRSASize {size}";
    }

    // A block of the system's file is no exception that the user made for its hosts.
    [Theory]
    [InlineData("Host web")]
    [InlineData("Match originalhost w*")]
    [InlineData("Match final all")]
    public async Task A_block_of_the_system_allows_nothing_either(string block)
    {
        var machine = new FakeMachine("Host other\n  MACs +hmac-sha1\n", $"{block}\n  MACs +hmac-sha1\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.True(IsModern(host.Options.Algorithms));
        Assert.Equal(["web MACs +hmac-sha1"], ShowLines(host.NotApplied));
        Assert.StartsWith($"Warning: {SystemFile} line 2: ", Assert.Single(Warnings(machine)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_of_the_system_for_other_hosts_says_nothing()
    {
        var machine = new FakeMachine("", "Host other\n  MACs +hmac-sha1\n  RequiredRSASize 1024\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.True(IsModern(host.Options.Algorithms));
        Assert.Empty(host.NotApplied);
        Assert.Empty(Warnings(machine));
    }

    // Like the files of RHEL and Fedora, whose cryptographic policy names algorithms of old servers among the good ones.
    [Fact]
    public async Task The_cryptographic_policy_of_a_system_keeps_its_good_algorithms_in_their_order()
    {
        const string policy = "/etc/crypto-policies/back-ends/openssh.config";
        var machine = new FakeMachine("", "Include /etc/ssh/ssh_config.d/*.conf\n");
        machine.Write("/etc/ssh/ssh_config.d/50-redhat.conf", $"Match final all\n  Include {policy}\n");
        machine.Write(
            policy,
            "Ciphers aes256-gcm@openssh.com,chacha20-poly1305@openssh.com,aes256-ctr,aes128-gcm@openssh.com,aes128-ctr\n"
                + "MACs hmac-sha2-256-etm@openssh.com,hmac-sha1-etm@openssh.com,umac-128-etm@openssh.com,"
                + "hmac-sha2-512-etm@openssh.com,hmac-sha2-256,hmac-sha1,umac-128@openssh.com,hmac-sha2-512\n"
                + "KexAlgorithms curve25519-sha256,curve25519-sha256@libssh.org,ecdh-sha2-nistp256,ecdh-sha2-nistp384,"
                + "ecdh-sha2-nistp521,diffie-hellman-group-exchange-sha256,diffie-hellman-group14-sha256,"
                + "diffie-hellman-group16-sha512,diffie-hellman-group18-sha512\n"
                + "RequiredRSASize 2048\n"
        );

        SshResolvedHost host = await machine.ResolveAsync();

        SshAlgorithms algorithms = host.Options.Algorithms;
        Assert.Equal(
            "aes256-gcm@openssh.com chacha20-poly1305@openssh.com aes256-ctr aes128-gcm@openssh.com aes128-ctr",
            string.Join(' ', algorithms.Ciphers.Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(
            "hmac-sha2-256-etm@openssh.com hmac-sha2-512-etm@openssh.com",
            string.Join(' ', algorithms.Macs.Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(
            "curve25519-sha256 curve25519-sha256@libssh.org ecdh-sha2-nistp256 ecdh-sha2-nistp384 ecdh-sha2-nistp521",
            string.Join(' ', algorithms.KeyExchanges.Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(2_048, algorithms.MinimumRsaKeySize);

        // One entry for a line, whether a name of it is one of old servers or one that the module does not have.
        Assert.Equal("KexAlgorithms MACs", string.Join(' ', host.NotApplied.Select(static one => one.Directive.Keyword)));
        Assert.DoesNotContain(host.NotApplied, static one => one.IsSecurityRelevant);
        string reason = host.NotApplied[1].Reason;
        Assert.Contains(" hmac-sha1-etm@openssh.com, hmac-sha2-256, hmac-sha1, hmac-sha2-512.", reason, StringComparison.Ordinal);
        Assert.Contains(" umac-128-etm@openssh.com, umac-128@openssh.com,", reason, StringComparison.Ordinal);
        string[] warnings = Warnings(machine);
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith($"Warning: {policy} line 3: KexAlgorithms names ", warnings[0], StringComparison.Ordinal);
        Assert.StartsWith($"Warning: {policy} line 2: MACs names ", warnings[1], StringComparison.Ordinal);
    }

    // Where a file lies says nothing of who made the exception. The file that includes it does, however deep.
    [Fact]
    public async Task An_included_file_allows_what_the_one_that_includes_it_may()
    {
        var machine = new FakeMachine("Host old\n  Include /etc/old/one\n", "Include /etc/old/one /home/alice/.ssh/mine\n");
        machine.Write("/etc/old/one", "Include /etc/old/two\n");
        machine.Write("/etc/old/two", "MACs +hmac-sha1\n");
        machine.Write("/home/alice/.ssh/mine", "HostKeyAlgorithms +ssh-rsa\n");

        SshResolvedHost old = await machine.ResolveAsync("old");
        Assert.Contains(SshMacAlgorithm.HmacSha1, old.Options.Algorithms.Macs);
        Assert.DoesNotContain(SshSignatureAlgorithm.RsaSha1, old.Options.Algorithms.HostKeys);
        Assert.Equal(["old HostKeyAlgorithms +ssh-rsa"], ShowLines(old.NotApplied));

        SshResolvedHost web = await machine.ResolveAsync();
        Assert.True(IsModern(web.Options.Algorithms));
        Assert.Equal(["web HostKeyAlgorithms +ssh-rsa", "web MACs +hmac-sha1"], ShowLines(web.NotApplied));
    }

    // What the application passes as the user's file is taken for the user's word, and what it passes as the system's is not.
    [Fact]
    public async Task The_application_says_which_of_its_files_is_the_users()
    {
        string one = Path.GetFullPath("/srv/one");
        string two = Path.GetFullPath("/srv/two");
        var machine = new FakeMachine("KexAlgorithms +diffie-hellman-group14-sha1", "KexAlgorithms +diffie-hellman-group14-sha1");
        machine.Write(one, "HostKeyAlgorithms +ssh-rsa");
        machine.Write(two, "MACs +hmac-sha1");

        SshResolvedHost host = await ResolveAsync(one, two);
        Assert.Contains(SshSignatureAlgorithm.RsaSha1, host.Options.Algorithms.HostKeys);
        Assert.Equal<SshMacAlgorithm>(SshAlgorithms.Modern.Macs, host.Options.Algorithms.Macs);
        Assert.Equal(["web MACs +hmac-sha1"], ShowLines(host.NotApplied));

        host = await ResolveAsync(two, one);
        Assert.Contains(SshMacAlgorithm.HmacSha1, host.Options.Algorithms.Macs);
        Assert.Equal<SshSignatureAlgorithm>(SshAlgorithms.Modern.HostKeys, host.Options.Algorithms.HostKeys);
        Assert.Equal(["web HostKeyAlgorithms +ssh-rsa"], ShowLines(host.NotApplied));

        host = await ResolveAsync(two, null);
        Assert.Contains(SshMacAlgorithm.HmacSha1, host.Options.Algorithms.Macs);
        Assert.Equal<SshKeyExchangeAlgorithm>(SshAlgorithms.Modern.KeyExchanges, host.Options.Algorithms.KeyExchanges);
        Assert.Empty(host.NotApplied);

        Task<SshResolvedHost> ResolveAsync(string userFile, string? systemFile) =>
            new SshHostResolver(new SshConfiguration(userFile, systemFile) { Machine = machine.Machine }).ResolveAsync(
                "web",
                TestContext.Current.CancellationToken
            );
    }

    // Neither a pattern nor the removal of an old name is a wish for one.
    [Theory]
    [InlineData("")]
    [InlineData("HostKeyAlgorithms *")]
    [InlineData("HostKeyAlgorithms +ssh-*")]
    [InlineData("HostKeyAlgorithms ^*-rsa")]
    [InlineData("HostKeyAlgorithms -ssh-rsa")]
    [InlineData("PubkeyAcceptedAlgorithms *")]
    [InlineData("PubkeyAcceptedAlgorithms +ssh-*")]
    [InlineData("CASignatureAlgorithms *")]
    [InlineData("KexAlgorithms -diffie-hellman-*")]
    [InlineData("MACs -hmac-sha1*")]
    [InlineData("RequiredRSASize 2048")]
    public async Task Without_one_the_host_is_offered_what_modern_offers_to_the_byte(string line)
    {
        var machine = new FakeMachine(line);

        SshResolvedHost host = await machine.ResolveAsync();

        SshAlgorithms algorithms = host.Options.Algorithms;
        Assert.Equal(Write(SshAlgorithms.Modern), Write(algorithms));
        Assert.Equal<SshSignatureAlgorithm>(SshAlgorithms.Modern.UserKeys, algorithms.UserKeys);
        Assert.Equal(SshAlgorithms.Modern.MinimumRsaKeySize, algorithms.MinimumRsaKeySize);
        Assert.Empty(host.NotApplied);
        Assert.Empty(Warnings(machine));
    }

    [Fact]
    public async Task An_authority_is_not_allowed_SHA1_by_name_either()
    {
        var machine = new FakeMachine("CASignatureAlgorithms +ssh-rsa");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal<SshSignatureAlgorithm>(SshAlgorithms.Modern.HostKeys, host.Options.Algorithms.AuthoritySignatures!);
        Assert.Equal(["web CASignatureAlgorithms +ssh-rsa"], ShowLines(host.NotApplied));
        Assert.Empty(Warnings(machine));
    }

    [Fact]
    public async Task A_name_that_the_module_lacks_is_reported_and_the_one_beside_it_is_applied()
    {
        var machine = new FakeMachine("KexAlgorithms +diffie-hellman-group14-sha1,diffie-hellman-group1-sha1");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, host.Options.Algorithms.KeyExchanges[^1]);
        Assert.EndsWith(" needs: diffie-hellman-group14-sha1.", Assert.Single(Warnings(machine)), StringComparison.Ordinal);
        SshUnappliedDirective lacking = Assert.Single(host.NotApplied);
        Assert.Contains("diffie-hellman-group1-sha1", lacking.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("diffie-hellman-group14-sha1", lacking.Reason, StringComparison.Ordinal);
        Assert.False(lacking.IsSecurityRelevant);
    }

    // The least that the module takes at all counts then, and it is one of old servers too.
    [Fact]
    public async Task An_RSA_key_that_no_profile_takes_is_reported_and_the_shortest_that_one_takes_is_allowed()
    {
        var machine = new FakeMachine("RequiredRSASize 768");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(1_024, host.Options.Algorithms.MinimumRsaKeySize);
        Assert.Equal(["web RequiredRSASize 768"], ShowLines(host.NotApplied));
        Assert.EndsWith(" needs: RSA keys of 1024 bits.", Assert.Single(Warnings(machine)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_exception_holds_for_its_host_and_for_what_it_names()
    {
        var machine = new FakeMachine("Host old\n  HostKeyAlgorithms +ssh-rsa\n  RequiredRSASize 1024\n");

        SshAlgorithms other = (await machine.ResolveAsync()).Options.Algorithms;
        Assert.DoesNotContain(SshSignatureAlgorithm.RsaSha1, other.HostKeys);
        Assert.Equal(2_048, other.MinimumRsaKeySize);
        Assert.Empty(Warnings(machine));

        // A login with SHA-1 is an exception of its own.
        SshAlgorithms old = (await machine.ResolveAsync("old")).Options.Algorithms;
        Assert.Contains(SshSignatureAlgorithm.RsaSha1, old.HostKeys);
        Assert.DoesNotContain(SshSignatureAlgorithm.RsaSha1, old.UserKeys);
        Assert.Equal(1_024, old.MinimumRsaKeySize);
        Assert.Equal(2, Warnings(machine).Length);
    }

    [Fact]
    public async Task A_line_that_holds_for_several_hosts_of_the_way_is_one_warning()
    {
        var machine = new FakeMachine(
            """
            KexAlgorithms +diffie-hellman-group14-sha1
            Host web
              ProxyJump gate
              MACs +hmac-sha1
            """
        );

        SshResolvedHost host = await machine.ResolveAsync();

        SshAlgorithms gate = Assert.Single(host.JumpHosts).Algorithms;
        Assert.Contains(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, gate.KeyExchanges);
        Assert.Contains(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, host.Options.Algorithms.KeyExchanges);
        Assert.DoesNotContain(SshMacAlgorithm.HmacSha1, gate.Macs);
        Assert.Contains(SshMacAlgorithm.HmacSha1, host.Options.Algorithms.Macs);
        string[] warnings = Warnings(machine);
        Assert.Equal(2, warnings.Length);
        Assert.Contains($"{UserFile} line 1: KexAlgorithms ", warnings[0], StringComparison.Ordinal);
        Assert.Contains($"{UserFile} line 4: MACs ", warnings[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_of_the_system_that_holds_for_several_hosts_is_one_warning_and_is_reported_for_each()
    {
        var machine = new FakeMachine("Host web\n  ProxyJump gate\n", "MACs +hmac-sha1\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.True(IsModern(Assert.Single(host.JumpHosts).Algorithms));
        Assert.True(IsModern(host.Options.Algorithms));
        Assert.Equal(["gate MACs +hmac-sha1", "web MACs +hmac-sha1"], ShowLines(host.NotApplied));
        Assert.Single(Warnings(machine));
    }

    [Fact]
    public async Task Nothing_is_said_of_a_host_that_is_not_resolved()
    {
        var machine = new FakeMachine("HostKeyAlgorithms +ssh-rsa\nProxyCommand nc %h\n");

        await machine.StopAsync();
        Assert.Empty(Warnings(machine));

        await machine.MakeResolver(allowsUnapplied: true).ResolveAsync("web", TestContext.Current.CancellationToken);
        string[] warnings = Warnings(machine);
        Assert.Equal(2, warnings.Length);
        Assert.Contains(" line 2: ProxyCommand ", warnings[0], StringComparison.Ordinal);
        Assert.Contains(" line 1: HostKeyAlgorithms ", warnings[1], StringComparison.Ordinal);
    }

    // The file is taken at its word: whatever else the server needs is for a person to allow.
    [Theory]
    [InlineData("", SshAlgorithmKind.KeyExchange)]
    [InlineData("HostKeyAlgorithms +ssh-rsa\nMACs +hmac-sha1", SshAlgorithmKind.KeyExchange)]
    [InlineData("KexAlgorithms +diffie-hellman-group14-sha1", SshAlgorithmKind.HostKey)]
    [InlineData("KexAlgorithms +diffie-hellman-group14-sha1\nHostKeyAlgorithms +ssh-rsa", SshAlgorithmKind.Mac)]
    public async Task An_old_server_that_needs_more_than_the_lines_name_is_refused(string lines, SshAlgorithmKind missing)
    {
        SshAlgorithms algorithms = (await new FakeMachine(lines).ResolveAsync()).Options.Algorithms;

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => Negotiate(algorithms));

        Assert.Equal(missing, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
    }

    [Fact]
    public async Task An_old_server_that_only_the_system_allows_is_refused()
    {
        SshAlgorithms algorithms = (await new FakeMachine("", WhatItNeeds).ResolveAsync()).Options.Algorithms;

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => Negotiate(algorithms));

        Assert.True(refused.LegacyWouldHelp);
    }

    [Fact]
    public async Task An_old_server_is_reached_with_a_line_for_each_kind_that_it_needs()
    {
        var machine = new FakeMachine(WhatItNeeds);
        SshAlgorithms algorithms = (await machine.ResolveAsync()).Options.Algorithms;

        KexAgreement agreement = Negotiate(algorithms);

        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], agreement.LegacyAlgorithms.ToArray());
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToServer);
        Assert.Equal(3, Warnings(machine).Length);
    }

    private static KexAgreement Negotiate(SshAlgorithms policy) =>
        KexNegotiation.Negotiate(KexLists.Offer(policy, [], KexLists.PlaceFor(policy, OldServer)), OldServer);

    private static bool IsModern(SshAlgorithms algorithms) =>
        Write(algorithms).AsSpan().SequenceEqual(Write(SshAlgorithms.Modern))
        && algorithms.UserKeys.SequenceEqual(SshAlgorithms.Modern.UserKeys)
        && algorithms.MinimumRsaKeySize == SshAlgorithms.Modern.MinimumRsaKeySize;

    // The offer to a server that has not said anything yet, without what is random in it.
    private static byte[] Write(SshAlgorithms policy) =>
        KexInit.Create(KexLists.Offer(policy, [], KexLists.PlaceFor(policy, null))).Payload.Span[CookieEnd..].ToArray();
}
