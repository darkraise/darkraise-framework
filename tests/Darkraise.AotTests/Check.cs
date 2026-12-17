namespace Darkraise.AotTests;

internal sealed record Check(string Module, string Name, Action<CheckContext> Run);

internal sealed class CheckFailedException(string message) : Exception(message);

internal sealed class CheckContext : IDisposable
{
    private readonly List<string> _directories = [];
    private bool _disposed;

    public void Require(bool condition, string message)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!condition)
            throw new CheckFailedException(message);
    }

    public Random Random(int seed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new Random(seed);
    }

    public string CreateTempDirectory()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string path = Path.Combine(Path.GetTempPath(), "darkraise-aot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _directories.Add(path);
        return path;
    }

    public string WriteFile(string directory, string relativePath, ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_directories.Contains(directory))
            throw new ArgumentException("The directory was not created by this context.", nameof(directory));
        string path = Path.GetFullPath(Path.Combine(directory, relativePath));
        if (!path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("The path leaves the directory.", nameof(relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        foreach (string directory in _directories)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        _directories.Clear();
        _disposed = true;
    }
}
