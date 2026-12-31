namespace Darkraise.Browser.Model;

/// <summary>The profile in a folder of the disk, which the first write creates.</summary>
public sealed class ProfileFolder : IProfileFolder
{
    private const int Tries = 5;

    // Far more than the stores write. A file that is larger is none of theirs.
    private const int MaxBytes = 256 * 1024 * 1024;

    /// <summary>Creates it for a folder, which need not be there.</summary>
    /// <param name="path">The folder's full path.</param>
    public ProfileFolder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
    }

    /// <summary>Gets the folder's path.</summary>
    public string Path { get; }

    /// <inheritdoc/>
    public byte[]? Read(string name) =>
        Try<byte[]?>(() =>
        {
            try
            {
                using var file = new FileStream(
                    PathOf(name),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete
                );
                if (file.Length > MaxBytes)
                    return [];
                byte[] content = new byte[file.Length];
                file.ReadExactly(content);
                return content;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        });

    /// <inheritdoc/>
    public void Write(string name, ReadOnlyMemory<byte> content)
    {
        Directory.CreateDirectory(Path);
        string temporary = PathOf(name + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(content.Span);
                file.Flush(flushToDisk: true);
            }
            Try(() =>
            {
                File.Move(temporary, PathOf(name), overwrite: true);
                return true;
            });
        }
        catch
        {
            Discard(temporary);
            throw;
        }
    }

    /// <inheritdoc/>
    public void SetAside(string name) =>
        Try(() =>
        {
            if (File.Exists(PathOf(name)))
                File.Move(PathOf(name), PathOf(name + ".bad"), overwrite: true);
            return true;
        });

    /// <inheritdoc/>
    public void Delete(string name) =>
        Try(() =>
        {
            if (Directory.Exists(Path))
                foreach (string file in (string[])[name, name + ".bad", name + ".tmp"])
                    File.Delete(PathOf(file));
            return true;
        });

    /// <inheritdoc/>
    public IReadOnlyList<ProfileEntry> List(string prefix) =>
        Try<IReadOnlyList<ProfileEntry>>(() =>
        {
            var folder = new DirectoryInfo(Path);
            return folder.Exists
                ?
                [
                    .. folder
                        .EnumerateFiles(prefix + "*")
                        .Select(file => new ProfileEntry(file.Name, file.Length, file.LastWriteTimeUtc)),
                ]
                : [];
        });

    /// <inheritdoc/>
    public IDisposable? TryLock(string name)
    {
        Directory.CreateDirectory(Path);
        string path = PathOf(name + ".lock");
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) when (File.Exists(path))
        {
            return null;
        }
    }

    // A virus scanner or a backup holds a file for a moment after it was written.
    private static T Try<T>(Func<T> act)
    {
        for (int tries = 1; ; tries++)
            try
            {
                return act();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < Tries)
            {
                Thread.Sleep(20 * tries);
            }
    }

    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string PathOf(string name) => System.IO.Path.Combine(Path, name);
}
