using System.Security;

namespace Darkraise.Win32UI.Controls.Web;

// Writes a file whole or not at all: to a new file beside it, which then takes its name.
internal static class FileReplacement
{
    // Null, or why the file is as it was.
    internal static string? Write(string path, ReadOnlyMemory<byte> content)
    {
        string? written = null;
        try
        {
            path = Path.GetFullPath(path);
            string beside = Path.Combine(Path.GetDirectoryName(path) ?? path, $".{Path.GetRandomFileName()}.tmp");
            using (var stream = new FileStream(beside, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                written = beside;
                stream.Write(content.Span);
                stream.Flush(flushToDisk: true);
            }
            MarkFromWeb(beside);
            File.Move(beside, path, overwrite: true);
            return null;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
                        or SecurityException
            )
        {
            Discard(written);
            return e.Message;
        }
    }

    // Windows asks before it opens a file with this mark, which moves with the file. Not every file system keeps one.
    private static void MarkFromWeb(string path)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    private static void Discard(string? path)
    {
        if (path is null)
            return;
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
