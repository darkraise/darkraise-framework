namespace Darkraise.Web;

// How far a load is, told to the host at most once a frame, and the end of one that the user stops.
public sealed partial class WebPage
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(16);

    private WebLoadProgress _progress = WebLoadProgress.None;
    private WebLoadProgress _progressTold = WebLoadProgress.None;
    private TimeSpan? _progressToldAt;
    private bool _progressPosted;

    // When a change that came too soon after the last one told is due.
    private TimeSpan? _progressDue;

    /// <summary>
    /// Raised on the owner thread when <see cref="Progress"/> changed, in a post of its own or in <see cref="Update"/>, and at
    /// most once in 16 ms: of what changed meanwhile the last is told.
    /// </summary>
    public event EventHandler? ProgressChanged;

    /// <summary>Gets how far the load under way is; <see cref="WebLoadProgress.None"/> while nothing loads.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebLoadProgress Progress
    {
        get
        {
            CheckAccess();
            return _progress;
        }
    }

    /// <summary>
    /// Ends the loading, as a browser's Stop button does. Until the document has arrived the page shown stays, and the
    /// load's task is cancelled. After that the new page is shown with the files it has by then; what else it was reading
    /// fails. A refresh that waits is dropped. Without a load it ends what the scripts of the page shown have asked for.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public void StopLoading()
    {
        CheckAccess();
        if (_loading is { Document: null })
            CancelLoading();
        else
            (_loading ?? _current)?.Files.Stop();
        _refresh = null;
    }

    private void CancelLoading()
    {
        if (_loading is not { } load)
            return;
        _loading = null;
        load.Cancel();
        SetProgress(WebLoadProgress.None);
    }

    private void SetProgress(WebLoadProgress progress)
    {
        _progress = progress;
        if (ProgressChanged is null || _progressPosted || _progressDue is not null || progress == _progressTold)
            return;
        _progressPosted = true;
        _host.Post(() =>
        {
            _progressPosted = false;
            TellProgress();
        });
    }

    private void TellProgress()
    {
        if (_disposed || _progress == _progressTold)
        {
            _progressDue = null;
            return;
        }
        TimeSpan now = _host.Now;
        if (_progressToldAt + ProgressInterval is { } next && now < next)
        {
            _progressDue = next;
            return;
        }
        _progressDue = null;
        (_progressTold, _progressToldAt) = (_progress, now);
        ProgressChanged?.Invoke(this, EventArgs.Empty);
    }

    // The files a load asked for so far, and those of them that are read or failed.
    private void FilesCounted(Load load, int asked, int read)
    {
        if (ReferenceEquals(_loading, load) && load.Document is not null)
            SetProgress(
                new WebLoadProgress(
                    WebLoadStage.LoadingFiles,
                    _progress.Address,
                    _progress.BytesReceived,
                    _progress.BytesExpected,
                    read,
                    asked
                )
            );
    }

    // Tells of a document that arrives on whatever thread reads it: one post at a time takes the last count there is.
    private sealed class ArrivalCount(WebPage page, Load load)
    {
        private long _received;
        private int _isPosted;
        private volatile Answer? _answer;

        private sealed record Answer(string Address, long? Length);

        public void Answered(string address, long? length)
        {
            _answer = new Answer(address, length);
            Post();
        }

        public void Received(long bytes)
        {
            Interlocked.Exchange(ref _received, bytes);
            Post();
        }

        private void Post()
        {
            if (Interlocked.Exchange(ref _isPosted, 1) == 0)
                page._host.Post(Take);
        }

        private void Take()
        {
            Interlocked.Exchange(ref _isPosted, 0);
            if (_answer is { } answer && ReferenceEquals(page._loading, load) && load.Document is null)
                page.SetProgress(
                    new WebLoadProgress(
                        WebLoadStage.Receiving,
                        answer.Address,
                        Interlocked.Read(ref _received),
                        answer.Length,
                        0,
                        0
                    )
                );
        }
    }
}
