using Darkraise.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// What becomes of each option: applied, or reported, and whether the connection may be made without it.
public sealed class SshConfigurationGroupTests
{
    // The options of the module's documents, group by group.
    private const string Applied = """
        Host Match Tag IgnoreUnknown ConnectTimeout ServerAliveInterval ServerAliveCountMax HashKnownHosts
        PreferredAuthentications PubkeyAuthentication PasswordAuthentication KbdInteractiveAuthentication
        NumberOfPasswordPrompts IdentityFile IdentityAgent IdentitiesOnly BatchMode RekeyLimit LocalForward RemoteForward
        DynamicForward GatewayPorts ClearAllForwardings StreamLocalBindUnlink ForwardAgent SetEnv SendEnv RemoteCommand
        RequestTTY
        """;

    private const string Required = """
        Include Hostname Port User ProxyJump AddressFamily BindAddress BindInterface CanonicalizeHostname CanonicalDomains
        CanonicalizeFallbackLocal CanonicalizeMaxDots CanonicalizePermittedCNAMEs Ciphers MACs KexAlgorithms HostKeyAlgorithms
        PubkeyAcceptedAlgorithms RequiredRSASize StrictHostKeyChecking HostKeyAlias UserKnownHostsFile GlobalKnownHostsFile
        """;

    private const string Refused = "ProxyCommand KnownHostsCommand RevokedHostKeys CheckHostIP RefuseConnection";

    private const string Reported = """
        CASignatureAlgorithms CertificateFile AddKeysToAgent ChannelTimeout Compression ConnectionAttempts ControlMaster
        ControlPath ControlPersist EnableEscapeCommandline EnableSSHKeysign EscapeChar ExitOnForwardFailure FingerprintHash
        ForkAfterAuthentication ForwardX11 ForwardX11Timeout ForwardX11Trusted GSSAPIAuthentication GSSAPIDelegateCredentials
        HostbasedAcceptedAlgorithms HostbasedAuthentication IPQoS KbdInteractiveDevices LocalCommand PermitLocalCommand LogLevel
        LogVerbose NoHostAuthenticationForLocalhost ObscureKeystrokeTiming PermitRemoteOpen PKCS11Provider ProxyUseFdpass
        SecurityKeyProvider SessionType StdinNull StreamLocalBindMask SyslogFacility TCPKeepAlive Tunnel TunnelDevice
        UpdateHostKeys VerifyHostKeyDNS VersionAddendum VisualHostKey WarnWeakCrypto XAuthLocation Protocol Cipher FallBackToRsh
        GlobalKnownHostsFile2 UserKnownHostsFile2 RhostsAuthentication UseRoaming UseRsh UsePrivilegedPort AFSTokenPassing
        KerberosAuthentication KerberosTGTPassing RSAAuthentication RhostsRSAAuthentication CompressionLevel
        """;

    private const string Foreign = """
        UseKeychain GSSAPIKeyExchange GSSAPIKexAlgorithms GSSAPIClientIdentity GSSAPIServerIdentity GSSAPIRenewalForcesRekey
        GSSAPITrustDns
        """;

    [Fact]
    public void Every_option_of_OpenSSH_is_in_one_group()
    {
        (ConfigurationGroup Group, string Names)[] groups =
        [
            (ConfigurationGroup.Applied, Applied),
            (ConfigurationGroup.Required, Required),
            (ConfigurationGroup.Refused, Refused),
            (ConfigurationGroup.Reported, Reported),
            (ConfigurationGroup.Foreign, Foreign),
        ];
        foreach ((ConfigurationGroup group, string names) in groups)
        {
            Assert.Equal<string>(
                Split(names).Order(StringComparer.Ordinal),
                ConfigurationKeywords
                    .All.Where(one => one.Group == group)
                    .Select(static one => one.Name)
                    .Order(StringComparer.Ordinal)
            );
        }

        Assert.DoesNotContain(ConfigurationKeywords.All, static one => one.Group == ConfigurationGroup.Unknown);
        Assert.All(
            ConfigurationKeywords.All,
            static one => Assert.Same(one, ConfigurationKeywords.Find(one.Name.ToUpperInvariant()))
        );
    }

    [Fact]
    public async Task An_option_that_is_not_applied_is_reported_with_its_group()
    {
        foreach (string name in Split(Refused))
        {
            Assert.Equal([$"!{name} x"], ShowNotApplied(await new FakeMachine($"{name} x").EvaluateAsync()));
        }

        foreach (string name in Split(Reported).Concat(Split(Foreign)))
        {
            SshHostConfiguration read = await new FakeMachine($"{name.ToLowerInvariant()} x\n{name} y").EvaluateAsync();
            Assert.Empty(read.Directives);
            string[] expected = name == "CertificateFile" ? [$"{name} x", $"{name} y"] : [$"{name} x"];
            Assert.Equal(expected, ShowNotApplied(read));
        }
    }

    [Fact]
    public async Task An_option_that_asks_for_nothing_is_nothing_to_report()
    {
        (string Line, string? NotApplied)[] rows =
        [
            ("Compression no", null),
            ("Compression NO", null),
            ("Compression false", null),
            ("Compression yes", "Compression yes"),
            ("ProxyCommand none", null),
            ("ProxyCommand nc -X none", "!ProxyCommand nc -X none"),
            ("KnownHostsCommand none", null),
            ("RevokedHostKeys none", null),
            // ssh runs these commands and reads this file.
            ("ProxyCommand false", "!ProxyCommand false"),
            ("ProxyCommand no", "!ProxyCommand no"),
            ("KnownHostsCommand no", "!KnownHostsCommand no"),
            ("RevokedHostKeys false", "!RevokedHostKeys false"),
            ("RevokedHostKeys /a", "!RevokedHostKeys /a"),
            ("CheckHostIP no", null),
            ("CheckHostIP yes", "!CheckHostIP yes"),
            ("ControlMaster auto", "ControlMaster auto"),
            ("ControlPath none", null),
            ("ChannelTimeout none", null),
            ("ChannelTimeout none x", "ChannelTimeout none|x"),
            ("UseKeychain no", null),
            // These two say something by a word that says nothing elsewhere.
            ("SessionType none", "SessionType none"),
            ("RefuseConnection no", "!RefuseConnection no"),
            ("RefuseConnection none", "!RefuseConnection none"),
            // Nobody knows what an unknown option means by it.
            ("NoSuchOption no", "!NoSuchOption no"),
        ];
        foreach ((string line, string? notApplied) in rows)
        {
            SshHostConfiguration read = await new FakeMachine(line).EvaluateAsync();
            string[] expected = notApplied is null ? [] : [notApplied];
            Assert.Equal(expected, ShowNotApplied(read));
            Assert.Equal(notApplied is null ? 1 : 0, read.Directives.Count);
        }
    }

    [Fact]
    public async Task The_first_value_counts_for_what_is_not_applied_too()
    {
        SshHostConfiguration read = await new FakeMachine(
            "Compression no\nCompression yes\nCheckHostIP yes\nCheckHostIP no"
        ).EvaluateAsync();
        Assert.Equal(["Compression no"], Show(read));
        Assert.Equal(["!CheckHostIP yes"], ShowNotApplied(read));
    }

    [Fact]
    public async Task RefuseConnection_says_why()
    {
        SshHostConfiguration read = await new FakeMachine("RefuseConnection \"use the new\" host").EvaluateAsync();
        SshUnappliedDirective refused = Assert.Single(read.NotApplied);
        Assert.Contains("use the new host", refused.Reason, StringComparison.Ordinal);
        Assert.True(refused.IsSecurityRelevant);
        Assert.Equal("web", refused.Host);
    }

    [Fact]
    public async Task An_unknown_option_is_relevant_unless_the_file_says_to_pass_it_over()
    {
        SshHostConfiguration read = await new FakeMachine(
            """
            NoSuchOption 1
            nosuchoption 2
            IgnoreUnknown "Nobody,Other*,!OtherThing"
            nobody knows "it
            OtherOption
            OtherThing 3
            IgnoreUnknown *
            StillUnknown
            """
        ).EvaluateAsync();
        Assert.Equal(["IgnoreUnknown Nobody,Other*,!OtherThing"], Show(read));
        Assert.Equal(
            ["!NoSuchOption 1", "nobody knows \"it", "OtherOption ", "!OtherThing 3", "!StillUnknown "],
            ShowNotApplied(read)
        );
    }

    private static string[] Split(string names) => names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
