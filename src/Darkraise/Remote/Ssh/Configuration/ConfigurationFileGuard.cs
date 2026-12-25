using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

// Opens the files of a configuration. Whoever can write to one decides where the user's connections go, so a file that others
// can write is refused. It is judged on the open handle, or another file could take its place after the look.
[Experimental("DRREMOTE001")]
internal static class ConfigurationFileGuard
{
    // Null when there is no file at the path. Every other failure is thrown: a file that went unread may hold what keeps a
    // connection safe.
    public static Stream? Open(string path, bool isGuarded)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                    Share = FileShare.ReadWrite | FileShare.Delete,
                    Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                    BufferSize = 0,
                }
            );
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException && !CanBeFile(path))
        {
            return null;
        }

        try
        {
            if (isGuarded && FindWriter(stream, path) is { } writer)
            {
                throw new SshConfigurationException($"{ConfigurationText.Show(path)}: {writer}", []);
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // Whether a file with these permissions, in such a folder, is refused. Debian and Ubuntu give every user a group of their
    // own and let it write, so that right counts only where the folder lets the group in.
    internal static bool IsWritable(UnixFileMode file, UnixFileMode folder) =>
        file.HasFlag(UnixFileMode.OtherWrite)
        || (file.HasFlag(UnixFileMode.GroupWrite) && folder.HasFlag(UnixFileMode.GroupExecute));

    // A pattern of an Include matches directories too, and names below a plain file. Neither is a file that could not be read.
    private static bool CanBeFile(string path)
    {
        if (Directory.Exists(path))
        {
            return false;
        }

        for (string? above = Path.GetDirectoryName(path); above is not null; above = Path.GetDirectoryName(above))
        {
            if (File.Exists(above))
            {
                return false;
            }
        }

        return true;
    }

    // Who else can write to the file, or null when nobody can.
    private static string? FindWriter(FileStream stream, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return ConfigurationAccountGuard.FindWriter(stream);
        }

        // The folder of the file itself, wherever a link to it stands.
        string file = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(file) ?? "/";
        folder = Directory.ResolveLinkTarget(folder, returnFinalTarget: true)?.FullName ?? folder;
        return IsWritable(File.GetUnixFileMode(stream.SafeFileHandle), File.GetUnixFileMode(folder))
            ? "other users can write to this file, so it is not read. chmod go-w takes that right from them."
            : null;
    }
}
