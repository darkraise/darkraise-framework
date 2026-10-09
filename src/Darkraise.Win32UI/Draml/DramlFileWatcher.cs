namespace Darkraise.Win32UI.Draml;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Automation.FileSystem;
using Darkraise.Win32UI.Core;

/// <summary>
/// Live-reload support for <see cref="DramlView.WatchFile"/>: debounces file-change events
/// (editors fire several per save), re-parses, and delivers the rebuilt view on the UI thread
/// while the pump runs. The previous view is not disposed here — swapping the old
/// <c>Root</c> out of its container (which disposes it) is the consumer's move.
/// </summary>
internal sealed class DramlFileWatcher : IDisposable
{
    private readonly string _path;
    private readonly object? _dataContext;
    private readonly Action<DramlView> _onRebuilt;
    private readonly Action<DramlParseException>? _onError;
    private readonly FileWatcher _watcher;
    private readonly DebounceDispatcher _debounce = new(150);
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _disposed;

    [RequiresUnreferencedCode("Re-parsing resolves DataContext members via reflection.")]
    public DramlFileWatcher(string path, object? dataContext, Action<DramlView> onRebuilt, Action<DramlParseException>? onError)
    {
        _path = path;
        _dataContext = dataContext;
        _onRebuilt = onRebuilt;
        _onError = onError;
        _watcher = FileWatcher.Watch(
            Path.GetDirectoryName(path)!,
            Path.GetFileName(path),
            _ => _debounce.Debounce(Rebuild, _cts.Token)
        );
    }

    [RequiresUnreferencedCode("Re-parsing resolves DataContext members via reflection.")]
    private void Rebuild()
    {
        if (_disposed)
            return;

        string markup;
        try
        {
            markup = ReadWithRetry(_path);
        }
        catch (IOException)
        {
            return; // editor still mid-write; the next change event retries
        }

        try
        {
            var view = DramlView.Parse(markup, _dataContext);
            Deliver(() => _onRebuilt(view));
        }
        catch (DramlParseException ex)
        {
            if (_onError is not null)
                Deliver(() => _onError(ex));
            else if (MessageLoop.IsRunning)
                // No handler: surface through the UI dispatch-exception boundary.
                MessageLoop.BeginInvoke(() =>
                    throw new DramlParseException($"draml watch '{_path}': {ex.Message}", ex.Line, ex.Column)
                );
            else
                System.Diagnostics.Debug.WriteLine($"draml watch '{_path}': {ex.Message}");
        }
    }

    private void Deliver(Action action)
    {
        if (!MessageLoop.IsRunning || MessageLoop.CheckAccess())
        {
            if (!_disposed)
                action();
        }
        else
        {
            MessageLoop.BeginInvoke(() =>
            {
                if (!_disposed)
                    action();
            });
        }
    }

    private static string ReadWithRetry(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(50);
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        _watcher.Dispose();
    }
}
