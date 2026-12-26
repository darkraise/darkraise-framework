using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Tests.Remote.Sftp;

// A temporary folder of one test. Its trees lie in `tree` in it or go there, so what a transfer leaves outside its target shows
// in Paths. Disposing it deletes everything, whatever the test has made of it.
internal sealed partial class SftpTreeFolderForTests : IDisposable
{
    // .NET leaves out hidden and system files otherwise.
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("darkraise-sftp-");

    public string Root => _root.FullName;

    // Nothing is there until the test or the transfer makes it.
    public string Tree => PathOf("tree");

    // Every file, folder and link in it, relative and with slashes, in ordinal order. No link is gone through.
    public string[] Paths
    {
        get
        {
            var paths = new List<string>();
            Collect(_root, "", paths);
            paths.Sort(StringComparer.Ordinal);
            return [.. paths];
        }
    }

    // What an upload or a download leaves behind when it does not come to its end.
    public string[] Partials => [.. Paths.Where(static path => path.EndsWith(".part", StringComparison.Ordinal))];

    // `path` is relative and has slashes on every system, here and below.
    public string PathOf(string path) => Path.GetFullPath(path, Root);

    // The other way round.
    public string NameOf(string path) => Path.GetRelativePath(Root, path).Replace(Path.DirectorySeparatorChar, '/');

    // A file, and the folders that it lies in.
    public string Write(string path, ReadOnlySpan<byte> content)
    {
        string file = PathOf(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, content);
        return file;
    }

    public string Read(string path) => File.ReadAllText(PathOf(path));

    // What lies below a folder, as SftpTreeFace has it for a server.
    public string[] ContentsOf(string folder) =>
        [
            .. Paths
                .Where(path => path.StartsWith($"{folder}/", StringComparison.Ordinal))
                .Select(path => SftpTreeFace.Line(path[(folder.Length + 1)..], ReadFile(PathOf(path)))),
        ];

    // The permission bits, which Windows does not have.
    public UnixFileMode BitsOf(string path) => new FileInfo(PathOf(path)).UnixFileMode & SftpTreeFace.Mode("777");

    public void SetBits(string path, UnixFileMode bits)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(PathOf(path), bits);
        }
    }

    // Until the result is disposed the folder still takes files but does not let itself be listed, and on Windows nobody is told
    // that the file is there. Elsewhere there is no such right to a file: who may enter a folder can ask for any name in it.
    public IDisposable CloseToEyes(string folder, string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return new ClosedOnWindows(PathOf(folder), PathOf(file));
        }

        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Every folder is open to root.");
        return new ClosedOnUnix(PathOf(folder));
    }

    // A symbolic link, which Windows lets some users make and others not: there the test ends as skipped.
    public void AddLink(string path, string target, bool toFolder)
    {
        string link = PathOf(path);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        target = target.Replace('/', Path.DirectorySeparatorChar);
        try
        {
            if (toFolder)
            {
                Directory.CreateSymbolicLink(link, target);
            }
            else
            {
                File.CreateSymbolicLink(link, target);
            }
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("This user may not make symbolic links.");
        }
    }

    public void Dispose()
    {
        Unlock(_root);
        _root.Delete(recursive: true);
    }

    // Null for a folder.
    private static byte[]? ReadFile(string path) => Directory.Exists(path) ? null : File.ReadAllBytes(path);

    private static void Collect(DirectoryInfo folder, string prefix, List<string> into)
    {
        foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos("*", Everything))
        {
            into.Add(prefix + entry.Name);
            if (entry is DirectoryInfo inner && inner.LinkTarget is null)
            {
                Collect(inner, $"{prefix}{entry.Name}/", into);
            }
        }
    }

    // Unix deletes nothing from a folder that its owner may not write to, and Windows nothing that is read-only. What a link
    // leads to stays as it is.
    private static void Unlock(DirectoryInfo folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            folder.UnixFileMode |= SftpTreeFace.Mode("700");
        }

        foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos("*", Everything))
        {
            if (entry.LinkTarget is not null)
            {
                continue;
            }

            if (OperatingSystem.IsWindows())
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }

            if (entry is DirectoryInfo inner)
            {
                Unlock(inner);
            }
        }
    }

    [UnsupportedOSPlatform("windows")]
    private sealed class ClosedOnUnix : IDisposable
    {
        private readonly string _folder;
        private readonly UnixFileMode _bits;

        public ClosedOnUnix(string folder)
        {
            _folder = folder;
            _bits = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, SftpTreeFace.Mode("300"));
        }

        public void Dispose() => File.SetUnixFileMode(_folder, _bits);
    }

    [SupportedOSPlatform("windows")]
    private sealed class ClosedOnWindows : IDisposable
    {
        private readonly DirectoryInfo _folder;
        private readonly FileInfo _file;

        public ClosedOnWindows(string folder, string file)
        {
            _folder = new DirectoryInfo(folder);
            _file = new FileInfo(file);
            BackupPrivilege.GiveUp();
            FileSecurity rules = _file.GetAccessControl(AccessControlSections.Access);
            rules.AddAccessRule(Without(FileSystemRights.ReadAttributes));
            _file.SetAccessControl(rules);
            DirectorySecurity folderRules = _folder.GetAccessControl(AccessControlSections.Access);
            folderRules.AddAccessRule(Without(FileSystemRights.ListDirectory));
            _folder.SetAccessControl(folderRules);
            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => _folder.GetFileSystemInfos());
            }
            catch (Exception)
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            DirectorySecurity folderRules = _folder.GetAccessControl(AccessControlSections.Access);
            folderRules.RemoveAccessRule(Without(FileSystemRights.ListDirectory));
            _folder.SetAccessControl(folderRules);
            FileSecurity rules = _file.GetAccessControl(AccessControlSections.Access);
            rules.RemoveAccessRule(Without(FileSystemRights.ReadAttributes));
            _file.SetAccessControl(rules);
        }

        private static FileSystemAccessRule Without(FileSystemRights rights) =>
            new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), rights, AccessControlType.Deny);
    }

    // With it every folder can be listed, whatever its rules say. An administrator has it, but switched off, unless a shell has
    // switched it on for what it starts, as that of Git does. No test needs it, so it is not given back.
    [SupportedOSPlatform("windows")]
    private static class BackupPrivilege
    {
        private const uint AdjustPrivileges = 0x0020;

        public static void GiveUp()
        {
            using Process self = Process.GetCurrentProcess();
            Require(OpenProcessToken(self.SafeHandle, AdjustPrivileges, out SafeAccessTokenHandle token));
            using (token)
            {
                Require(LookupPrivilegeValue(null, "SeBackupPrivilege", out long id));
                // Attributes of 0 switch it off. A user who does not have it at all is no failure.
                var none = new Privileges { Count = 1, Id = id };
                Require(AdjustTokenPrivileges(token, false, in none, 0, 0, 0));
            }
        }

        private static void Require(bool succeeded)
        {
            if (!succeeded)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        // DllImport and not LibraryImport, whose generator CoreTestsPartsTests does not run when it compiles this part alone.
        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LookupPrivilegeValue(string? system, string name, out long id);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AdjustTokenPrivileges(
            SafeAccessTokenHandle token,
            [MarshalAs(UnmanagedType.Bool)] bool disableAll,
            in Privileges state,
            uint length,
            nint previous,
            nint returned
        );

        // TOKEN_PRIVILEGES with room for one; its LUID is aligned to 4 bytes.
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct Privileges
        {
            public uint Count;
            public long Id;
            public uint Attributes;
        }
    }
}

// Keeps what it is told. The transfer calls it once at a time, and a test looks when the transfer has ended.
internal sealed class SftpTreeProgress : IProgress<SftpProgress>
{
    public List<SftpProgress> Reports { get; } = [];

    public void Report(SftpProgress value) => Reports.Add(value);
}

// What the tests of trees share.
internal static class SftpTreeFace
{
    public static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    // The requests of these types, in their order.
    public static string[] AskedFor(this SftpPair pair, params string[] types) =>
        [.. pair.Asked.Where(request => types.Contains(request.Split(' ')[0], StringComparer.Ordinal))];

    public static string[] Warnings(this RecordingLogger logger) =>
        [.. logger.Lines.Where(static line => line.StartsWith("Warning: ", StringComparison.Ordinal))];

    // Files of one byte.
    public static void AddFiles(this SftpPeerFiles files, params string[] paths)
    {
        foreach (string path in paths)
        {
            files.AddFile(path, "1"u8);
        }
    }

    // One line for what was done and one for each problem, sorted because the files of a tree end in any order. The paths of an
    // upload are shown as `folder` has them.
    public static string[] Lines(this SftpTreeResult result, SftpTreeFolderForTests? folder = null)
    {
        string done = string.Create(
            CultureInfo.InvariantCulture,
            $"{result.FileCount} files, {result.UnchangedFileCount} unchanged, {result.DirectoryCount} directories, {result.BytesTransferred} bytes,"
                + $" {result.ProblemCount} problems"
        );
        return [done, .. result.Problems.Select(problem => Describe(problem, folder)).Order(StringComparer.Ordinal)];
    }

    // What lies below a directory of the server: a line for each file, with its length and its hash, and for each directory.
    public static string[] ContentsOf(this SftpPeerFiles files, string directory)
    {
        string start = $"{SftpPeerFiles.Home}/{directory}/";
        return
        [
            .. files
                .Paths.Where(path => path.StartsWith(start, StringComparison.Ordinal))
                .Select(path => Line(path[start.Length..], ReadFile(files, path))),
        ];
    }

    // `content` is null for a folder.
    public static string Line(string path, byte[]? content) =>
        content is null
            ? $"{path}/"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{path} {content.Length} {Convert.ToHexStringLower(SHA256.HashData(content))}"
            );

    private static byte[]? ReadFile(SftpPeerFiles files, string path) =>
        files.Find(path)?.Type == SftpFileType.Directory ? null : files.Read(path);

    private static string Describe(SftpTransferProblem problem, SftpTreeFolderForTests? folder)
    {
        string path = folder?.NameOf(problem.Path) ?? problem.Path;
        string why = problem.Failure switch
        {
            null => "",
            SftpException refusal => $" ({refusal.Reason})",
            { } failure => $" ({failure.GetType().Name})",
        };
        return $"{problem.Kind} {path}{why}";
    }
}
