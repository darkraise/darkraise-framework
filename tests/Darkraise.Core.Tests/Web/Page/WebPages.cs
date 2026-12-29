using System.Collections.Concurrent;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

internal static class WebPages
{
    internal static WebPageOptions Options(
        IResourceLoader? loader = null,
        ITextMeasurer? measurer = null,
        WebLimits? limits = null
    ) =>
        new()
        {
            TextMeasurer = measurer ?? WebUnitLayout.Measurer(),
            ResourceLoader = loader ?? LocalResourceLoader.Instance,
            Limits = limits ?? WebLimits.Default,
        };

    // Loads a file through a manual host and runs it until the load is done.
    internal static (WebPage Page, WebLoadResult Result) Load(ManualWebHost host, string path, IResourceLoader? loader = null)
    {
        WebPage page = WebPage.Create(Options(loader), host);
        Task<WebLoadResult> load = page.LoadAsync(path);
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        return (page, load.Result);
    }
}

internal sealed class TempFolder : IDisposable
{
    internal TempFolder() => Path = Directory.CreateTempSubdirectory("darkraise-web-").FullName;

    internal string Path { get; }

    internal string Write(string name, string text)
    {
        string file = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

// Records every location the page asks for and the thread asking, and reads through another loader.
internal sealed class SpyLoader(IResourceLoader inner) : IResourceLoader
{
    internal ConcurrentQueue<(string Location, int Thread)> Calls { get; } = new();

    public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
    {
        Calls.Enqueue((location, Environment.CurrentManagedThreadId));
        return inner.Load(location, maxBytes, cancellationToken);
    }
}

// A manual host that runs one queued item at a time, so a test can act between a load's steps.
internal sealed class SteppedHost : IWebHost
{
    private readonly Queue<Action> _queue = new();

    public TimeSpan Now { get; set; }

    // Added to the clock at every read, to make a layout pass look slow.
    public TimeSpan StepPerRead { get; set; }

    TimeSpan IWebHost.Now
    {
        get
        {
            Now += StepPerRead;
            return Now;
        }
    }

    internal int Pending => _queue.Count;

    public void Post(Action callback) => _queue.Enqueue(callback);

    public void RunBackground(Action work) => _queue.Enqueue(work);

    public bool SetClipboardText(string text) => false;

    public void ShowAlert(string message) { }

    internal bool RunOne()
    {
        if (!_queue.TryDequeue(out Action? next))
            return false;
        next();
        return true;
    }

    internal void RunUntilIdle()
    {
        while (RunOne()) { }
    }
}

// A host with its own owner thread, whose posts run there in order, and background work on the thread pool.
internal sealed class ThreadedWebHost : IWebHost, IDisposable
{
    private readonly BlockingCollection<Action> _posts = [];
    private readonly Thread _owner;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    internal ThreadedWebHost()
    {
        _owner = new Thread(() =>
        {
            foreach (Action post in _posts.GetConsumingEnumerable())
                post();
        })
        {
            IsBackground = true,
            Name = "web-owner",
        };
        _owner.Start();
    }

    internal int OwnerThreadId => _owner.ManagedThreadId;

    public TimeSpan Now => _clock.Elapsed;

    public void Post(Action callback) => _posts.Add(callback);

    public void RunBackground(Action work) => ThreadPool.QueueUserWorkItem(_ => work());

    public bool SetClipboardText(string text) => false;

    public void ShowAlert(string message) { }

    // Runs a function on the owner thread and waits for it.
    internal T Invoke<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posts.Add(() =>
        {
            try
            {
                done.SetResult(function());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        Assert.True(done.Task.Wait(TimeSpan.FromSeconds(30)), "the owner thread did not answer");
        return done.Task.Result;
    }

    public void Dispose()
    {
        _posts.CompleteAdding();
        _owner.Join(TimeSpan.FromSeconds(30));
        _posts.Dispose();
    }
}

// Records the threads text is measured on, and measures through another measurer.
internal sealed class ThreadRecordingMeasurer(ITextMeasurer inner) : ITextMeasurer
{
    internal ConcurrentBag<int> Threads { get; } = [];

    public FontHandle ResolveFont(FontQuery query)
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        return inner.ResolveFont(query);
    }

    public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(font);

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        inner.MeasureRun(font, text, caretOffsets, out metrics);
    }
}
