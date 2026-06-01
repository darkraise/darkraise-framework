namespace Darkraise.Telegram.Models;

public sealed class InputFile : IDisposable
{
    private bool _disposed;

    public string? FileId { get; private set; }
    public string? Url { get; private set; }
    public Stream? Content { get; private set; }
    public string? FileName { get; private set; }

    public bool IsFileId => FileId is not null;
    public bool IsUrl => Url is not null;
    public bool IsStream => Content is not null;

    private InputFile() { }

    public static InputFile FromFileId(string fileId) => new() { FileId = fileId };

    public static InputFile FromUrl(string url) => new() { Url = url };

    public static InputFile FromStream(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fileName);
        return new() { Content = stream, FileName = fileName };
    }

    /// <summary>
    /// Creates an <see cref="InputFile"/> by opening the file at <paramref name="filePath"/> for reading.
    /// The returned instance owns the underlying <see cref="FileStream"/> and must be disposed after use.
    /// </summary>
    public static InputFile FromFile(string filePath)
    {
        var stream = System.IO.File.OpenRead(filePath);
        return new InputFile { Content = stream, FileName = Path.GetFileName(filePath) };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Content?.Dispose();
    }
}
