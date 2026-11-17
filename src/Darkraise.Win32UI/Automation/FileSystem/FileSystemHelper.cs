using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.FileSystem;

/// <summary>
/// File system operations with retry and convenience methods.
/// </summary>
public static partial class FileSystemHelper
{
    /// <summary>Copies a file with retry on IO errors.</summary>
    public static void CopyWithRetry(string source, string destination, bool overwrite = true, int retries = 3, int delayMs = 100)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                File.Copy(source, destination, overwrite);
                return;
            }
            catch (IOException) when (i < retries)
            {
                Thread.Sleep(delayMs * (i + 1));
            }
        }
    }

    /// <summary>Moves a file with retry on IO errors.</summary>
    public static void MoveWithRetry(string source, string destination, bool overwrite = true, int retries = 3, int delayMs = 100)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                File.Move(source, destination, overwrite);
                return;
            }
            catch (IOException) when (i < retries)
            {
                Thread.Sleep(delayMs * (i + 1));
            }
        }
    }

    /// <summary>Deletes a file with retry. No error if the file does not exist.</summary>
    public static void DeleteWithRetry(string path, int retries = 3, int delayMs = 100)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }
            catch (IOException) when (i < retries)
            {
                Thread.Sleep(delayMs * (i + 1));
            }
        }
    }

    /// <summary>Ensures a directory exists, creating it and any intermediate directories if necessary.</summary>
    /// <returns>The directory path that was passed in.</returns>
    public static string EnsureDirectory(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Returns a unique file path by appending (1), (2), etc. to the base name
    /// when the target path already exists on disk.
    /// </summary>
    public static string GetUniqueFileName(string path)
    {
        if (!File.Exists(path))
            return path;

        var directory = Path.GetDirectoryName(path) ?? "";
        var nameWithoutExt = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        int counter = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(directory, $"{nameWithoutExt} ({counter}){extension}");
            counter++;
        } while (File.Exists(candidate));

        return candidate;
    }

    /// <summary>
    /// Polls until the specified file exists or the timeout elapses.
    /// </summary>
    /// <param name="path">Full path to the file to wait for.</param>
    /// <param name="timeoutSeconds">Maximum time to wait in seconds.</param>
    /// <returns><see langword="true"/> if the file appeared within the timeout; otherwise <see langword="false"/>.</returns>
    public static bool WaitForFile(string path, double timeoutSeconds = 30)
    {
        var deadline = Environment.TickCount64 + (long)(timeoutSeconds * 1000);
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(path))
                return true;
            Thread.Sleep(100);
        }
        return File.Exists(path);
    }

    /// <summary>
    /// Polls until the specified file can be opened for exclusive read/write access (i.e., it is not locked by another process).
    /// </summary>
    /// <param name="path">Full path to the file.</param>
    /// <param name="timeoutSeconds">Maximum time to wait in seconds.</param>
    /// <returns><see langword="true"/> if the file became available within the timeout; otherwise <see langword="false"/>.</returns>
    public static bool WaitForFileUnlocked(string path, double timeoutSeconds = 10)
    {
        var deadline = Environment.TickCount64 + (long)(timeoutSeconds * 1000);
        while (Environment.TickCount64 < deadline)
        {
            if (IsFileUnlocked(path))
                return true;
            Thread.Sleep(100);
        }
        return IsFileUnlocked(path);
    }

    /// <summary>
    /// Returns all file paths under <paramref name="directory"/> that match <paramref name="searchPattern"/>.
    /// </summary>
    /// <param name="directory">Root directory to search.</param>
    /// <param name="searchPattern">File search pattern (e.g. "*.txt").</param>
    /// <param name="recursive">When <see langword="true"/>, searches all subdirectories.</param>
    public static string[] FindFiles(string directory, string searchPattern = "*", bool recursive = true)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.GetFiles(directory, searchPattern, option);
    }

    /// <summary>Formats a byte count as a human-readable size string (B, KB, MB, GB, TB).</summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0)
            return "0 B";

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0 ? $"{(long)value} {units[unitIndex]}" : $"{value:F2} {units[unitIndex]}";
    }

    /// <summary>Reads all text from a file.</summary>
    /// <param name="path">Full path to the file.</param>
    /// <param name="encoding">Text encoding. Defaults to UTF-8.</param>
    public static string LoadText(string path, System.Text.Encoding? encoding = null) =>
        encoding is null ? File.ReadAllText(path) : File.ReadAllText(path, encoding);

    /// <summary>Reads all bytes from a file.</summary>
    public static byte[] LoadBytes(string path) => File.ReadAllBytes(path);

    /// <summary>Writes text to a file, creating it if necessary.</summary>
    /// <param name="path">Full path to the file.</param>
    /// <param name="content">Text content to write.</param>
    /// <param name="encoding">Text encoding. Defaults to UTF-8.</param>
    public static void SaveText(string path, string content, System.Text.Encoding? encoding = null)
    {
        if (encoding is null)
            File.WriteAllText(path, content);
        else
            File.WriteAllText(path, content, encoding);
    }

    /// <summary>Writes bytes to a file, creating it if necessary.</summary>
    public static void SaveBytes(string path, byte[] data) => File.WriteAllBytes(path, data);

    /// <summary>Returns true if the path exists as either a file or a directory.</summary>
    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Gets the size of a file in bytes.</summary>
    public static long GetSize(string path) => new FileInfo(path).Length;

    /// <summary>Gets the file or directory attributes.</summary>
    public static FileAttributes GetAttributes(string path) => File.GetAttributes(path);

    /// <summary>Sets the file or directory attributes.</summary>
    public static void SetAttributes(string path, FileAttributes attributes) => File.SetAttributes(path, attributes);

    /// <summary>Gets the last write time of a file or directory.</summary>
    public static DateTime GetLastWriteTime(string path) => File.GetLastWriteTime(path);

    /// <summary>
    /// Returns all subdirectory paths under <paramref name="directory"/> matching <paramref name="searchPattern"/>.
    /// </summary>
    public static string[] GetDirectories(string directory, string searchPattern = "*", bool recursive = false)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.GetDirectories(directory, searchPattern, option);
    }

    /// <summary>
    /// Moves a file or directory to the Recycle Bin without showing progress. It asks only when the Recycle Bin cannot take
    /// the item (a network share, a disabled or full bin), which would otherwise delete it for good.
    /// </summary>
    /// <exception cref="FileNotFoundException">Nothing exists at <paramref name="path"/>.</exception>
    /// <exception cref="IOException">The shell could not move it, or the move was aborted.</exception>
    public static unsafe void MoveToRecycleBin(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Exists(full))
            throw new FileNotFoundException($"'{full}' does not exist.", full);
        // pFrom is a list of paths ended by an empty one, so it needs a second terminating null.
        var from = full + "\0\0";
        fixed (char* pFrom = from)
        {
            var op = new ShFileOpStruct
            {
                wFunc = FoDelete,
                pFrom = pFrom,
                fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofWantNukeWarning,
            };
            var result = SHFileOperationW(&op);
            if (result != 0)
                throw new IOException($"Could not move '{full}' to the Recycle Bin: {new Win32Exception(result).Message}");
            if (op.fAnyOperationsAborted != 0)
                throw new IOException($"Moving '{full}' to the Recycle Bin was aborted.");
        }
    }

    const uint FoDelete = 3;
    const ushort FofSilent = 0x4;
    const ushort FofNoConfirmation = 0x10;
    const ushort FofAllowUndo = 0x40;
    const ushort FofNoErrorUi = 0x400;
    const ushort FofWantNukeWarning = 0x4000;

    unsafe struct ShFileOpStruct
    {
        public nint hwnd;
        public uint wFunc;
        public char* pFrom;
        public char* pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public char* lpszProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial int SHFileOperationW(ShFileOpStruct* op);

    static bool IsFileUnlocked(string path)
    {
        if (!File.Exists(path))
            return false;

        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
