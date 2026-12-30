using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Web;

namespace Darkraise.Documents.Rendering;

/// <summary>Runs a page on the thread that asks for it: what the page puts off waits until <see cref="Run"/>.</summary>
internal sealed class BookHost : IWebHost
{
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly Queue<Action> _waiting = new();

    public TimeSpan Now => Stopwatch.GetElapsedTime(_start);

    public void Post(Action callback) => _waiting.Enqueue(callback);

    public void RunBackground(Action work) => Post(work);

    public bool SetClipboardText(string text) => false;

    public void ShowAlert(string message) { }

    internal void Run(CancellationToken cancellationToken)
    {
        while (_waiting.TryDequeue(out Action? next))
        {
            cancellationToken.ThrowIfCancellationRequested();
            next();
        }
    }
}

/// <summary>Gives a page the files of its book, which lie in a folder that is not on any disk.</summary>
internal sealed class BookFiles(IBook book) : IResourceLoader
{
    // Never a real folder's name, so that nothing outside of the book is meant by mistake.
    private const string FolderName = "darkraise-book";

    internal static string Root { get; } = Path.GetFullPath("/" + FolderName);

    public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
    {
        if (location.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return LocalResourceLoader.Instance.Load(location, maxBytes, cancellationToken);
        if (PathOf(location) is not { } path || Read(path) is not { } bytes)
            return ResourceLoadResult.Failed(ResourceFailure.NotFound, "The book has no such file.");
        return bytes.Length > maxBytes
            ? ResourceLoadResult.Failed(ResourceFailure.TooLarge, $"The file has more than {maxBytes} bytes.")
            : ResourceLoadResult.Loaded(bytes);
    }

    /// <summary>The folder a section's references are relative to.</summary>
    internal static string FolderOf(string path) => Path.GetDirectoryName(LocationOf(path)) ?? Root;

    internal static string LocationOf(string path) => Path.GetFullPath(Path.Combine(Root, path.TrimStart('/')));

    /// <summary>The book's own name of a location; null for one outside of it.</summary>
    internal static string? PathOf(string location) =>
        location.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? location[(Root.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/')
            : null;

    internal byte[]? Read(string path)
    {
        try
        {
            return book.ReadResource(path);
        }
        catch (Exception e) when (e is FileFormatException or IOException or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }
}
