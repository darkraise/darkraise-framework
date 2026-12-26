using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.KnownHosts;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh;

// HostKeyAlias: the keys of a host are those of another name, in the files as well as in what a person is told.
public sealed class ConfiguredHostKeyVerifierTests : IDisposable
{
    private static readonly RemoteEndpoint Address = new("10.0.0.7", 2222);
    private static readonly RemoteEndpoint Alias = new("cluster", 22);
    private static readonly SshPrivateKey Authority = PeerKeys.EcdsaP256Host;

    private readonly KnownHostsFolder _folder = new();
    private readonly List<HostKeyPrompt> _prompts = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_key_that_is_listed_for_the_alias_is_accepted()
    {
        ConfiguredHostKeyVerifier verifier = Over($"cluster {Old}\n");

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(Address, Key(Old)), Token));
        Assert.Empty(_prompts);
    }

    // The address says nothing, or a host that takes the address of another one would be taken for it.
    [Fact]
    public async Task A_key_that_is_listed_for_the_address_is_not_known()
    {
        ConfiguredHostKeyVerifier verifier = Over($"[10.0.0.7]:2222,10.0.0.7 {Old}\n");

        SshHostKeyException refused = await RefusedAsync(verifier, Old);

        Assert.Equal(HostKeyStatus.Unknown, refused.Status);
        Assert.Equal(Alias, refused.Context.Endpoint);
        Assert.Contains("cluster", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("10.0.0.7", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_alias_is_what_a_person_is_asked_about_and_what_is_stored()
    {
        ConfiguredHostKeyVerifier verifier = Over($"cluster {Old}\n", HostKeyAnswer.AcceptAndRemember, asksAboutChanged: true);

        await verifier.VerifyAsync(new HostKeyContext(Address, Key(New)), Token);

        HostKeyPrompt prompt = Assert.Single(_prompts);
        Assert.Equal(HostKeyStatus.Changed, prompt.Status);
        Assert.Equal(new HostKeyContext(Alias, Key(New)), prompt.Context);
        Assert.Equal($"cluster {New}\n", _folder.Read());
    }

    // The refusal has the name that the two steps after a real change need.
    [Fact]
    public async Task After_a_real_change_both_steps_take_the_alias_of_the_refusal()
    {
        ConfiguredHostKeyVerifier verifier = Over($"cluster {Old}\ncluster {Rsa}\n");
        var file = new KnownHostsFile(_folder.FilePath);
        SshHostKeyException refused = await RefusedAsync(verifier, New);
        Assert.Equal([Key(Old), Key(Rsa)], refused.KnownKeys.ToArray());

        await file.RemoveAsync(refused.Context.Endpoint, Token);
        await file.AddAsync(refused.Context.Endpoint, refused.Context.Key, cancellationToken: Token);

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(Address, Key(New)), Token));
        foreach (string old in new[] { Old, Rsa })
        {
            Assert.Equal(HostKeyStatus.Changed, (await RefusedAsync(verifier, old)).Status);
        }

        Assert.Empty(_prompts);
    }

    // OpenSSH compares the principals of a certificate with the alias too.
    [Fact]
    public async Task A_certificate_counts_when_it_is_one_for_the_alias()
    {
        ConfiguredHostKeyVerifier verifier = Over($"@cert-authority cluster {Authority.PublicKey}\n");
        var shown = new HostKeyContext(Address, Key(New)) { Certificate = Certify(Alias.Host) };

        Assert.Equal(HostKeyDecision.AcceptCertificate, await verifier.VerifyAsync(shown, Token));
        Assert.Empty(_prompts);
        IReadOnlyList<string> types = await verifier.GetKnownKeyTypesAsync(Address, Token);
        Assert.Equal(SshCertificate.KeyTypes.ToArray(), types.ToArray());

        SshCertificate other = Certify(Address.Host);
        await Assert.ThrowsAsync<SshHostKeyException>(() =>
            verifier.VerifyAsync(shown with { Certificate = other }, Token).AsTask()
        );
        HostKeyPrompt prompt = Assert.Single(_prompts);
        Assert.Equal(HostCertificateProblem.WrongHost, prompt.CertificateProblem);
        Assert.Equal(Alias, prompt.Context.Endpoint);
        Assert.Same(other, prompt.Context.Certificate);
    }

    // The policy of the connection goes along with the context.
    [Fact]
    public async Task Where_the_connection_takes_only_certificates_nobody_is_asked_about_the_key()
    {
        ConfiguredHostKeyVerifier verifier = Over($"cluster {New}\n", HostKeyAnswer.AcceptOnce);
        var shown = new HostKeyContext(Address, Key(New)) { AllowsBareKey = false };

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            verifier.VerifyAsync(shown, Token).AsTask()
        );

        Assert.Null(refused.Status);
        Assert.Empty(_prompts);
    }

    [Fact]
    public async Task The_types_that_are_asked_for_first_are_those_of_the_alias()
    {
        ConfiguredHostKeyVerifier verifier = Over($"cluster {Rsa}\n[10.0.0.7]:2222 {Old}\n");

        Assert.Equal(["ssh-rsa"], (await verifier.GetKnownKeyTypesAsync(Address, Token)).ToArray());
    }

    [Fact]
    public async Task A_missing_context_is_refused()
    {
        ConfiguredHostKeyVerifier verifier = Over("");

        await Assert.ThrowsAsync<ArgumentNullException>(() => verifier.VerifyAsync(null!, Token).AsTask());
    }

    // A certificate of a host by this name over the key New.
    private static SshCertificate Certify(string host) =>
        new CertificateBuilder(Key(New), Authority) { Role = 2, Principals = [host] }.Certificate();

    private static Task<SshHostKeyException> RefusedAsync(ConfiguredHostKeyVerifier verifier, string key) =>
        Assert.ThrowsAsync<SshHostKeyException>(() =>
            verifier.VerifyAsync(new HostKeyContext(Address, Key(key)), Token).AsTask()
        );

    private ConfiguredHostKeyVerifier Over(
        string content,
        HostKeyAnswer answer = HostKeyAnswer.Reject,
        bool asksAboutChanged = false
    )
    {
        var files = new KnownHostsVerifier(
            _folder.Write(content),
            (prompt, _) =>
            {
                _prompts.Add(prompt);
                return ValueTask.FromResult(answer);
            }
        )
        {
            AsksAboutChangedKeys = asksAboutChanged,
            ReadOnlyFiles = [],
        };
        return new ConfiguredHostKeyVerifier(files, Alias);
    }
}
