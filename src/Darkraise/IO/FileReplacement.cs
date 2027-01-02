using System.Runtime.Versioning;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.IO;

/// <summary>Writes a file so that one of the same name stays as it was until the new one is whole.</summary>
/// <remarks>
/// The file is replaced by a new one, so its other names (hard links) keep the old content, and its folder must take new files.
/// A file that may not be written is refused, though its folder would let it be replaced. A device or a pipe cannot be replaced: it
/// is written to directly.
/// </remarks>
internal static class FileReplacement
{
    // A name may have 255 bytes on most systems, and a letter up to three. The end of a temporary name has 37.
    private const int MaxPrefix = 72;

    /// <summary>
    /// Writes a file, or replaces it. A link stays one, and leads to the new file. Who may use a file that is replaced stays:
    /// its access list on Windows, its mode elsewhere, where the group and any access list are those of a new file. Where the
    /// system refuses to set a mode, the new file is its owner's alone, or has the one mode that a mounted share gives to all.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="write">Writes what is in it. When it throws, a file has not changed.</param>
    internal static void Write(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        using (FileStream? direct = OpenDirectly(path))
        {
            if (direct is not null)
            {
                write(direct);
                return;
            }
        }

        string target = TargetOf(path);
        string? temporary = null;
        try
        {
            using (FileStream stream = CreateBeside(target, out temporary))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            Replace(temporary, target);
        }
        catch
        {
            if (temporary is not null)
                File.Delete(temporary);
            throw;
        }
    }

    /// <summary>
    /// Creates the file that is to take the place of another one, in the same folder. Its name begins as that one's, but is
    /// never too long, and who may use the other file may use it.
    /// </summary>
    /// <param name="target">The full path of the file to be replaced, which need not be there.</param>
    /// <param name="temporary">
    /// The full path of the new file. <see cref="FileStream.Name"/> does not have it on Windows for a file made with an access list.
    /// </param>
    /// <returns>The new file.</returns>
    internal static FileStream CreateBeside(string target, out string temporary)
    {
        string name = Path.GetFileName(target);
        string path = Path.Combine(
            Path.GetDirectoryName(target) ?? target,
            $"{(name.Length > MaxPrefix ? name[..MaxPrefix] : name)}.tmp-{Guid.NewGuid():N}"
        );
        FileStream file = Create(path, File.Exists(target) ? target : null);
        temporary = path;
        return file;
    }

    // Gives what cannot be replaced, and null for a file that can. Throws for a file that may not be written.
    private static FileStream? OpenDirectly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Such as NUL, whose full path has no folder. Replacing a file refuses one that is read-only by itself there.
            bool isDevice =
                Path.GetDirectoryName(path) is null || path.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase);
            return isDevice ? Open() : null;
        }

        if (!File.Exists(path))
            return null;
        FileStream stream;
        try
        {
            stream = Open();
        }
        catch (FileNotFoundException)
        {
            // A link that leads to no file yet.
            return null;
        }

        if (stream.SafeFileHandle.Type != FileHandleType.RegularFile)
            return stream;
        // What a process has open can be reached by a link of the system to a name that is no longer there.
        if (!File.Exists(TargetOf(path)))
        {
            stream.SetLength(0);
            return stream;
        }

        stream.Dispose();
        return null;

        FileStream Open() => new(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
    }

    private static string TargetOf(string path)
    {
        var file = new FileInfo(path);
        return file.LinkTarget is null ? path : file.ResolveLinkTarget(returnFinalTarget: true)!.FullName;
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
            CopyMode(File.GetUnixFileMode(replaced), stream.SafeFileHandle);
            return stream;
        }
        catch
        {
            stream.Dispose();
            File.Delete(temporary);
            throw;
        }
    }

    // Such as a mounted share, which gives every file one mode and refuses to change it. Where a file system has modes, a
    // refusal leaves the file to its owner alone.
    [UnsupportedOSPlatform("windows")]
    internal static void CopyMode(UnixFileMode mode, SafeFileHandle file)
    {
        if (File.GetUnixFileMode(file) == mode)
            return;
        try
        {
            File.SetUnixFileMode(file, mode);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException) { }
    }
}
