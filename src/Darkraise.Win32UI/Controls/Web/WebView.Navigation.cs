using System.Runtime.InteropServices;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Web pages and the history: going to an address, back and forward, how far that is, and files that are given to save.
public sealed partial class WebView
{
    private IPageNetwork? _network;
    private IPageNetwork? _pageNetwork;
    private WebStorage? _storage;
    private WebStorage? _pageStorage;
    private string? _temporaryFolder;
    private string? _pageTemporaryFolder;

    // The page shown, or the load under way, came by Navigate or through the history and not by Source or LoadHtml.
    private bool _isNavigated;
    private bool _isNavigating;

    // A page leads where the view is going right now, and not its host.
    private bool _isLedByPage;

    // The load under way is that of a file to save, and what the page shown has read, should it stay.
    private bool _isDownloading;
    private RecordedFiles? _readBefore;

    /// <summary>
    /// Raised when <see cref="Navigate"/> led to a file and not to a page: the page shown stays. The listener takes over the
    /// open answer, saves its body where the user wants it, and disposes it. Without a listener it is closed unread. A page
    /// that leads to files by itself has one of them for each act of the user; the rest are in its <see cref="Report"/>.
    /// A file that the page made itself, a <c>data:</c> or object URL of a link with a <c>download</c> attribute, comes here too
    /// (<see cref="WebDownloadRequestedEventArgs.IsMadeByPage"/>); without a listener the view asks the user where to save it.
    /// </summary>
    public event EventHandler<WebDownloadRequestedEventArgs>? DownloadRequested;

    /// <summary>Raised when <see cref="Progress"/> changed, at most once in 16 ms.</summary>
    public event EventHandler? ProgressChanged;

    /// <summary>
    /// Raised when <see cref="History"/>, <see cref="CanGoBack"/> or <see cref="CanGoForward"/> changed, also by the page's
    /// script; <see cref="Address"/> then may have changed too.
    /// </summary>
    public event EventHandler? HistoryChanged;

    /// <summary>
    /// Gets or sets what the page reaches web servers through, used from the next load. Defaults to null: the view reads no
    /// network, and web addresses are reported and never asked for. Another network begins another <see cref="History"/>.
    /// </summary>
    public IPageNetwork? Network
    {
        get => _network;
        set => _network = value;
    }

    /// <summary>
    /// Gets or sets where web pages keep what their scripts give <c>localStorage</c>, used from the next load: one object for all
    /// views of a program, made and used on their thread. Defaults to null: it lasts as long as the view's page. Another storage
    /// begins another <see cref="History"/>.
    /// </summary>
    public WebStorage? Storage
    {
        get => _storage;
        set => _storage = value;
    }

    /// <summary>
    /// Gets or sets the full path of the folder for the large images and fonts of web pages while a page uses them, used from the
    /// next load (<see cref="WebPageOptions.TemporaryFolder"/>). Defaults to null: the system's temporary folder. Another folder begins
    /// another <see cref="History"/>.
    /// </summary>
    public string? TemporaryFolder
    {
        get => _temporaryFolder;
        set => _temporaryFolder = value;
    }

    /// <summary>
    /// Gets the address of the page shown, with its fragment: of the web, a <c>file:</c> address, or <c>about:blank</c> for
    /// markup; null while there is no page.
    /// </summary>
    public string? Address => _page?.Address;

    /// <summary>
    /// Gets how far the load under way is, or the page shown while its files still arrive;
    /// <see cref="WebLoadProgress.None"/> while nothing loads.
    /// </summary>
    public WebLoadProgress Progress => _page?.Progress ?? WebLoadProgress.None;

    /// <summary>
    /// Gets the pages gone through, oldest first and 50 at most, those that could not be loaded included. The list begins
    /// anew when a load finds that <see cref="Network"/> or another option that is used from the next load was changed.
    /// </summary>
    public IReadOnlyList<WebHistoryEntry> History => _page?.History ?? [];

    /// <summary>Gets the place in <see cref="History"/> of the page shown or, after a load that failed, of that; -1 for none.</summary>
    public int HistoryIndex => _page?.HistoryIndex ?? -1;

    /// <summary>Gets whether <see cref="GoBack"/> leads anywhere.</summary>
    public bool CanGoBack => _page?.CanGoBack ?? false;

    /// <summary>Gets whether <see cref="GoForward"/> leads anywhere.</summary>
    public bool CanGoForward => _page?.CanGoForward ?? false;

    /// <summary>
    /// Goes to an address: one the user typed, or the <see cref="WebNavigationEventArgs.Navigation"/> of a link, a form or a
    /// script. The page shown before stays until the new one is ready or could not be loaded, and when the address gives no
    /// page: then <see cref="DownloadRequested"/> is raised for a file, and nothing for an answer without content.
    /// <see cref="Source"/> becomes the path of a local file that is shown, and null for any other page.
    /// </summary>
    /// <param name="navigation">Where to go; web addresses need a <see cref="Network"/>.</param>
    /// <exception cref="ArgumentException">The address is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="navigation"/> is null.</exception>
    public void Navigate(WebNavigation navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentException.ThrowIfNullOrWhiteSpace(navigation.Address, nameof(navigation));
        EnsurePage();
        _isLedByPage = navigation.Initiator is not null;
        try
        {
            Start(navigation.Address, page => page.LoadAsync(navigation), navigation.DownloadName is not null);
        }
        finally
        {
            _isLedByPage = false;
        }
    }

    /// <summary>
    /// Gets whether a load is under way, until its page is shown (<see cref="IsComplete"/> tells of its files). After <see cref="Navigate"/> or <see cref="Go"/> it is false when the address was a place
    /// in the page shown; when it turns false without <see cref="Loaded"/>, <see cref="LoadFailed"/> or
    /// <see cref="DownloadRequested"/>, the page shown stays, as after an answer without content.
    /// </summary>
    public bool IsLoading => _loading is not null;

    /// <summary>Gets what <see cref="GoBack"/> gives <see cref="Go"/>; 0 when it leads nowhere.</summary>
    public int BackOffset => _page?.BackOffset ?? 0;

    /// <summary>Gets what <see cref="GoForward"/> gives <see cref="Go"/>; 0 when it leads nowhere.</summary>
    public int ForwardOffset => _page?.ForwardOffset ?? 0;

    /// <summary>
    /// Goes to the page before in the <see cref="History"/>, to where it was scrolled to. Places that a page left by itself
    /// before the user did anything on it are passed over; <see cref="Go"/> leads to them.
    /// </summary>
    /// <returns>Whether there is one.</returns>
    public bool GoBack() => BackOffset is < 0 and var by && Go(by);

    /// <summary>Goes to the page after in the <see cref="History"/>, as <see cref="GoBack"/> goes to the one before.</summary>
    /// <returns>Whether there is one.</returns>
    public bool GoForward() => ForwardOffset is > 0 and var by && Go(by);

    /// <summary>
    /// Goes some places back or, with a positive number, forward in the <see cref="History"/>. A page that a form was sent
    /// for is asked for again only when the user agrees. After a change of <see cref="Network"/> or of another option that is
    /// used from the next load, the page is shown with that, and <see cref="History"/> begins with it. A page that cannot be
    /// loaded again (<see cref="WebHistoryEntry.CanLoad"/>) leaves the one shown.
    /// </summary>
    /// <param name="by">How far; 0 loads the page again.</param>
    /// <returns>Whether there is such a place, and one that can be gone to.</returns>
    public bool Go(int by)
    {
        if (_page is not { } page || (long)page.HistoryIndex + by is var at && (at < 0 || at >= page.History.Count))
            return false;
        if (IsPageCurrent ? !page.CanGo(by) : !page.History[(int)at].CanLoad)
            return false;
        if (IsPageCurrent)
            Start(page.History[(int)at].Address, shown => shown.GoAsync(by), isDownload: false);
        else if (page.NavigationTo(by) is { } navigation)
            Navigate(navigation);
        return true;
    }

    /// <summary>
    /// Gets what shows the page of this view in another one too: with who led to it, its state, its fields and its scroll position,
    /// which its address alone would lose. Of a page that a form was sent for, the user is asked whether it may be sent again.
    /// </summary>
    /// <returns>What to give the other view's <see cref="Navigate"/>; null without a page, or when it cannot be loaded again.</returns>
    public WebNavigation? CopyNavigation() => _page is { HistoryIndex: >= 0 } page ? page.NavigationTo(0) : null;

    /// <summary>
    /// Ends the load under way, as a browser's Stop button does: the page shown before stays unless the new document has
    /// arrived, which is then shown with the files it has. A page that is shown keeps those it has. Escape does it too for a
    /// page whose files still arrive, when the page leaves that key.
    /// </summary>
    public void StopLoading()
    {
        if (_page is null)
            return;
        _page.StopLoading();
        Pump();
    }

    // The load gives null when it only moved within the page shown.
    private void Start(string address, Func<WebPage, Task<WebLoadResult>?> load, bool isDownload)
    {
        WebPage page = _page!;
        RecordedFiles before = BeginRecording();
        page.PrefersReducedMotion = !MotionSettings.AnimationsEnabled;
        if (load(page) is { } task)
        {
            _reload = null;
            _keepScroll = null;
            (_loading, _loadingPath) = (task, address);
            (_isNavigating, _isDownloading, _readBefore) = (true, isDownload, before);
        }
        else
            _recorder!.Restore(before);
        Pump();
    }

    // What the page shown has read, not what a load under way did, which another one replaces.
    private RecordedFiles BeginRecording()
    {
        RecordedFiles read = _recorder!.Reset();
        return _loading is not null && _readBefore is { } shown ? shown : read;
    }

    // The page shown stays after a load that gave none.
    private void KeepPage()
    {
        if (_readBefore is { } before)
            _recorder?.Restore(before);
        (_readBefore, _keepScroll) = (null, null);
    }

    // What Source says of a page that Navigate or the history brought.
    private void ShowNavigated(WebPage page)
    {
        _isNavigated = true;
        _html = null;
        _source =
            page.Address is { } address
            && address.StartsWith("file:", StringComparison.Ordinal)
            && Uri.TryCreate(address, UriKind.Absolute, out Uri? file)
                ? file.LocalPath
                : null;
        // No file of this page is watched: those of the page before are not its.
        if (_recorder!.Files().Count == 0)
            StopWatching();
    }

    private void Fail(WebLoadResult result)
    {
        LoadFailed?.Invoke(
            this,
            new WebLoadFailedEventArgs(_loadingPath, result.Reason ?? "The file could not be read.")
            {
                NetworkFailure = result.NetworkFailure,
                Status = result.Status,
                Address = result.Address,
                KeepsPage = _isDownloading,
            }
        );
    }

    internal bool IsLedByPage => _isLedByPage;

    // Whether the user is there for what the page asks.
    internal bool IsSeen => MessageCaption is { } caption ? caption() is not null : IsVisibleInTree;

    // Whether a listener took a file that the page made.
    internal bool Offer(WebFileDownload file)
    {
        if (DownloadRequested is not { } asked)
            return false;
        Stream content = MemoryMarshal.TryGetArray(file.Content, out ArraySegment<byte> bytes)
            ? new MemoryStream(bytes.Array!, bytes.Offset, bytes.Count, writable: false)
            : new MemoryStream(file.Content.ToArray(), writable: false);
        var answer = new NetworkResponse(Address ?? "about:blank", 200, content)
        {
            MediaType = file.MediaType,
            Length = file.Content.Length,
        };
        asked(this, new WebDownloadRequestedEventArgs(answer, file.SuggestedName, file.IsOfUser) { IsMadeByPage = true });
        return true;
    }

    private void Offer(WebLoadResult result, NetworkResponse answer)
    {
        if (DownloadRequested is null)
            answer.Dispose();
        else
            DownloadRequested(
                this,
                new WebDownloadRequestedEventArgs(answer, result.DownloadName ?? "download", result.IsDownloadOfUser)
            );
    }
}

// What the page asks of the user goes to them only while they see it, and a file that it made to who saves the others.
internal sealed class ShownPageHost(WebView view, IWebHost host) : IWebHost
{
    public TimeSpan Now => host.Now;

    public void Post(Action callback) => host.Post(callback);

    public void RunBackground(Action work) => host.RunBackground(work);

    public bool SetClipboardText(string text) => host.SetClipboardText(text);

    public void FillRandom(Span<byte> bytes) => host.FillRandom(bytes);

    public void ShowAlert(string message)
    {
        if (view.IsSeen)
            host.ShowAlert(message);
    }

    public bool ShowConfirm(string message) => view.IsSeen && host.ShowConfirm(message);

    public string? ShowPrompt(string message, string defaultText) => view.IsSeen ? host.ShowPrompt(message, defaultText) : null;

    public bool ConfirmResend(string address) => (view.IsSeen || !view.IsLedByPage) && host.ConfirmResend(address);

    public bool ConfirmLeave(string address) => !view.IsSeen || host.ConfirmLeave(address);

    public bool SaveFile(WebFileDownload file) => view.Offer(file) || !view.IsSeen || host.SaveFile(file);
}

/// <summary>A file that a <see cref="WebView"/> was led to, with the server's open answer.</summary>
public sealed class WebDownloadRequestedEventArgs : EventArgs
{
    internal WebDownloadRequestedEventArgs(NetworkResponse answer, string suggestedName, bool isOfUser)
    {
        IsOfUser = isOfUser;
        Answer = answer;
        SuggestedName = suggestedName;
    }

    /// <summary>
    /// Gets the answer, whose body has not been read: the listener reads it, off the UI thread, and disposes it. Its bytes
    /// are the server's: write them only where the user agreed to, and open nothing that was written.
    /// </summary>
    public NetworkResponse Answer { get; }

    /// <summary>
    /// Gets the name to put into the save dialog, from the server, the link or the address, made safe to be a file's name in
    /// any folder.
    /// </summary>
    public string SuggestedName { get; }

    /// <summary>
    /// Gets whether the user led there, by a click, a key press or an address. A page may have one file saved without that,
    /// which a listener asks about, and one more after each act of the user.
    /// </summary>
    public bool IsOfUser { get; }

    /// <summary>
    /// Gets whether the page made the file, so that no load led to it: <see cref="Answer"/> then has the page's own address and
    /// the bytes at hand, and a load under way goes on.
    /// </summary>
    public bool IsMadeByPage { get; init; }
}
