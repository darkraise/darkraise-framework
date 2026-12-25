using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Tests.Remote.Ssh.KnownHosts;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh;

// HostKeyAlias: the keys of a host are those of another name, in the files as well as in what a person is told.
public sealed class ConfiguredHostKeyVerifierTests : IDisposable
{
    private static readonly RemoteEndpoint Address = new("10.0.0.7", 2222);
    private static readonly RemoteEndpoint Alias = new("cluster", 22);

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
        ConfiguredHostKeyVerifier verifier = Over($"cluster {Old}\n", HostKeyAnswer.AcceptAndRemember);

        await verifier.VerifyAsync(new HostKeyContext(Address, Key(New)), Token);

        HostKeyPrompt prompt = Assert.Single(_prompts);
        Assert.Equal(HostKeyStatus.Changed, prompt.Status);
        Assert.Equal(new HostKeyContext(Alias, Key(New)), prompt.Context);
        Assert.Equal($"cluster {New}\n", _folder.Read());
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

    private static Task<SshHostKeyException> RefusedAsync(ConfiguredHostKeyVerifier verifier, string key) =>
        Assert.ThrowsAsync<SshHostKeyException>(() =>
            verifier.VerifyAsync(new HostKeyContext(Address, Key(key)), Token).AsTask()
        );

    private ConfiguredHostKeyVerifier Over(string content, HostKeyAnswer answer = HostKeyAnswer.Reject)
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
            ReadOnlyFiles = [],
        };
        return new ConfiguredHostKeyVerifier(files, Alias);
    }
}
