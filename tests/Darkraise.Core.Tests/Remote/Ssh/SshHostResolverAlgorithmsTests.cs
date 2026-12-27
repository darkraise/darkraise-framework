using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// The lists of algorithms of ssh_config(5), worked on the module's own.
public sealed class SshHostResolverAlgorithmsTests
{
    private const string Kex =
        "mlkem768x25519-sha256 curve25519-sha256 curve25519-sha256@libssh.org "
        + "ecdh-sha2-nistp256 ecdh-sha2-nistp384 ecdh-sha2-nistp521";

    private const string Ecdsa = "ecdsa-sha2-nistp256 ecdsa-sha2-nistp384 ecdsa-sha2-nistp521";
    private const string Rsa = "rsa-sha2-512 rsa-sha2-256";
    private const string SecurityKeys = "sk-ssh-ed25519@openssh.com sk-ecdsa-sha2-nistp256@openssh.com";
    private const string Keys = $"ssh-ed25519 {Ecdsa} {Rsa} {SecurityKeys}";

    private const string Ed25519Certificates = "ssh-ed25519-cert-v01@openssh.com";

    private const string EcdsaCertificates =
        "ecdsa-sha2-nistp256-cert-v01@openssh.com ecdsa-sha2-nistp384-cert-v01@openssh.com "
        + "ecdsa-sha2-nistp521-cert-v01@openssh.com";

    private const string RsaCertificates = "rsa-sha2-512-cert-v01@openssh.com rsa-sha2-256-cert-v01@openssh.com";

    private const string SecurityKeyCertificates =
        "sk-ssh-ed25519-cert-v01@openssh.com sk-ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private const string Certificates = $"{Ed25519Certificates} {EcdsaCertificates} {RsaCertificates} {SecurityKeyCertificates}";

    private const string Macs = "hmac-sha2-512-etm@openssh.com hmac-sha2-256-etm@openssh.com";

    // The value, what is left of the list, and what is reported: "" for nothing. The two options that name certificates too have
    // the plain names in front of the slash and those of certificates behind it, and no slash where the certificates follow the
    // keys.
    private static readonly (string Line, string Expected, string Reported)[] Rows =
    [
        // A plain list replaces, in its own order.
        ("KexAlgorithms curve25519-sha256,mlkem768x25519-sha256", "curve25519-sha256 mlkem768x25519-sha256", ""),
        ("Ciphers aes128-ctr", "aes128-ctr", ""),
        ("MACs hmac-sha2-256-etm@openssh.com", "hmac-sha2-256-etm@openssh.com", ""),
        ("HostKeyAlgorithms rsa-sha2-256,ssh-ed25519", "rsa-sha2-256 ssh-ed25519 / none", ""),
        ("PubkeyAcceptedAlgorithms rsa-sha2-256", "rsa-sha2-256 / none", ""),
        ("PubkeyAcceptedKeyTypes ssh-ed25519", "ssh-ed25519 / none", ""),
        // One list is split into two, each in its own order.
        ("HostKeyAlgorithms ssh-ed25519", "ssh-ed25519 / none", ""),
        ("HostKeyAlgorithms *-cert-v01@openssh.com", $"none / {Certificates}", ""),
        ("PubkeyAcceptedAlgorithms *-cert-v01@openssh.com", $"none / {Certificates}", ""),
        ("HostKeyAlgorithms ssh-ed25519,ssh-ed25519-cert-v01@openssh.com", $"ssh-ed25519 / {Ed25519Certificates}", ""),
        (
            "PubkeyAcceptedAlgorithms rsa-sha2-256-cert-v01@openssh.com,rsa-sha2-512,"
                + "ssh-ed25519-cert-v01@openssh.com,ssh-ed25519",
            $"rsa-sha2-512 ssh-ed25519 / rsa-sha2-256-cert-v01@openssh.com {Ed25519Certificates}",
            ""
        ),
        // `+` appends what is not there, `-` takes away by pattern, `^` puts in front.
        ("KexAlgorithms +curve25519-sha256", Kex, ""),
        ("KexAlgorithms -mlkem*,curve*", "ecdh-sha2-nistp256 ecdh-sha2-nistp384 ecdh-sha2-nistp521", ""),
        ("MACs ^hmac-sha2-256-etm@openssh.com", "hmac-sha2-256-etm@openssh.com hmac-sha2-512-etm@openssh.com", ""),
        ("MACs -hmac-md5", Macs, ""),
        (
            "HostKeyAlgorithms -ecdsa*",
            $"ssh-ed25519 {Rsa} {SecurityKeys} / {Ed25519Certificates} {RsaCertificates} {SecurityKeyCertificates}",
            ""
        ),
        (
            "HostKeyAlgorithms ^rsa-*",
            $"{Rsa} ssh-ed25519 {Ecdsa} {SecurityKeys} / "
                + $"{RsaCertificates} {Ed25519Certificates} {EcdsaCertificates} {SecurityKeyCertificates}",
            ""
        ),
        ("PubkeyAcceptedAlgorithms -*-cert-v01@openssh.com", $"{Keys} / none", ""),
        ("CASignatureAlgorithms ssh-ed25519", "ssh-ed25519", ""),
        ("CASignatureAlgorithms -rsa*,ecdsa*", $"ssh-ed25519 {SecurityKeys}", ""),
        ("CASignatureAlgorithms ^sk-*", $"{SecurityKeys} ssh-ed25519 {Ecdsa} {Rsa}", ""),
        // A wildcard stands for the names of the module's table, in its order.
        ("HostKeyAlgorithms ecdsa-*,ssh-ed25519", $"{Ecdsa} ssh-ed25519 / {EcdsaCertificates}", ""),
        ("HostKeyAlgorithms sk-*", $"{SecurityKeys} / {SecurityKeyCertificates}", ""),
        ("PubkeyAcceptedAlgorithms *", $"{Keys} / {Certificates}", ""),
        ("PubkeyAcceptedAlgorithms rsa-sha2-?56", "rsa-sha2-256 / none", ""),
        ("CASignatureAlgorithms *", Keys, ""),
        // An algorithm of old servers comes in by its name, in the place that the line gives it.
        ("KexAlgorithms diffie-hellman-group14-sha1", "diffie-hellman-group14-sha1", ""),
        ("KexAlgorithms +diffie-hellman-group14-sha1", $"{Kex} diffie-hellman-group14-sha1", ""),
        ("MACs ^hmac-sha2-256,hmac-sha1", $"hmac-sha2-256 hmac-sha1 {Macs}", ""),
        ("HostKeyAlgorithms ssh-rsa", "ssh-rsa / none", ""),
        ("HostKeyAlgorithms +ssh-rsa", $"{Keys} ssh-rsa / {Certificates}", ""),
        ("PubkeyAcceptedAlgorithms rsa-*,ssh-rsa", $"{Rsa} ssh-rsa / {RsaCertificates}", ""),
        ("PubkeyAcceptedKeyTypes +ssh-rsa", $"{Keys} ssh-rsa / {Certificates}", ""),
        // A pattern does not stand for one.
        ("HostKeyAlgorithms *", $"{Keys} / {Certificates}", ""),
        ("HostKeyAlgorithms ssh-*", $"ssh-ed25519 / {Ed25519Certificates}", ""),
        ("PubkeyAcceptedAlgorithms +ssh-*", $"{Keys} / {Certificates}", ""),
        ("PubkeyAcceptedAlgorithms ^*-rsa,ssh-ed25519", $"{Keys} / {Certificates}", ""),
        // What the module does not have only makes the list shorter.
        ("KexAlgorithms diffie-hellman-group1-sha1,curve25519-sha256", "curve25519-sha256", "web KexAlgorithms"),
        ("KexAlgorithms +diffie-hellman-group1-sha1", Kex, "web KexAlgorithms"),
        ("KexAlgorithms +diffie-hellman-group*", Kex, "web KexAlgorithms"),
        ("MACs +hmac-md5,hmac-sha1-96", Macs, "web MACs"),
        ("HostKeyAlgorithms +ssh-dss", $"{Keys} / {Certificates}", "web HostKeyAlgorithms"),
        ("HostKeyAlgorithms ssh-dss-cert-v01@openssh.com,ssh-ed25519", "ssh-ed25519 / none", "web HostKeyAlgorithms"),
        // An authority signs with a key, not with a certificate.
        ("CASignatureAlgorithms ssh-ed25519,ssh-ed25519-cert-v01@openssh.com", "ssh-ed25519", "web CASignatureAlgorithms"),
        // No authority signs with SHA-1, whatever the line says.
        ("CASignatureAlgorithms +ssh-rsa", Keys, "web CASignatureAlgorithms"),
        // Names are written in one case, and these three lists take no wildcard.
        ("Ciphers AES128-CTR,aes256-ctr", "aes256-ctr", "web Ciphers"),
        ("Ciphers aes256-*,aes256-ctr", "aes256-ctr", "web Ciphers"),
        // One without anything in it would offer what the file excludes.
        ("KexAlgorithms diffie-hellman-group1-sha1", Kex, "!web KexAlgorithms"),
        ("KexAlgorithms -*", Kex, "!web KexAlgorithms"),
        ("MACs hmac-md5", Macs, "!web MACs"),
        ("HostKeyAlgorithms ssh-rsa*", Keys, "!web HostKeyAlgorithms"),
        ("CASignatureAlgorithms ssh-rsa", Keys, "!web CASignatureAlgorithms"),
        ("HostKeyAlgorithms ssh-dss*", Keys, "!web HostKeyAlgorithms"),
        ("PubkeyAcceptedAlgorithms -*", Keys, "!web PubkeyAcceptedAlgorithms"),
        ("CASignatureAlgorithms ssh-dss", Keys, "!web CASignatureAlgorithms"),
    ];

    // The same for a line of the system's file, in which a name of old servers counts as one that the module does not have.
    private static readonly (string Line, string Expected, string Reported)[] SystemRows =
    [
        // The other names stay in the order of the line.
        (
            "MACs hmac-sha2-256-etm@openssh.com,hmac-sha1-etm@openssh.com,hmac-sha2-512-etm@openssh.com,hmac-sha2-256,hmac-sha1",
            "hmac-sha2-256-etm@openssh.com hmac-sha2-512-etm@openssh.com",
            "web MACs"
        ),
        ("KexAlgorithms diffie-hellman-group14-sha256,ecdh-sha2-nistp256", "ecdh-sha2-nistp256", "web KexAlgorithms"),
        ("HostKeyAlgorithms ssh-rsa,rsa-*", $"{Rsa} / {RsaCertificates}", "web HostKeyAlgorithms"),
        ("HostKeyAlgorithms ssh-*,ssh-rsa", $"ssh-ed25519 / {Ed25519Certificates}", "web HostKeyAlgorithms"),
        ("PubkeyAcceptedAlgorithms ssh-rsa,ssh-ed25519", "ssh-ed25519 / none", "web PubkeyAcceptedAlgorithms"),
        // Certificates alone are a list too.
        ("HostKeyAlgorithms ssh-rsa,ssh-ed25519-cert-v01@openssh.com", $"none / {Ed25519Certificates}", "web HostKeyAlgorithms"),
        // `+` and `^` add nothing old, and what else they name keeps its place.
        ("KexAlgorithms +diffie-hellman-group14-sha256", Kex, "web KexAlgorithms"),
        (
            "MACs ^hmac-sha1,hmac-sha2-256-etm@openssh.com",
            "hmac-sha2-256-etm@openssh.com hmac-sha2-512-etm@openssh.com",
            "web MACs"
        ),
        ("HostKeyAlgorithms +ssh-rsa", $"{Keys} / {Certificates}", "web HostKeyAlgorithms"),
        ("PubkeyAcceptedKeyTypes ^ssh-rsa", $"{Keys} / {Certificates}", "web PubkeyAcceptedAlgorithms"),
        // `-` and a pattern do not ask for one, so nothing is left out.
        ("KexAlgorithms -diffie-hellman-*,mlkem*,curve*", "ecdh-sha2-nistp256 ecdh-sha2-nistp384 ecdh-sha2-nistp521", ""),
        ("HostKeyAlgorithms -ssh-rsa", $"{Keys} / {Certificates}", ""),
        ("HostKeyAlgorithms ssh-*", $"ssh-ed25519 / {Ed25519Certificates}", ""),
        ("PubkeyAcceptedAlgorithms +*-rsa", $"{Keys} / {Certificates}", ""),
        // With nothing else in the line the module's own list stays, and the resolver goes on.
        ("KexAlgorithms diffie-hellman-group14-sha1", Kex, "web KexAlgorithms"),
        ("MACs hmac-sha2-512,hmac-sha2-256", Macs, "web MACs"),
        ("MACs hmac-sha1,hmac-md5", Macs, "web MACs"),
        ("HostKeyAlgorithms ssh-rsa", Keys, "web HostKeyAlgorithms"),
        ("PubkeyAcceptedAlgorithms ssh-rsa", Keys, "web PubkeyAcceptedAlgorithms"),
        // Without a name of old servers the line is taken as one of the user is.
        ("Ciphers aes256-ctr,aes128-ctr", "aes256-ctr aes128-ctr", ""),
        ("KexAlgorithms diffie-hellman-group1-sha1,curve25519-sha256", "curve25519-sha256", "web KexAlgorithms"),
        ("KexAlgorithms diffie-hellman-group1-sha1", Kex, "!web KexAlgorithms"),
        ("MACs -*", Macs, "!web MACs"),
        ("CASignatureAlgorithms +ssh-rsa", Keys, "web CASignatureAlgorithms"),
        ("CASignatureAlgorithms ssh-rsa", Keys, "!web CASignatureAlgorithms"),
    ];

    [Fact]
    public Task Each_list_works_on_the_one_of_the_module() => CheckAsync(Rows, static line => new FakeMachine(line));

    [Fact]
    public Task A_list_of_the_system_goes_without_what_only_an_old_server_needs() =>
        CheckAsync(SystemRows, static line => new FakeMachine("", line));

    private static async Task CheckAsync((string Line, string Expected, string Reported)[] rows, Func<string, FakeMachine> make)
    {
        List<string> wrong = [];
        foreach ((string line, string expected, string reported) in rows)
        {
            SshResolvedHost host = await make(line)
                .MakeResolver(allowsUnapplied: true)
                .ResolveAsync("web", TestContext.Current.CancellationToken);

            string value = Show(line.Split(' ')[0], host.Options.Algorithms);
            string found = string.Join(
                ' ',
                ShowLines(host.NotApplied).Select(static one => string.Join(' ', one.Split(' ')[..2]))
            );
            if (value != expected || found != reported)
            {
                wrong.Add($"{line}\n  is <{value}>\n  and reports <{found}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_list_with_nothing_left_stops_the_resolver_and_a_shorter_one_does_not()
    {
        var machine = new FakeMachine("Host web\n Ciphers 3des-cbc,blowfish-cbc\nHost db\n Ciphers 3des-cbc,aes128-ctr\n");

        Assert.Equal(["!web Ciphers 3des-cbc,blowfish-cbc"], ShowLines((await machine.StopAsync()).NotApplied));

        SshResolvedHost db = await machine.ResolveAsync("db");
        Assert.Contains("3des-cbc", Assert.Single(db.NotApplied).Reason, StringComparison.Ordinal);
    }

    // OpenSSH's list for the authorities does not follow that for the hosts, and the module's own would.
    [Theory]
    [InlineData("")]
    [InlineData("HostKeyAlgorithms ssh-ed25519")]
    [InlineData("HostKeyAlgorithms ssh-ed25519-cert-v01@openssh.com")]
    public async Task Without_a_list_of_their_own_the_authorities_sign_with_any_algorithm(string line)
    {
        SshAlgorithms algorithms = (await new FakeMachine(line).ResolveAsync()).Options.Algorithms;

        Assert.Equal(Keys, Join(algorithms.AuthoritySignatures!, SshSignatureAlgorithms.NameOf));
    }

    [Fact]
    public async Task Without_a_line_the_certificates_follow_the_keys()
    {
        SshAlgorithms algorithms = (await new FakeMachine().ResolveAsync()).Options.Algorithms;

        Assert.Equal(Keys, Show("HostKeyAlgorithms", algorithms));
        Assert.Equal(Keys, Show("PubkeyAcceptedAlgorithms", algorithms));
        Assert.Equal(Certificates, Join(algorithms.HostCertificatesInEffect, SshSignatureAlgorithms.CertificateNameOf));
        Assert.Equal(Certificates, Join(algorithms.UserCertificatesInEffect, SshSignatureAlgorithms.CertificateNameOf));
    }

    // The order of the module's own ciphers depends on the processor.
    [Fact]
    public async Task The_ciphers_of_the_module_are_worked_on_as_this_machine_has_them()
    {
        IReadOnlyList<SshCipherAlgorithm> own = SshAlgorithms.Modern.Ciphers;

        SshResolvedHost front = await new FakeMachine("Ciphers ^aes128-ctr").ResolveAsync();
        SshResolvedHost without = await new FakeMachine("Ciphers -chacha20*,*@openssh.org").ResolveAsync();

        SshCipherAlgorithm[] inFront = [SshCipherAlgorithm.Aes128Ctr, .. own.Where(one => one != SshCipherAlgorithm.Aes128Ctr)];
        Assert.Equal(inFront, front.Options.Algorithms.Ciphers.ToArray());
        SshCipherAlgorithm[] left = [.. own.Where(one => one != SshCipherAlgorithm.ChaCha20Poly1305)];
        Assert.Equal(left, without.Options.Algorithms.Ciphers.ToArray());
    }

    [Theory]
    [InlineData("0", 1_024, true)]
    [InlineData("1023", 1_024, true)]
    [InlineData("1024", 1_024, false)]
    [InlineData("2047", 2_047, false)]
    [InlineData("2048", 2_048, false)]
    [InlineData("3072", 3_072, false)]
    [InlineData("16384", 16_384, false)]
    [InlineData("99999", 16_384, false)]
    public async Task The_least_RSA_key_is_never_smaller_than_the_module_takes(string size, int expected, bool isReported)
    {
        SshResolvedHost host = await new FakeMachine($"RequiredRSASize {size}").ResolveAsync();

        Assert.Equal(expected, host.Options.Algorithms.MinimumRsaKeySize);
        Assert.Equal(isReported ? 1 : 0, host.NotApplied.Count);
        Assert.DoesNotContain(host.NotApplied, static one => one.IsSecurityRelevant);
    }

    private static string Show(string option, SshAlgorithms algorithms) =>
        option switch
        {
            "KexAlgorithms" => Join(algorithms.KeyExchanges, SshAlgorithmNames.NameOf),
            "Ciphers" => Join(algorithms.Ciphers, SshAlgorithmNames.NameOf),
            "MACs" => Join(algorithms.Macs, SshAlgorithmNames.NameOf),
            "CASignatureAlgorithms" => Join(algorithms.AuthoritySignatures!, SshSignatureAlgorithms.NameOf),
            "HostKeyAlgorithms" => ShowBoth(algorithms.HostKeys, algorithms.HostCertificates),
            _ => ShowBoth(algorithms.UserKeys, algorithms.UserCertificates),
        };

    private static string ShowBoth(IReadOnlyList<SshSignatureAlgorithm> keys, IReadOnlyList<SshSignatureAlgorithm>? certificates)
    {
        string plain = Join(keys, SshSignatureAlgorithms.NameOf);
        return certificates is null ? plain : $"{plain} / {Join(certificates, SshSignatureAlgorithms.CertificateNameOf)}";
    }

    private static string Join<T>(IReadOnlyList<T> algorithms, Func<T, string> nameOf) =>
        algorithms.Count == 0 ? "none" : string.Join(' ', algorithms.Select(nameOf));
}
