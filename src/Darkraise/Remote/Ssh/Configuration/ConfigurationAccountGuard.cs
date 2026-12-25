using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Darkraise.Remote.Ssh.Configuration;

// ConfigurationFileGuard's judgement on Windows, where every user can create the system's folder of ssh_config before OpenSSH is
// installed, and owns what is in it then.
[Experimental("DRREMOTE001")]
[SupportedOSPlatform("windows")]
internal static class ConfigurationAccountGuard
{
    // The service that installs the files of Windows and owns them.
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    // The last are GENERIC_WRITE and GENERIC_ALL, for an entry that nobody mapped to the rights of a file.
    private const FileSystemRights Writes =
        FileSystemRights.Write
        | FileSystemRights.Delete
        | FileSystemRights.ChangePermissions
        | FileSystemRights.TakeOwnership
        | (FileSystemRights)0x5000_0000;

    // Who else can write to the file, or null when nobody can. The owner of a file can always give himself the right.
    public static string? FindWriter(FileStream stream)
    {
        using var user = WindowsIdentity.GetCurrent();
        FileSecurity security = stream.GetAccessControl();
        if (!IsTrusted(security.GetOwner(typeof(SecurityIdentifier)), user))
        {
            return "another account owns this file, so it is not read.";
        }

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (
                rule.AccessControlType == AccessControlType.Allow
                && (rule.FileSystemRights & Writes) != 0
                && !IsTrusted(rule.IdentityReference, user)
            )
            {
                return $"the account {rule.IdentityReference.Value} can write to this file, so it is not read.";
            }
        }

        return null;
    }

    private static bool IsTrusted(IdentityReference? account, WindowsIdentity user) =>
        account is SecurityIdentifier id
        && (
            id == user.User
            || id.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
            || id.Value == TrustedInstaller
        );
}
