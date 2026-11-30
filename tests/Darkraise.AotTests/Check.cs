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
