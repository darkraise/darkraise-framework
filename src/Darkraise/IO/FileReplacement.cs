using System.Security.AccessControl;

namespace Darkraise.IO;

/// <summary>Writes a file so that one of the same name stays as it was until the new one is whole.</summary>
internal static class FileReplacement
{
    /// <summary>
    /// Writes a file, or replaces it. A link stays one, and leads to the new file. Who may use a file that is replaced stays:
    /// its access list on Windows, its mode elsewhere, where the group and any access list are those of a new file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="write">Writes what is in it. When it throws, nothing has changed.</param>
    internal static void Write(string path, Action<Stream> write)
    {
        var file = new FileInfo(path);
        string target = file.LinkTarget is null ? file.FullName : file.ResolveLinkTarget(returnFinalTarget: true)!.FullName;
        string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        bool isNew = !File.Exists(target);
        try
        {
            using (FileStream stream = Create(temporary, isNew ? null : target))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            Replace(temporary, target);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void Replace(string temporary, string target)
    {
        // A plain move writes over no file that is open on Windows, and gives the new one the access list of the folder.
        if (OperatingSystem.IsWindows() && File.Exists(target))
            File.Replace(temporary, target, destinationBackupFileName: null);
        else
            File.Move(temporary, target, overwrite: true);
    }

    // What is in the file may be for a few only, so the new one is closed to others before its first byte.
    private static FileStream Create(string temporary, string? replaced)
    {
        if (replaced is null)
            return new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite);
        if (OperatingSystem.IsWindows())
        {
            var access = new FileSecurity(replaced, AccessControlSections.Access);
            var security = new FileSecurity();
            security.SetSecurityDescriptorBinaryForm(access.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            return new FileInfo(temporary).Create(
                FileMode.CreateNew,
                FileSystemRights.Read | FileSystemRights.Write,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.None,
                security
            );
        }

        var stream = new FileStream(
            temporary,
            new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            }
        );
        try
        {
            File.SetUnixFileMode(stream.SafeFileHandle, File.GetUnixFileMode(replaced));
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
