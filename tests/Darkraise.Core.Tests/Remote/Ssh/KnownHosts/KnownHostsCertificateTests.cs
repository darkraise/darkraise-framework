using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// What a verifier makes of @cert-authority lines and of the certificates that hosts show. The host's key is New everywhere, and
// a clock that the test moves says what is valid. Every verifier names its read-only files: by default it reads those of the
// machine.
public sealed class KnownHostsCertificateTests : IDisposable
{
    private const string Host = "host.example.org";

    // 2026-10-16 00:00:00 UTC, where a ManualClock begins, in seconds since 1970.
    private const ulong Now = 1_792_108_800;

    // Of the line that a connect logs once it has found the question of another one, whose answer it takes from there on.
    private const string Waits = "waits for the answer";

    private static readonly RemoteEndpoint Endpoint = new(Host, 22);

    // The authority that the files name, and two that they do not.
    private static readonly SshPrivateKey Authority = PeerKeys.EcdsaP256Host;
    private static readonly SshPrivateKey Stranger = PeerKeys.OtherEd25519Host;
    private static readonly SshPrivateKey OtherStranger = PeerKeys.Ed25519Host;

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Trusted => $"@cert-authority * {Authority.PublicKey}\n";

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_line_with_an_authority_trusts_its_certificates_for_the_hosts_it_covers()
    {
        (string Hosts, int Port, bool Covers)[] rows =
        [
            (Host, 22, true),
            ("*", 22, true),
            ("*.EXAMPLE.org", 22, true),
            (HashedHost, 22, true),
            // Behind a marker a '#' makes no comment.
            ($"#,{Host}", 22, true),
            // A line that names no port holds on every port.
            (Host, 2222, true),
            (HashedHost, 2222, true),
            ($"[{Host}]:2222", 2222, true),
            ("[*]:22??", 2222, true),
            (HashedHostOn2222, 2222, true),
            ($"[{Host}]:2222", 22, false),
            (HashedHostOn2222, 22, false),
            ($"[{Host}]:2223", 2222, false),
            ("other.example.org", 22, false),
            ($"*.example.org,!{Host}", 22, false),
            ($"*.example.org,!{Host}", 2222, false),
            // Another marker, a marker behind the marker, none, and one in front of a line that is a comment.
            ($"@cert-Authority {Host}", 22, false),
            ($"@revoked {Host}", 22, false),
            ($"@cert-authority {Host}", 22, false),
        ];
        List<string> wrong = [];
        foreach ((string hosts, int port, bool covers) in rows)
        {
            var context = new HostKeyContext(new RemoteEndpoint(Host, port), Key(New)) { Certificate = Certify() };
            string line = $"@cert-authority {hosts} {Authority.PublicKey}\n";
            foreach (bool isReadOnly in new[] { false, true })
            {
                List<HostKeyPrompt> prompts = [];
                KnownHostsFile user = _folder.Write(isReadOnly ? "" : line);
                var verifier = new KnownHostsVerifier(user, Answer(HostKeyAnswer.AcceptOnce, prompts))
                {
                    ReadOnlyFiles = [Another("system", isReadOnly ? line : "")],
                    Time = new ManualClock(),
                };

                HostKeyDecision decision = await verifier.VerifyAsync(context, Token);

                // To the file itself the host is unknown, whoever vouches for it.
                KnownHostsFile file = isReadOnly ? verifier.ReadOnlyFiles[0] : user;
                HostKeyStatus status = await file.LookupAsync(context.Endpoint, context.Key, Token);
                bool isRight = covers
                    ? decision == HostKeyDecision.AcceptCertificate && prompts.Count == 0
                    : decision == HostKeyDecision.Accept
                        && prompts is [{ Status: HostKeyStatus.Unknown, CertificateProblem: null }];
                if (!isRight || status != HostKeyStatus.Unknown)
                {
                    wrong.Add($"{hosts} on port {port}: {decision}, {status}, {string.Join(", ", prompts)}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // In each row the key is unknown, changed and known. Only a known key needs nobody to say yes to it.
    [Fact]
    public async Task A_certificate_that_does_not_count_leaves_the_key_and_the_prompt_is_told_why()
    {
        List<string> wrong = [];
        foreach ((HostKeyContext context, HostCertificateProblem problem, string words) in Flawed())
        {
            await CheckAsync("", HostKeyStatus.Unknown, problem);
            await CheckAsync($"{Host} {Old}\n", HostKeyStatus.Changed, problem);
            // Nobody covers the host, so nothing is wrong whatever it has shown.
            await CheckAsync("", HostKeyStatus.Unknown, told: null, authorities: "");

            KnownHostsVerifier knows = Verifier($"{Trusted}{Host} {New}\n", NeverAsked);
            Assert.Equal(HostKeyDecision.Accept, await knows.VerifyAsync(context, Token));

            async Task CheckAsync(string own, HostKeyStatus status, HostCertificateProblem? told, string? authorities = null)
            {
                List<HostKeyPrompt> prompts = [];
                string content = (authorities ?? Trusted) + own;
                KnownHostsVerifier verifier = Verifier(content, Answer(HostKeyAnswer.Reject, prompts), asksAboutChanged: true);

                SshHostKeyException refused = await RefusedAsync(verifier, context);

                HostKeyPrompt prompt = Assert.Single(prompts);
                bool saysWhy = refused.Message.Contains(words, StringComparison.Ordinal);
                if (
                    prompt.Status != status
                    || prompt.CertificateProblem != told
                    || !ReferenceEquals(prompt.Context, context)
                    || prompt.KnownKeys.Count != (own.Length == 0 ? 0 : 1)
                    || refused.Status != status
                    || saysWhy != (told is not null)
                )
                {
                    wrong.Add($"{problem}, {content}: {prompt}; {refused.Message}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // The way of a program without a person at it. Whoever reads its log learns what was known of the key and what was wrong with
    // the certificate.
    [Fact]
    public async Task Without_a_prompt_a_certificate_that_does_not_count_ends_in_a_refusal_that_says_why()
    {
        List<string> wrong = [];
        foreach ((HostKeyContext context, HostCertificateProblem problem, string words) in Flawed())
        {
            foreach ((string own, HostKeyStatus status) in new[] { ("", HostKeyStatus.Unknown), (Old, HostKeyStatus.Changed) })
            {
                string content = own.Length == 0 ? Trusted : $"{Trusted}{Host} {own}\n";
                KnownHostsVerifier verifier = Verifier(content, prompt: null);

                SshHostKeyException refused = await RefusedAsync(verifier, context);

                if (
                    refused.Status != status
                    || !ReferenceEquals(refused.Context, context)
                    || !refused.Message.Contains("An authority covers the host", StringComparison.Ordinal)
                    || !refused.Message.Contains(words, StringComparison.Ordinal)
                    || _folder.Read() != content
                )
                {
                    wrong.Add($"{problem}, {status}: {refused.Status}, {refused.Message}");
                }
            }

            // Nothing but the certificate stood in the way: a key that is known needs none.
            KnownHostsVerifier knows = Verifier($"{Trusted}{Host} {New}\n", prompt: null);
            Assert.Equal(HostKeyDecision.Accept, await knows.VerifyAsync(context, Token));
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        KnownHostsVerifier trusts = Verifier(Trusted, prompt: null);
        Assert.Equal(HostKeyDecision.AcceptCertificate, await trusts.VerifyAsync(Context(Certify()), Token));
    }

    // A host that was installed again shows another key than before and a new certificate over it. The authority has the last
    // word, silently, and the old key stays where it is.
    [Fact]
    public async Task A_valid_certificate_wins_over_the_other_keys_that_a_host_is_known_by()
    {
        (string User, string System)[] rows =
        [
            ($"{Trusted}{Host} {Old}\n", ""),
            ($"{Host} {Old}\n{Trusted}", ""),
            ($"{Trusted}{Host} {Rsa}\n{Host} {Old}\n{HashedHost} {Third}\n", ""),
            (Trusted, $"{Host} {Old}\n"),
            ($"{Host} {Old}\n", Trusted),
        ];
        foreach ((string user, string system) in rows)
        {
            var log = new RecordingLogger();
            var verifier = new KnownHostsVerifier(_folder.Write(user), NeverAsked)
            {
                Logger = log,
                ReadOnlyFiles = [Another("system", system)],
                Time = new ManualClock(),
            };

            Assert.Equal(HostKeyDecision.AcceptCertificate, await verifier.VerifyAsync(Context(Certify()), Token));

            Assert.Equal(user, _folder.Read());
            Assert.StartsWith("The certificate of", Assert.Single(log.Lines), StringComparison.Ordinal);

            // The key by itself is that of a stranger still.
            SshHostKeyException refused = await RefusedAsync(
                new KnownHostsVerifier(_folder.Write(user)) { ReadOnlyFiles = verifier.ReadOnlyFiles },
                Context(null)
            );
            Assert.Equal(HostKeyStatus.Changed, refused.Status);
        }
    }

    // An authority may keep its own key on a device that has to be touched for each certificate.
    [Fact]
    public async Task An_authority_may_be_a_security_key()
    {
        foreach (
            SshSignatureAlgorithm algorithm in new[]
            {
                SshSignatureAlgorithm.SecurityKeyEd25519,
                SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            }
        )
        {
            SshPrivateKey authority = SoftwareSecurityKey.Create(algorithm);
            string line = $"@cert-authority *.example.org {authority.PublicKey}\n";
            KnownHostsVerifier verifier = Verifier(line, NeverAsked);

            Assert.Equal(
                HostKeyDecision.AcceptCertificate,
                await verifier.VerifyAsync(Context(Certify(authority: authority)), Token)
            );
            Assert.Equal(SshCertificate.KeyTypes, await verifier.GetKnownKeyTypesAsync(Endpoint, Token));

            // The same numbers for another application are another key.
            SshPrivateKey other = SoftwareSecurityKey.Create(algorithm, application: "ssh:other");
            List<HostKeyPrompt> prompts = [];
            KnownHostsVerifier asks = Verifier(line, Answer(HostKeyAnswer.Reject, prompts));
            await RefusedAsync(asks, Context(Certify(authority: other)));
            HostKeyContext strict = Context(Certify(authority: authority)) with
            {
                AuthoritySignatures = [SshSignatureAlgorithm.Ed25519],
            };
            await RefusedAsync(asks, strict);
            Assert.Equal(
                [HostCertificateProblem.UntrustedAuthority, HostCertificateProblem.AlgorithmNotAllowed],
                prompts.Select(prompt => prompt.CertificateProblem).ToArray()
            );

            // Nobody asks an authority whether its key was touched.
            SshPrivateKey untouched = SoftwareSecurityKey.Create(algorithm, flags: 0);
            Assert.Equal(
                HostKeyDecision.AcceptCertificate,
                await verifier.VerifyAsync(Context(Certify(authority: untouched)), Token)
            );

            // One that is lost is revoked like any other.
            KnownHostsVerifier revokes = Verifier($"{line}@revoked * {authority.PublicKey}\n", NeverAsked);
            SshHostKeyException refused = await RefusedAsync(revokes, Context(Certify(authority: authority)));
            Assert.Equal(HostKeyStatus.Revoked, refused.Status);
        }
    }

    // A callback that accepts new hosts by itself, as the constructor's documentation has it.
    [Fact]
    public async Task A_callback_can_accept_new_hosts_that_no_authority_covers()
    {
        static ValueTask<HostKeyAnswer> Callback(HostKeyPrompt prompt, CancellationToken cancellationToken) =>
            ValueTask.FromResult(
                prompt is { Status: HostKeyStatus.Unknown, CertificateProblem: null }
                    ? HostKeyAnswer.AcceptAndRemember
                    : HostKeyAnswer.Reject
            );

        KnownHostsVerifier verifier = Verifier($"@cert-authority {Host} {Authority.PublicKey}\n", Callback);
        await RefusedAsync(verifier, Context(null));
        await RefusedAsync(verifier, Context(Certify(before: Now)));

        var other = new RemoteEndpoint("other.example.org", 22);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(other, Key(New)), Token));
    }

    [Fact]
    public async Task A_certificate_counts_from_its_first_moment_to_the_last_before_its_end()
    {
        var clock = new ManualClock();
        List<HostKeyPrompt> prompts = [];
        var verifier = new KnownHostsVerifier(_folder.Write(Trusted), Answer(HostKeyAnswer.AcceptOnce, prompts))
        {
            ReadOnlyFiles = [],
            Time = clock,
        };
        HostKeyContext context = Context(Certify(after: Now + 10, before: Now + 20));

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(HostKeyDecision.AcceptCertificate, await verifier.VerifyAsync(context, Token));
        clock.Advance(TimeSpan.FromSeconds(10) - TimeSpan.FromTicks(1));
        Assert.Equal(HostKeyDecision.AcceptCertificate, await verifier.VerifyAsync(context, Token));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));

        Assert.Equal(
            [HostCertificateProblem.NotYetValid, HostCertificateProblem.Expired],
            prompts.Select(prompt => prompt.CertificateProblem).ToArray()
        );
    }

    // Each host here would be trusted by its certificate, and by its key too, were it not for the line that revokes.
    [Fact]
    public async Task A_revoked_key_and_a_revoked_authority_are_refused_without_a_question()
    {
        string stranger = new CertificateBuilder(Key(New), Stranger) { Role = 2 }.Line();
        string broken = new CertificateBuilder(Key(New), Stranger) { Field = BreakSignature }.Line();
        string overAuthority = new CertificateBuilder(Authority.PublicKey, Stranger) { Field = BreakSignature }.Line();
        (string User, string System, int Port, string File, int Line, bool IsAuthority)[] rows =
        [
            ("", $"# lost\n@revoked * {New}\n", 22, "system", 2, false),
            ("", $"@revoked {Host} {Authority.PublicKey}\n", 22, "system", 1, true),
            // In the file that names the authority, in front of that line.
            ($"\n@revoked {HashedHost} {Authority.PublicKey}\n", "", 22, "known_hosts", 2, true),
            // Without a port it holds on every port.
            ("", $"@revoked {Host} {Authority.PublicKey}\n", 2222, "system", 1, true),
            ("", $"@revoked [{Host}]:2222 {New}\n", 2222, "system", 1, false),
            // A certificate stands for the key in it, whoever signed it and whether or not the signature is right.
            ("", $"@revoked * {stranger}\n", 22, "system", 1, false),
            ("", $"@revoked * {broken}\n", 22, "system", 1, false),
            ("", $"@revoked * {overAuthority}\n", 22, "system", 1, true),
            // The host's own key is named first, and of several lines the first one.
            ($"@revoked * {New}\n", $"@revoked * {Authority.PublicKey}\n@revoked * {New}\n", 22, "known_hosts", 1, false),
        ];
        List<string> wrong = [];
        foreach ((string user, string system, int port, string file, int line, bool isAuthority) in rows)
        {
            string own = port == 22 ? Host : $"[{Host}]:{port}";
            var verifier = new KnownHostsVerifier(_folder.Write($"{user}{Trusted}{own} {New}\n"), NeverAsked)
            {
                ReadOnlyFiles = [Another("system", system)],
                Time = new ManualClock(),
            };
            var context = new HostKeyContext(new RemoteEndpoint(Host, port), Key(New)) { Certificate = Certify() };

            SshHostKeyException refused = await RefusedAsync(verifier, context);

            bool namesAuthority = refused.Message.Contains(Authority.PublicKey.Fingerprint, StringComparison.Ordinal);
            if (
                refused.Status != HostKeyStatus.Revoked
                || !refused.Message.Contains($"{_folder.PathOf(file)}:{line}.", StringComparison.Ordinal)
                || !refused.Message.Contains(NewFingerprint, StringComparison.Ordinal)
                || namesAuthority != isAuthority
            )
            {
                wrong.Add($"{user}|{system}|{port}: {refused.Status}, {refused.Message}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Who has lost trust elsewhere is trusted here as before: the authority, the host's key, and a key in a certificate. The rows
    // that cover the host are the same lines where they do count.
    [Fact]
    public async Task A_line_that_revokes_for_other_hosts_changes_nothing_for_this_one()
    {
        string certificate = new CertificateBuilder(Key(New), Stranger) { Role = 2 }.Line();
        string overAuthority = new CertificateBuilder(Authority.PublicKey, Stranger).Line();
        (string Hosts, int Port, bool Covers)[] rows =
        [
            ("other.example.org", 22, false),
            ($"*.example.org,!{Host}", 22, false),
            ($"[{Host}]:2222", 22, false),
            (HashedHostOn2222, 22, false),
            ("other.example.org", 2222, false),
            ($"[{Host}]:2223", 2222, false),
            ("[*.example.org]:22", 2222, false),
            ("*.example.org", 22, true),
            ($"[{Host}]:2222", 2222, true),
            (HashedHostOn2222, 2222, true),
        ];
        List<string> wrong = [];
        foreach ((string hosts, int port, bool covers) in rows)
        {
            var endpoint = new RemoteEndpoint(Host, port);
            foreach (string revoked in new[] { $"{Authority.PublicKey}", New, certificate, overAuthority })
            {
                string line = $"@revoked {hosts} {revoked}\n";
                foreach (bool isReadOnly in new[] { false, true })
                {
                    var verifier = new KnownHostsVerifier(_folder.Write(isReadOnly ? Trusted : line + Trusted), NeverAsked)
                    {
                        ReadOnlyFiles = [Another("system", isReadOnly ? line : "")],
                        Time = new ManualClock(),
                    };
                    var context = new HostKeyContext(endpoint, Key(New)) { Certificate = Certify() };

                    HostKeyDecision? decision = null;
                    Exception? thrown = await Record.ExceptionAsync(async () =>
                        decision = await verifier.VerifyAsync(context, Token)
                    );

                    IReadOnlyList<string> types = await verifier.GetKnownKeyTypesAsync(endpoint, Token);
                    bool isRight = covers
                        ? (thrown as SshHostKeyException)?.Status == HostKeyStatus.Revoked
                        : decision == HostKeyDecision.AcceptCertificate && types.SequenceEqual(SshCertificate.KeyTypes);
                    if (!isRight)
                    {
                        wrong.Add($"{line.TrimEnd()} on port {port}: {decision}, {thrown?.Message}, {types.Count} types");
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Whoever wrote the line believes that a key is out of use, and it is not. So the log names the line, each time that a host
    // is judged which it covers.
    [Fact]
    public async Task A_line_that_should_revoke_and_cannot_be_read_is_named_in_a_warning()
    {
        string certificate = new CertificateBuilder(Key(New), Stranger) { Role = 2 }.Line();
        string blob = certificate.Split(' ')[1];
        // The name of the type and nothing behind it.
        const string Empty = "ssh-ed25519-cert-v01@openssh.com AAAAIHNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29t";
        (string Line, bool IsNamed)[] rows =
        [
            ($"@revoked * {Empty}", true),
            ($"@revoked {HashedHost} {Empty}", true),
            // Cut in the middle, of another type than it says, no base64, and nothing at all.
            ($"@revoked * ssh-ed25519-cert-v01@openssh.com {blob[..200]}", true),
            ($"@revoked * ssh-rsa-cert-v01@openssh.com {blob}", true),
            ("@revoked * ssh-ed25519-cert-v01@openssh.com !!!!", true),
            ($"@revoked * {New[..^8]}", true),
            ($"@revoked {Host}", true),
            // One that can be read, one of a type that nobody here knows, and lines that say nothing about this host.
            ($"@revoked * {Third}", false),
            ($"@revoked * {Dss}", false),
            ($"@revoked other.example.org {Empty}", false),
            ($"@revoked [{Host}]:2222 {Empty}", false),
            ($"#@revoked * {Empty}", false),
            // An authority that cannot be read vouches for nobody, which is the safe side, and so is a key.
            ($"@cert-authority {Host} {Empty}", false),
            ($"{Host} {Empty}", false),
        ];
        List<string> wrong = [];
        foreach ((string line, bool isNamed) in rows)
        {
            var log = new RecordingLogger();
            var verifier = new KnownHostsVerifier(_folder.Write($"{Host} {New}\n"), NeverAsked)
            {
                Logger = log,
                ReadOnlyFiles = [Another("system", $"# lost\n{line}\n")],
                Time = new ManualClock(),
            };

            HostKeyDecision decision = await verifier.VerifyAsync(Context(null), Token);

            string[] warnings = [.. log.Lines.Where(static said => said.StartsWith("Warning: ", StringComparison.Ordinal))];
            string warning =
                $"Warning: {_folder.PathOf("system")}:2 should revoke a key for {Host}:22 and revokes none, because what it holds cannot be read.";
            if (decision != HostKeyDecision.Accept || !warnings.SequenceEqual(isNamed ? [warning] : []))
            {
                wrong.Add($"{line}: {decision}, {string.Join(" | ", log.Lines)}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));

        // Every such line of every file, also where the host is refused for another one, and once however often the files are read.
        var all = new RecordingLogger();
        KnownHostsVerifier refuses = Verifier($"@revoked * {Empty}\n@revoked {Host}\n@revoked * {New}\n", NeverAsked, all);
        await RefusedAsync(refuses, Context(null));
        Assert.Equal(["1", "2"], WarnedLines(all));

        var once = new RecordingLogger();
        await Verifier($"@revoked * {Empty}\n", Answer(HostKeyAnswer.AcceptOnce), once).VerifyAsync(Context(null), Token);
        Assert.Equal(["1"], WarnedLines(once));

        string[] WarnedLines(RecordingLogger log) =>
            [
                .. log.Lines.Select(line =>
                {
                    Assert.StartsWith($"Warning: {_folder.FilePath}:", line, StringComparison.Ordinal);
                    return line[$"Warning: {_folder.FilePath}:".Length..].Split(' ')[0];
                }),
            ];
    }

    [Fact]
    public async Task A_revoked_certificate_revokes_its_key_for_the_file_too()
    {
        string certificate = new CertificateBuilder(Key(New), Stranger) { Role = 2 }.Line("lost");
        KnownHostsFile file = _folder.Write($"{Host} {New}\n@revoked * {certificate}\n");

        Assert.Equal(HostKeyStatus.Revoked, await file.LookupAsync(Endpoint, Key(New), Token));
        // So does one that no host could show, because it names more hosts than the limits allow.
        var wide = new CertificateBuilder(Key(New), Stranger)
        {
            Role = 2,
            Principals = [.. Enumerable.Repeat(Host, RemoteLimits.Default.MaxCertificateEntries + 1)],
        };
        Assert.Throws<SshKeyException>(() => wide.Certificate());
        _folder.Write($"{Host} {New}\n@revoked * {wide.Line()}\n");
        Assert.Equal(HostKeyStatus.Revoked, await file.LookupAsync(Endpoint, Key(New), Token));
        // One that cannot be read says nothing.
        _folder.Write(
            $"{Host} {New}\n@revoked * ssh-ed25519-cert-v01@openssh.com AAAAIHNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29t\n"
        );
        Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(Endpoint, Key(New), Token));
    }

    // It vouches for nobody. Its line still says that the host ought to show a certificate, so whoever is asked about the bare
    // key hears that one is missing. A line that cannot be read says nothing.
    [Fact]
    public async Task An_authority_that_cannot_vouch_for_anybody_still_covers_the_host()
    {
        string certificate = new CertificateBuilder(Authority.PublicKey, Stranger).Line();
        const HostCertificateProblem Missing = HostCertificateProblem.Missing;
        (string Content, HostCertificateProblem? Expected)[] rows =
        [
            ($"@cert-authority * {Dss}\n", Missing),
            ($"@cert-authority * {certificate}\n", Missing),
            ($"@cert-authority * {Authority.PublicKey}\n@revoked * {Authority.PublicKey}\n", Missing),
            ($"@revoked {Host} {Authority.PublicKey}\n@cert-authority * {Authority.PublicKey}\n", Missing),
            ($"@cert-authority other.example.org {Dss}\n", null),
            ($"@cert-authority * {Authority.PublicKey.KeyType} AAAA\n", null),
            ("@cert-authority *\n", null),
            ($"@cert-authority @cert-authority * {Authority.PublicKey}\n", null),
        ];
        foreach ((string content, HostCertificateProblem? expected) in rows)
        {
            List<HostKeyPrompt> prompts = [];
            KnownHostsVerifier verifier = Verifier(content, Answer(HostKeyAnswer.AcceptOnce, prompts));

            Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(null), Token));

            HostKeyPrompt prompt = Assert.Single(prompts);
            Assert.Equal((HostKeyStatus.Unknown, expected), (prompt.Status, prompt.CertificateProblem));
            Assert.Empty(await verifier.GetKnownKeyTypesAsync(Endpoint, Token));
        }

        // A certificate has an authority then that is not trusted, whoever signed it.
        List<HostKeyPrompt> told = [];
        KnownHostsVerifier unknownType = Verifier($"@cert-authority * {Dss}\n", Answer(HostKeyAnswer.Reject, told));
        await RefusedAsync(unknownType, Context(Certify()));
        Assert.Equal(HostCertificateProblem.UntrustedAuthority, Assert.Single(told).CertificateProblem);

        // A key that is known needs no authority.
        KnownHostsVerifier knows = Verifier($"@cert-authority * {Dss}\n{Host} {New}\n", NeverAsked);
        Assert.Equal(HostKeyDecision.Accept, await knows.VerifyAsync(Context(null), Token));
        Assert.Equal(HostKeyDecision.Accept, await knows.VerifyAsync(Context(Certify()), Token));

        // Of two authorities the one that is not revoked goes on to vouch.
        string both = $"{Trusted}@cert-authority * {Stranger.PublicKey}\n@revoked * {Stranger.PublicKey}\n";
        KnownHostsVerifier other = Verifier(both, NeverAsked);
        Assert.Equal(HostKeyDecision.AcceptCertificate, await other.VerifyAsync(Context(Certify()), Token));
        SshHostKeyException refused = await RefusedAsync(other, Context(Certify(authority: Stranger)));
        Assert.Equal(HostKeyStatus.Revoked, refused.Status);
    }

    // An authority's own key in a line without a marker is the host's key and no authority.
    [Fact]
    public async Task A_line_without_a_marker_names_no_authority()
    {
        List<HostKeyPrompt> prompts = [];
        KnownHostsVerifier verifier = Verifier(
            $"{Host} {Authority.PublicKey}\n",
            Answer(HostKeyAnswer.Reject, prompts),
            asksAboutChanged: true
        );

        SshHostKeyException refused = await RefusedAsync(verifier, Context(Certify()));

        Assert.Equal(HostKeyStatus.Changed, refused.Status);
        Assert.Null(Assert.Single(prompts).CertificateProblem);
        Assert.Equal([Authority.PublicKey.KeyType], (await verifier.GetKnownKeyTypesAsync(Endpoint, Token)).ToArray());
    }

    // The policy of the connection has no algorithm for the key alone, as with HostKeys = [].
    [Fact]
    public async Task Where_only_certificates_are_taken_nobody_is_asked_about_the_key()
    {
        string known = $"{Host} {New}\n";
        string unknownType = $"@cert-authority * {Dss}\n";
        string revoked = $"{Trusted}@revoked * {Authority.PublicKey}\n";
        string authority = $"{Authority.PublicKey.KeyType} {Authority.PublicKey.Fingerprint}";
        KnownHostsVerifier trusts = Verifier(Trusted + known, NeverAsked);
        Assert.Equal(
            HostKeyDecision.AcceptCertificate,
            await trusts.VerifyAsync(Context(Certify()) with { AllowsBareKey = false }, Token)
        );

        (string Content, SshCertificate? Certificate, HostKeyStatus? Status, string Words)[] rows =
        [
            (Trusted + known, Certify(before: Now), null, "valid until 2026-10-16 00:00:00Z"),
            (Trusted, Certify(before: Now), null, "valid until 2026-10-16 00:00:00Z"),
            (Trusted + known, Certify(authority: Stranger), null, "not trusted for the host"),
            (Trusted + known, null, null, "it has shown none"),
            (known, Certify(), null, "no authority in the known_hosts files covers the host"),
            (unknownType + known, null, null, "it has shown none"),
            (unknownType + known, Certify(), null, "not trusted for the host"),
            ($"{Trusted}@revoked * {New}\n", Certify(before: Now), HostKeyStatus.Revoked, "is revoked by"),
            // A revoked authority: its certificate says more than that none counts, and a host that shows none owes one still.
            (revoked + known, Certify(), HostKeyStatus.Revoked, $"{authority}, which is revoked by {_folder.FilePath}:2."),
            (revoked + known, null, null, "it has shown none"),
            (revoked + known, Certify(authority: Stranger), null, "not trusted for the host"),
        ];
        foreach ((string content, SshCertificate? certificate, HostKeyStatus? status, string words) in rows)
        {
            KnownHostsVerifier verifier = Verifier(content, NeverAsked);
            HostKeyContext context = Context(certificate) with { AllowsBareKey = false };

            SshHostKeyException refused = await RefusedAsync(verifier, context);

            Assert.Equal(status, refused.Status);
            Assert.Same(context, refused.Context);
            Assert.Null(refused.InnerException);
            Assert.Contains(words, refused.Message, StringComparison.Ordinal);
            if (status is null)
            {
                Assert.Contains("takes only a certificate from the host", refused.Message, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_may_revoke_what_a_certificate_vouches_for()
    {
        Directory.CreateDirectory(_folder.PathOf("directory"));
        var directory = new KnownHostsFile(_folder.PathOf("directory"));
        var verifier = new KnownHostsVerifier(_folder.Write(Trusted), NeverAsked)
        {
            ReadOnlyFiles = [directory],
            Time = new ManualClock(),
        };

        SshHostKeyException refused = await RefusedAsync(verifier, Context(Certify()));

        Assert.Null(refused.Status);
        Assert.IsType<UnauthorizedAccessException>(refused.InnerException);
        Assert.Empty(await verifier.GetKnownKeyTypesAsync(Endpoint, Token));
    }

    // A yes that is not remembered counts for the one who waits as well: nothing in the file speaks for the key then.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyAnswer.AcceptOnce)]
    [InlineData(HostKeyAnswer.AcceptAndRemember)]
    public async Task Connects_whose_certificates_fail_alike_ask_once(HostKeyAnswer answer)
    {
        var person = new KnownHostsPerson();
        var log = new RecordingLogger();
        KnownHostsVerifier verifier = Verifier(Trusted, person.AskAsync, log);
        Task<HostKeyDecision> first = VerifyAsync(verifier, Certify(before: Now, serial: 1));
        KnownHostsQuestion question = await person.NextAsync();
        Task<HostKeyDecision> second = VerifyAsync(verifier, Certify(before: Now - 5, serial: 2));
        await log.WaitForAsync(Waits, Token);

        question.Answer.SetResult(answer);

        Assert.Equal([HostKeyDecision.Accept, HostKeyDecision.Accept], await Task.WhenAll(first, second));
        Assert.Equal(1, person.Asked);
        Assert.Equal(answer == HostKeyAnswer.AcceptOnce ? Trusted : $"{Trusted}{Host} {New}\n", _folder.Read());
    }

    [Fact(Timeout = 30_000)]
    public async Task Connects_whose_certificates_fail_for_different_reasons_ask_each()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Verifier(Trusted, person.AskAsync);
        SshCertificate?[] certificates = [null, Certify(before: Now), Certify(authority: Stranger), Certify(role: 1)];
        Task<HostKeyDecision>[] connects = [.. certificates.Select(certificate => VerifyAsync(verifier, certificate))];

        // All of them are open at once, in no order.
        List<KnownHostsQuestion> questions = [];
        while (questions.Count < certificates.Length)
        {
            questions.Add(await person.NextAsync());
        }

        Assert.Equal(
            [
                HostCertificateProblem.Missing,
                HostCertificateProblem.UntrustedAuthority,
                HostCertificateProblem.NotForHosts,
                HostCertificateProblem.Expired,
            ],
            questions.Select(question => question.Prompt.CertificateProblem).Order().ToArray()
        );
        questions.ForEach(question => question.Answer.SetResult(HostKeyAnswer.AcceptOnce));
        await Task.WhenAll(connects);
        Assert.Equal(certificates.Length, person.Asked);
    }

    // Both hosts name an authority that is not trusted, so one question is put. By the time of the answer the authority that the
    // one who waits has named is revoked, or trusted.
    [Fact(Timeout = 30_000)]
    public async Task A_yes_to_one_certificate_is_none_to_another_that_has_come_to_be_judged_otherwise()
    {
        foreach (bool isRevoked in new[] { true, false })
        {
            var person = new KnownHostsPerson();
            var log = new RecordingLogger();
            KnownHostsVerifier verifier = Verifier(Trusted, person.AskAsync, log);
            Task<HostKeyDecision> first = VerifyAsync(verifier, Certify(authority: Stranger));
            KnownHostsQuestion question = await person.NextAsync();
            Task<HostKeyDecision> second = VerifyAsync(verifier, Certify(authority: OtherStranger));
            await log.WaitForAsync(Waits, Token);

            _folder.Write($"{Trusted}{(isRevoked ? "@revoked" : "@cert-authority")} * {OtherStranger.PublicKey}\n");
            question.Answer.SetResult(HostKeyAnswer.AcceptOnce);

            Assert.Equal(HostKeyDecision.Accept, await first);
            if (isRevoked)
            {
                SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => second);
                Assert.Equal(HostKeyStatus.Revoked, refused.Status);
            }
            else
            {
                Assert.Equal(HostKeyDecision.AcceptCertificate, await second);
            }

            Assert.Equal(1, person.Asked);
        }
    }

    // While the question is open, somebody else writes to the file. Every question but the first is answered with a no.
    [Fact(Timeout = 30_000)]
    public async Task An_answer_that_accepts_holds_as_long_as_the_authorities_are_those_of_the_question()
    {
        const HostCertificateProblem Missing = HostCertificateProblem.Missing;
        const HostCertificateProblem Untrusted = HostCertificateProblem.UntrustedAuthority;
        SshCertificate certificate = Certify();
        string other = $"@cert-authority * {Stranger.PublicKey}\n";
        string elsewhere = $"@cert-authority other.example.org {Authority.PublicKey}\n";
        string unknownType = $"@cert-authority * {Dss}\n";
        (
            string Before,
            SshCertificate? Certificate,
            string Meanwhile,
            HostCertificateProblem?[] Asked,
            HostKeyDecision? Decision,
            HostKeyStatus? Refused
        )[] rows =
        [
            // Nothing that has to do with this host and its certificate.
            ("", certificate, elsewhere, [null], HostKeyDecision.Accept, null),
            (Trusted, null, Trusted + elsewhere, [Missing], HostKeyDecision.Accept, null),
            (other, certificate, elsewhere + other, [Untrusted], HostKeyDecision.Accept, null),
            // The authority vouches for nobody any more, and still a certificate is missing.
            (Trusted, null, $"{Trusted}@revoked * {Authority.PublicKey}\n", [Missing], HostKeyDecision.Accept, null),
            // The authority of the certificate is trusted now: nothing is left to ask or to store.
            ("", certificate, Trusted, [null], HostKeyDecision.AcceptCertificate, null),
            (other, certificate, Trusted, [Untrusted], HostKeyDecision.AcceptCertificate, null),
            // The first contact was one with a host that should show a certificate, and the other way round.
            ("", null, Trusted, [null, Missing], null, HostKeyStatus.Unknown),
            ("", null, unknownType, [null, Missing], null, HostKeyStatus.Unknown),
            ("", certificate, other, [null, Untrusted], null, HostKeyStatus.Unknown),
            (Trusted, null, "", [Missing, null], null, HostKeyStatus.Unknown),
            ("", certificate, $"@revoked * {Authority.PublicKey}\n", [null], null, HostKeyStatus.Revoked),
        ];
        List<string> wrong = [];
        foreach (
            (
                string before,
                SshCertificate? shown,
                string meanwhile,
                HostCertificateProblem?[] asked,
                HostKeyDecision? decision,
                HostKeyStatus? status
            ) in rows
        )
        {
            foreach (HostKeyAnswer answer in new[] { HostKeyAnswer.AcceptOnce, HostKeyAnswer.AcceptAndRemember })
            {
                List<HostCertificateProblem?> questions = [];
                KnownHostsVerifier verifier = Verifier(
                    before,
                    (prompt, _) =>
                    {
                        questions.Add(prompt.CertificateProblem);
                        if (questions.Count > 1)
                        {
                            return ValueTask.FromResult(HostKeyAnswer.Reject);
                        }

                        _folder.Write(meanwhile);
                        return ValueTask.FromResult(answer);
                    }
                );

                HostKeyDecision? made = null;
                Exception? thrown = await Record.ExceptionAsync(async () =>
                    made = await verifier.VerifyAsync(Context(shown), Token)
                );

                bool isStored = decision == HostKeyDecision.Accept && answer == HostKeyAnswer.AcceptAndRemember;
                if (
                    !questions.SequenceEqual(asked)
                    || made != decision
                    || (thrown as SshHostKeyException)?.Status != status
                    || _folder.Read() != (isStored ? $"{meanwhile}{Host} {New}\n" : meanwhile)
                )
                {
                    wrong.Add(
                        $"{answer}, {before.TrimEnd()} -> {meanwhile.TrimEnd()}\n"
                            + $"asked {string.Join(", ", questions)}; {made}, {thrown?.Message}; file:\n{_folder.Read()}"
                    );
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_certificate_that_becomes_valid_while_a_person_thinks_needs_no_answer()
    {
        var clock = new ManualClock();
        int asked = 0;
        var verifier = new KnownHostsVerifier(
            _folder.Write(Trusted),
            (_, _) =>
            {
                asked++;
                clock.Advance(TimeSpan.FromSeconds(1));
                return ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember);
            }
        )
        {
            ReadOnlyFiles = [],
            Time = clock,
        };

        HostKeyDecision decision = await verifier.VerifyAsync(Context(Certify(after: Now + 1)), Token);

        Assert.Equal(HostKeyDecision.AcceptCertificate, decision);
        Assert.Equal(1, asked);
        Assert.Equal(Trusted, _folder.Read());
    }

    [Fact]
    public async Task The_key_is_stored_and_never_its_certificate_or_an_authority()
    {
        foreach (string content in new[] { "", Trusted, $"{Trusted}{Host} {Old}\n" })
        {
            KnownHostsVerifier verifier = Verifier(content, Answer(HostKeyAnswer.AcceptAndRemember), asksAboutChanged: true);
            HostKeyContext context = Context(Certify(before: Now));

            Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));

            string authorities = content.StartsWith('@') ? Trusted : "";
            Assert.Equal($"{authorities}{Host} {New}\n", _folder.Read());
        }
    }

    [Fact]
    public async Task The_known_types_begin_with_those_of_certificates_where_an_authority_covers_the_host()
    {
        string certificate = new CertificateBuilder(Key(New), Stranger) { Role = 2 }.Line();
        string authority = $"@cert-authority {Host} {Authority.PublicKey}\n";
        (string User, string System, int Port, bool NamesCertificates, string[] Own)[] rows =
        [
            (authority, "", 22, true, []),
            (authority, "", 2222, true, []),
            ($"{Host} {Rsa}\n", $"{authority}* {Old}\n{Host} {New}\n", 22, true, ["ssh-rsa", "ssh-ed25519"]),
            ($"@cert-authority [{Host}]:2222 {Authority.PublicKey}\n{Host} {Rsa}\n", "", 22, false, ["ssh-rsa"]),
            (authority, $"@revoked * {Authority.PublicKey}\n* {Old}\n", 22, false, ["ssh-ed25519"]),
            // As `ssh-keyscan -c` prints it. No authority is named, so nobody could check a certificate.
            ($"{Host} {certificate}\n{Host} {Rsa}\n", "", 22, false, ["ssh-rsa"]),
            ($"{authority}{Host} {certificate}\n", "", 22, true, []),
        ];
        foreach ((string user, string system, int port, bool namesCertificates, string[] own) in rows)
        {
            var verifier = new KnownHostsVerifier(_folder.Write(user)) { ReadOnlyFiles = [Another("system", system)] };

            IReadOnlyList<string> types = await verifier.GetKnownKeyTypesAsync(new RemoteEndpoint(Host, port), Token);

            string[] expected = namesCertificates ? [.. SshCertificate.KeyTypes, .. own] : own;
            Assert.Equal(expected, types.ToArray());
        }

        Assert.Contains("ssh-ed25519-cert-v01@openssh.com", SshCertificate.KeyTypes);
    }

    [Fact]
    public async Task The_log_says_which_line_trusts_a_certificate_and_why_one_does_not_count()
    {
        string place = $"{_folder.FilePath}:2";
        string content = $"# our own\n{Trusted}";
        string revoked = $"@cert-authority * {Stranger.PublicKey}\n{Trusted}@revoked * {Stranger.PublicKey}\n";
        string unknownType = $"# our own\n@cert-authority * {Dss}\n";
        string refused =
            $"Warning: The certificate that {Host}:22 has shown does not count, although {place} names an authority for it: ";
        (string Content, SshCertificate? Certificate, string? Line)[] rows =
        [
            (content, Certify(), $"The certificate of {Host}:22 is trusted by {place}."),
            (content, null, $"{Host}:22 has shown no certificate, although {place} names an authority for it."),
            (content, Certify(before: Now), $"{refused}it was valid until 2026-10-16 00:00:00Z."),
            (content, Certify(authority: Stranger), $"{refused}it names an authority that is not trusted for the host."),
            // The line of an authority that counts is named before that of one that does not.
            (revoked, null, $"{Host}:22 has shown no certificate, although {place} names an authority for it."),
            (unknownType, null, $"{Host}:22 has shown no certificate, although {place} names an authority for it."),
            (unknownType, Certify(), $"{refused}it names an authority that is not trusted for the host."),
            // No authority covers the host.
            ("", Certify(), null),
            ("", null, null),
        ];
        foreach ((string text, SshCertificate? certificate, string? expected) in rows)
        {
            var log = new RecordingLogger();
            KnownHostsVerifier verifier = Verifier(text, Answer(HostKeyAnswer.AcceptOnce), log);

            await verifier.VerifyAsync(Context(certificate), Token);

            // The files are read again for the answer, and nothing is said twice.
            string[] lines = expected is null ? [] : [expected];
            Assert.Equal(lines, log.Lines.ToArray());
        }
    }

    // Anybody on the path can write a certificate that names a trusted authority over a signature that this module cannot check.
    [Fact]
    public async Task A_certificate_that_was_not_verified_is_never_said_to_be_the_authoritys()
    {
        SshCertificate certificate = Unverified();
        Assert.False(certificate.IsSignatureVerified);
        List<HostKeyPrompt> prompts = [];
        var log = new RecordingLogger();
        string content = $"@cert-authority * {PeerKeys.RsaHost.PublicKey}\n";
        KnownHostsVerifier verifier = Verifier(content, Answer(HostKeyAnswer.Reject, prompts), log);

        SshHostKeyException refused = await RefusedAsync(verifier, Context(certificate));

        Assert.Equal(HostCertificateProblem.AlgorithmNotAllowed, Assert.Single(prompts).CertificateProblem);
        Assert.Contains("could not be verified", refused.Message, StringComparison.Ordinal);
        Assert.Contains("could not be verified", Assert.Single(log.Lines), StringComparison.Ordinal);
    }

    private static HostKeyContext Context(SshCertificate? certificate) => new(Endpoint, Key(New)) { Certificate = certificate };

    // Everything that can be wrong with a certificate under Trusted, and what the texts say of it.
    private static (HostKeyContext Context, HostCertificateProblem Problem, string Words)[] Flawed() =>
        [
            (Context(null), HostCertificateProblem.Missing, "has shown no certificate"),
            (Context(Certify(key: Third)), HostCertificateProblem.Missing, "has shown no certificate"),
            (Context(Certify(authority: Stranger)), HostCertificateProblem.UntrustedAuthority, "not trusted for the host"),
            (
                Context(Certify()) with
                {
                    AuthoritySignatures = [SshSignatureAlgorithm.RsaSha512],
                },
                HostCertificateProblem.AlgorithmNotAllowed,
                "in a way that is not allowed"
            ),
            (Context(Certify(role: 1)), HostCertificateProblem.NotForHosts, "certificate of a user"),
            (Context(Certify(after: Now + 1)), HostCertificateProblem.NotYetValid, "not valid before 2026-10-16 00:00:01Z"),
            (Context(Certify(before: Now)), HostCertificateProblem.Expired, "valid until 2026-10-16 00:00:00Z"),
            (Context(Certify(principal: "other.example.org")), HostCertificateProblem.WrongHost, "not for a host of this name"),
            (Context(Certify(option: "force-command")), HostCertificateProblem.CriticalOption, "critical option"),
        ];

    // A certificate that Trusted makes a host trusted by, but for what the test says.
    private static SshCertificate Certify(
        string key = New,
        SshPrivateKey? authority = null,
        uint role = 2,
        string principal = Host,
        ulong after = 0,
        ulong before = ulong.MaxValue,
        string? option = null,
        ulong serial = 0
    ) =>
        new CertificateBuilder(Key(key), authority ?? Authority)
        {
            Role = role,
            Principals = [principal],
            ValidAfter = after,
            ValidBefore = before,
            CriticalOptions = option is null ? [] : [(option, [])],
            Serial = serial,
        }.Certificate();

    // Names the authority RsaHost. The signature is noise under the name of the one that is made with SHA-1, which nobody checks.
    private static SshCertificate Unverified() =>
        new CertificateBuilder(Key(New), PeerKeys.RsaHost)
        {
            Role = 2,
            Principals = [Host],
            Field = static (name, content) =>
                name == "signature" ? [0, 0, 0, 7, .. "ssh-rsa"u8, 0, 0, 1, 0, .. Enumerable.Repeat((byte)0x5A, 256)] : content,
        }.Certificate();

    private static byte[] BreakSignature(string name, byte[] content) =>
        name == "signature" ? [.. content[..^1], (byte)(content[^1] ^ 1)] : content;

    private static Task<HostKeyDecision> VerifyAsync(KnownHostsVerifier verifier, SshCertificate? certificate) =>
        verifier.VerifyAsync(Context(certificate), Token).AsTask();

    private static Task<SshHostKeyException> RefusedAsync(KnownHostsVerifier verifier, HostKeyContext context) =>
        Assert.ThrowsAsync<SshHostKeyException>(() => verifier.VerifyAsync(context, Token).AsTask());

    private static ValueTask<HostKeyAnswer> NeverAsked(HostKeyPrompt prompt, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"asked: {prompt.Status}, {prompt.CertificateProblem}");

    private static Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>> Answer(
        HostKeyAnswer answer,
        List<HostKeyPrompt>? prompts = null
    ) =>
        (prompt, _) =>
        {
            prompts?.Add(prompt);
            return ValueTask.FromResult(answer);
        };

    private KnownHostsVerifier Verifier(
        string content,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? prompt,
        RecordingLogger? log = null,
        bool asksAboutChanged = false
    ) =>
        new(_folder.Write(content), prompt)
        {
            AsksAboutChangedKeys = asksAboutChanged,
            Logger = log,
            ReadOnlyFiles = [],
            Time = new ManualClock(),
        };

    private KnownHostsFile Another(string name, string content)
    {
        File.WriteAllText(_folder.PathOf(name), content);
        return new KnownHostsFile(_folder.PathOf(name));
    }
}
