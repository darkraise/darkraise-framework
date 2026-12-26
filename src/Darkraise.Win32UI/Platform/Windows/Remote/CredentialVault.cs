using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Remote;

// The generic credentials of the user the calling thread runs as. An entry has neither a user name nor a comment: whatever
// the Control Panel shows stands in its target.
[Experimental("DRREMOTE001")]
internal sealed class CredentialVault : ICredentialVault
{
    private CredentialVault(uint persistence) => Persistence = persistence;

    // What it writes stays until it is deleted, on this computer alone.
    public static CredentialVault Computer { get; } = new(NativeMethods.CRED_PERSIST_LOCAL_MACHINE);

    // What it writes goes with the logon session, so a test that is killed leaves nothing for long.
    public static CredentialVault Session { get; } = new(NativeMethods.CRED_PERSIST_SESSION);

    internal uint Persistence { get; }

    public int Read(string target, out RemoteSecret? secret)
    {
        secret = null;
        if (!NativeMethods.CredReadW(target, NativeMethods.CRED_TYPE_GENERIC, 0, out nint credential))
        {
            return Marshal.GetLastPInvokeError();
        }

        try
        {
            secret = TakeSecret(credential);
        }
        finally
        {
            NativeMethods.CredFree(credential);
        }

        return 0;
    }

    public unsafe int Write(string target, ReadOnlySpan<byte> secret)
    {
        fixed (char* name = target)
        fixed (byte* blob = secret)
        {
            var credential = new NativeMethods.CREDENTIALW
            {
                Type = NativeMethods.CRED_TYPE_GENERIC,
                TargetName = (nint)name,
                CredentialBlobSize = (uint)secret.Length,
                CredentialBlob = (nint)blob,
                Persist = Persistence,
            };
            return NativeMethods.CredWriteW(in credential, 0) ? 0 : Marshal.GetLastPInvokeError();
        }
    }

    public int Delete(string target) =>
        NativeMethods.CredDeleteW(target, NativeMethods.CRED_TYPE_GENERIC, 0) ? 0 : Marshal.GetLastPInvokeError();

    public int List(string filter, out IReadOnlyList<string> targets)
    {
        targets = [];
        if (!NativeMethods.CredEnumerateW(filter, 0, out uint count, out nint credentials))
        {
            return Marshal.GetLastPInvokeError();
        }

        try
        {
            targets = TakeTargets(credentials, count);
        }
        finally
        {
            NativeMethods.CredFree(credentials);
        }

        return 0;
    }

    // The secret in the credential that CredReadW returned. CredFree gives memory back as it is, so the bytes there are
    // cleared here.
    internal static RemoteSecret TakeSecret(nint credential) => TakeSecret(credential, static bytes => new RemoteSecret(bytes));

    // With another way to make the secret, for the test of one that throws.
    internal static unsafe RemoteSecret TakeSecret(nint credential, Func<ReadOnlySpan<byte>, RemoteSecret> make)
    {
        Span<byte> blob = BlobOf((NativeMethods.CREDENTIALW*)credential);
        try
        {
            return make(blob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    // The targets of the generic ones among the credentials whose addresses CredEnumerateW returned. Windows gives every
    // secret with them, also of the kinds that are left out: all are cleared here.
    internal static unsafe List<string> TakeTargets(nint credentials, uint count)
    {
        NativeMethods.CREDENTIALW** entries = (NativeMethods.CREDENTIALW**)credentials;
        try
        {
            var targets = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                if (
                    entries[i]->Type == NativeMethods.CRED_TYPE_GENERIC
                    && Marshal.PtrToStringUni(entries[i]->TargetName) is { } target
                )
                {
                    targets.Add(target);
                }
            }

            return targets;
        }
        finally
        {
            for (uint i = 0; i < count; i++)
            {
                CryptographicOperations.ZeroMemory(BlobOf(entries[i]));
            }
        }
    }

    private static unsafe Span<byte> BlobOf(NativeMethods.CREDENTIALW* entry) =>
        new((void*)entry->CredentialBlob, (int)entry->CredentialBlobSize);
}
