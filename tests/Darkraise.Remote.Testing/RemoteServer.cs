using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote;

namespace Darkraise.Remote.Testing;

/// <summary>One SSH server of a servers file that <c>tools/remote/servers.py up</c> writes.</summary>
/// <param name="Id">The compose service id, such as <c>openssh-10.6</c>.</param>
/// <param name="Software"><c>openssh</c> or <c>dropbear</c>.</param>
/// <param name="Version">The release the server was built from, such as <c>10.6p2</c>.</param>
/// <param name="Endpoint">Where the server listens.</param>
/// <param name="User">The account a test logs in as.</param>
/// <param name="Password">The account's throwaway password.</param>
/// <param name="KeyFile">The path of the client's Ed25519 private key, which the server accepts for the account.</param>
/// <param name="HostKeys">The server's host keys, each as <c>&lt;type&gt; &lt;base64&gt;</c>.</param>
[Experimental("DRREMOTE001")]
public sealed record RemoteServer(
    string Id,
    string Software,
    string Version,
    RemoteEndpoint Endpoint,
    string User,
    string Password,
    string KeyFile,
    IReadOnlyList<string> HostKeys
);
