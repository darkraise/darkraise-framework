using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// A directory of one test's own, in which a configuration is read as it would be in a home directory: nobody else can write to
// it, whatever the temporary directory of the machine allows.
internal sealed class ConfigurationFolder : IDisposable
{
    public ConfigurationFolder()
    {
        FullPath = Path.GetFullPath(Directory.CreateTempSubdirectory("darkraise-ssh-config-").FullName);
        if (OperatingSystem.IsWindows())
        {
            KeepToUser(FullPath);
        }
    }

    public string FullPath { get; }

    // This machine, with the home directory and the directory of the system in this one.
    public ConfigurationMachine Machine => ConfigurationMachine.Current with { Home = FullPath, SystemDirectory = PathOf("etc") };

    public string PathOf(params string[] names) => Path.Combine([FullPath, .. names]);

    // Writes a file, whose folder is made when there is none, and returns its path. Only the user can write to either.
    public string Write(string content, params string[] names)
    {
        string path = PathOf(names);
        string folder = Path.GetDirectoryName(path)!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, content);
            GiveToUser(path);
        }
        else
        {
            const UnixFileMode user = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Directory.CreateDirectory(folder, user | UnixFileMode.UserExecute);
            File.WriteAllText(path, content);
            File.SetUnixFileMode(path, user);
        }

        return path;
    }

    // Gives every account of a Windows machine a right to a file.
    [SupportedOSPlatform("windows")]
    public static void Allow(string path, FileSystemRights rights)
    {
        var file = new FileInfo(path);
        FileSecurity security = file.GetAccessControl();
        security.AddAccessRule(
            new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), rights, AccessControlType.Allow)
        );
        file.SetAccessControl(security);
    }

    public void Dispose() => Directory.Delete(FullPath, recursive: true);

    // What an administrator creates belongs to all of them, and Git's OpenSSH wants to see the user himself.
    [SupportedOSPlatform("windows")]
    private static void GiveToUser(string path)
    {
        using var user = WindowsIdentity.GetCurrent();
        var security = new FileSecurity();
        security.SetOwner(user.User!);
        new FileInfo(path).SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void KeepToUser(string path)
    {
        using var user = WindowsIdentity.GetCurrent();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(
                user.User!,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        new DirectoryInfo(path).SetAccessControl(security);
    }
}
