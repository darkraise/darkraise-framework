using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

// What becomes of an option that is in effect for a host. The README lists the options by these groups.
[Experimental("DRREMOTE001")]
internal enum ConfigurationGroup
{
    // Applied, and passed over with a notice when that is impossible.
    Applied,

    // Applied, and it stops the resolver when that is impossible.
    Required,

    // Never applied, and passed over with a notice.
    Reported,

    // Never applied, and it stops the resolver.
    Refused,

    // An option of a vendor's OpenSSH, or one that IgnoreUnknown names. Never applied, and passed over with a notice.
    Foreign,

    // An option that OpenSSH does not know. It stops the resolver as it stops ssh.
    Unknown,
}

// An option: its name as the manual spells it, its group, and how many arguments it takes. 0 for the most means any number, and
// for the least that the module does not look.
[Experimental("DRREMOTE001")]
internal sealed record ConfigurationKeyword(string Name, ConfigurationGroup Group, int Least = 1, int Most = 1)
{
    // Whether leaving a line out could send the connection elsewhere, offer an algorithm that the file excludes, or check the
    // key of the host less.
    public bool IsSecurityRelevant =>
        Group is ConfigurationGroup.Required or ConfigurationGroup.Refused or ConfigurationGroup.Unknown;

    public bool IsApplied => Group is ConfigurationGroup.Applied or ConfigurationGroup.Required;
}

// The options of OpenSSH 10.6's ssh_config, each with the group it is in here, and the older names some of them have.
[Experimental("DRREMOTE001")]
internal static class ConfigurationKeywords
{
    private const int Any = 0;

    public static IReadOnlyList<ConfigurationKeyword> All { get; } =
    [
        .. Of(
            ConfigurationGroup.Applied,
            "Tag",
            "IgnoreUnknown",
            "ConnectTimeout",
            "ServerAliveInterval",
            "ServerAliveCountMax",
            "HashKnownHosts",
            "PreferredAuthentications",
            "PubkeyAuthentication",
            "PasswordAuthentication",
            "KbdInteractiveAuthentication",
            "NumberOfPasswordPrompts",
            "IdentityFile",
            "CertificateFile",
            "IdentityAgent",
            "IdentitiesOnly",
            "BatchMode",
            "DynamicForward",
            "GatewayPorts",
            "ClearAllForwardings",
            "StreamLocalBindUnlink",
            "ForwardAgent",
            "RemoteCommand",
            "RequestTTY"
        ),
        new("Host", ConfigurationGroup.Applied, 1, Any),
        new("Match", ConfigurationGroup.Applied, 1, Any),
        new("RekeyLimit", ConfigurationGroup.Applied, 1, 2),
        new("LocalForward", ConfigurationGroup.Applied, 2, 2),
        new("RemoteForward", ConfigurationGroup.Applied, 1, 2),
        new("SetEnv", ConfigurationGroup.Applied, 1, Any),
        new("SendEnv", ConfigurationGroup.Applied, 1, Any),
        .. Of(
            ConfigurationGroup.Required,
            "Hostname",
            "Port",
            "User",
            "ProxyJump",
            "AddressFamily",
            "BindAddress",
            "BindInterface",
            "CanonicalizeHostname",
            "CanonicalizeFallbackLocal",
            "CanonicalizeMaxDots",
            "Ciphers",
            "MACs",
            "KexAlgorithms",
            "HostKeyAlgorithms",
            "PubkeyAcceptedAlgorithms",
            "CASignatureAlgorithms",
            "RequiredRSASize",
            "StrictHostKeyChecking",
            "HostKeyAlias"
        ),
        new("Include", ConfigurationGroup.Required, 1, Any),
        new("CanonicalDomains", ConfigurationGroup.Required, 1, Any),
        new("CanonicalizePermittedCNAMEs", ConfigurationGroup.Required, 1, Any),
        new("UserKnownHostsFile", ConfigurationGroup.Required, 1, Any),
        new("GlobalKnownHostsFile", ConfigurationGroup.Required, 1, Any),
        .. Of(
            ConfigurationGroup.Refused,
            "ProxyCommand",
            "KnownHostsCommand",
            "RevokedHostKeys",
            "CheckHostIP",
            "RefuseConnection"
        ),
        .. Of(
            ConfigurationGroup.Reported,
            "AddKeysToAgent",
            "ChannelTimeout",
            "Compression",
            "ConnectionAttempts",
            "ControlMaster",
            "ControlPath",
            "ControlPersist",
            "EnableEscapeCommandline",
            "EnableSSHKeysign",
            "EscapeChar",
            "ExitOnForwardFailure",
            "FingerprintHash",
            "ForkAfterAuthentication",
            "ForwardX11",
            "ForwardX11Timeout",
            "ForwardX11Trusted",
            "GSSAPIAuthentication",
            "GSSAPIDelegateCredentials",
            "HostbasedAcceptedAlgorithms",
            "HostbasedAuthentication",
            "IPQoS",
            "KbdInteractiveDevices",
            "LocalCommand",
            "PermitLocalCommand",
            "LogLevel",
            "LogVerbose",
            "NoHostAuthenticationForLocalhost",
            "ObscureKeystrokeTiming",
            "PermitRemoteOpen",
            "PKCS11Provider",
            "ProxyUseFdpass",
            "SecurityKeyProvider",
            "SessionType",
            "StdinNull",
            "StreamLocalBindMask",
            "SyslogFacility",
            "TCPKeepAlive",
            "Tunnel",
            "TunnelDevice",
            "UpdateHostKeys",
            "VerifyHostKeyDNS",
            "VersionAddendum",
            "VisualHostKey",
            "WarnWeakCrypto",
            "XAuthLocation",
            // Those that OpenSSH itself only reports.
            "Protocol",
            "Cipher",
            "FallBackToRsh",
            "GlobalKnownHostsFile2",
            "UserKnownHostsFile2",
            "RhostsAuthentication",
            "UseRoaming",
            "UseRsh",
            "UsePrivilegedPort",
            "AFSTokenPassing",
            "KerberosAuthentication",
            "KerberosTGTPassing",
            "RSAAuthentication",
            "RhostsRSAAuthentication",
            "CompressionLevel"
        ),
        .. Of(
            ConfigurationGroup.Foreign,
            "UseKeychain",
            "GSSAPIKeyExchange",
            "GSSAPIKexAlgorithms",
            "GSSAPIClientIdentity",
            "GSSAPIServerIdentity",
            "GSSAPIRenewalForcesRekey",
            "GSSAPITrustDns"
        ),
    ];

    // The older name first.
    public static IReadOnlyList<(string Alias, string Name)> Aliases { get; } =
    [
        ("ChallengeResponseAuthentication", "KbdInteractiveAuthentication"),
        ("SkeyAuthentication", "KbdInteractiveAuthentication"),
        ("TISAuthentication", "KbdInteractiveAuthentication"),
        ("DSAAuthentication", "PubkeyAuthentication"),
        ("PubkeyAcceptedKeyTypes", "PubkeyAcceptedAlgorithms"),
        ("HostbasedKeyTypes", "HostbasedAcceptedAlgorithms"),
        ("IdentityFile2", "IdentityFile"),
        ("KeepAlive", "TCPKeepAlive"),
        ("SmartcardDevice", "PKCS11Provider"),
    ];

    private static readonly FrozenDictionary<string, ConfigurationKeyword> ByName = MapNames();

    // The option of a keyword in any case, or one of the group Unknown that has the name as it was written.
    public static ConfigurationKeyword Find(string written) =>
        ByName.TryGetValue(written, out ConfigurationKeyword? keyword)
            ? keyword
            : new ConfigurationKeyword(written, ConfigurationGroup.Unknown, 0, Any);

    // The module does not count the arguments of what it does not apply.
    private static IEnumerable<ConfigurationKeyword> Of(ConfigurationGroup group, params string[] names) =>
        names.Select(name => new ConfigurationKeyword(
            name,
            group,
            1,
            group is ConfigurationGroup.Applied or ConfigurationGroup.Required ? 1 : Any
        ));

    private static FrozenDictionary<string, ConfigurationKeyword> MapNames()
    {
        Dictionary<string, ConfigurationKeyword> names = All.ToDictionary(
            static keyword => keyword.Name,
            StringComparer.OrdinalIgnoreCase
        );
        foreach ((string alias, string name) in Aliases)
        {
            names.Add(alias, names[name]);
        }

        return names.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
