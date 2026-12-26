using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote;

namespace Darkraise.Win32UI.Remote;

// The calls WindowsSecretStore makes to the Credential Manager. Each blocks until Windows has answered, and returns the
// Windows error, 0 when it worked. A target is the whole name of an entry. It is compared without regard to case.
[Experimental("DRREMOTE001")]
internal interface ICredentialVault
{
    // The secret is null when the call failed, else the caller's to dispose.
    int Read(string target, out RemoteSecret? secret);

    // Replaces what is there. The caller clears the span afterwards.
    int Write(string target, ReadOnlySpan<byte> secret);

    int Delete(string target);

    // A filter is the beginning of a target and an asterisk. The targets are empty when the call failed.
    int List(string filter, out IReadOnlyList<string> targets);
}
