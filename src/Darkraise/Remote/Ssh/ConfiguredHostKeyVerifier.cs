using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Ssh;

// Judges the key of a host under another name, as HostKeyAlias has it: the alias stands for the host and the port in everything
// that is looked up, stored, asked and refused.
[Experimental("DRREMOTE001")]
internal sealed class ConfiguredHostKeyVerifier(KnownHostsVerifier files, RemoteEndpoint alias) : IHostKeyVerifier
{
    // Those that share the files share the questions too.
    internal KnownHostsVerifier Files => files;

    internal RemoteEndpoint Alias => alias;

    public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return files.VerifyAsync(context with { Endpoint = alias }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken) =>
        files.GetKnownKeyTypesAsync(alias, cancellationToken);
}
