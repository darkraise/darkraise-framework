using Darkraise.Web;

namespace Darkraise.Browser.Model;

/// <summary>What "Clear browsing data" clears. The window sees to what the profile does not have: the cache and the closed tabs.</summary>
[Flags]
public enum BrowsingData
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Where the user has been: visits, files opened last, tabs of the last time and the zoom of sites.</summary>
    History = 1,

    /// <summary>
    /// The saved cookies, what sites keep with scripts and which sites want https alone. What the network has of them is to be
    /// cleared before.
    /// </summary>
    Cookies = 2,

    /// <summary>The list of the downloads that have ended; their files stay.</summary>
    Downloads = 4,

    /// <summary>All of it.</summary>
    All = History | Cookies | Downloads,
}

/// <summary>All that the browser keeps for its user, read when it starts. It belongs to the window's thread.</summary>
public sealed class BrowserProfile
{
    // How long the end waits for downloads that do not stop.
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(5);

    private readonly IDisposable? _hold;
    private readonly StorageFiles _storage;

    /// <summary>Reads the profile.</summary>
    /// <param name="folder">Where it is.</param>
    /// <param name="box">What encrypts the cookies, the sites that want https alone and the storage of sites.</param>
    /// <param name="mark">What marks downloaded files.</param>
    /// <param name="post">Runs something on the window's thread later.</param>
    /// <param name="clock">The time.</param>
    public BrowserProfile(IProfileFolder folder, ISecretBox box, IWebMark mark, Action<Action> post, TimeProvider clock)
    {
        Writer = new ProfileWriter(folder, clock);
        Settings = new BrowserSettings(folder, Writer, clock);
        Bookmarks = new Bookmarks(folder, Writer, clock);
        History = new VisitHistory(folder, Writer, clock);
        Recent = new RecentFiles(folder, Writer, clock);
        Downloads = new Downloads(folder, Writer, clock, mark, post);
        Cookies = new CookieFile(folder, Writer, box, clock);
        StrictHosts = new StrictHostFile(folder, Writer, box, clock);
        _storage = new StorageFiles(folder, Writer, box, clock);
        Storage = new WebStorage(_storage);
        Session = new LastSession(folder, Writer, clock);
        try
        {
            _hold = folder.TryLock("browser");
            IsShared = Session.IsOfOther = _hold is null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // The browser broke off before it could do so.
        if (Settings.Values.ClearsOnExit && !IsShared)
            _ = ClearAsync(BrowsingData.All);
    }

    /// <summary>
    /// Gets whether another browser that runs used the profile already when this one started. The tabs of <see cref="Session"/> are
    /// that one's then: <see cref="BrowserWindowModel.Restore"/> does not open them, but may keep them for "Reopen closed tab".
    /// </summary>
    public bool IsShared { get; }

    /// <summary>Gets the tabs of the last time.</summary>
    public LastSession Session { get; }

    /// <summary>Gets what writes the files.</summary>
    public ProfileWriter Writer { get; }

    /// <summary>Gets the settings.</summary>
    public BrowserSettings Settings { get; }

    /// <summary>Gets the bookmarks.</summary>
    public Bookmarks Bookmarks { get; }

    /// <summary>Gets the pages visited.</summary>
    public VisitHistory History { get; }

    /// <summary>Gets the files opened last.</summary>
    public RecentFiles Recent { get; }

    /// <summary>Gets the downloads.</summary>
    public Downloads Downloads { get; }

    /// <summary>Gets the saved cookies.</summary>
    public CookieFile Cookies { get; }

    /// <summary>Gets the saved sites that want https alone.</summary>
    public StrictHostFile StrictHosts { get; }

    /// <summary>Gets what sites keep with <c>localStorage</c>, for the pages of all tabs.</summary>
    public WebStorage Storage { get; }

    /// <summary>Clears what the user chose, from the memory now and from the disk at once.</summary>
    /// <param name="data">What to clear.</param>
    /// <returns>
    /// Whether it is gone from the disk, once that has been tried; if not, <see cref="ProfileWriter.Failed"/> was told, and it is tried
    /// again with the next change.
    /// </returns>
    public Task<bool> ClearAsync(BrowsingData data) => ClearAsync(data, isLast: false);

    private async Task<bool> ClearAsync(BrowsingData data, bool isLast)
    {
        var tasks = new List<Task>();
        var files = new List<string>();
        if (data.HasFlag(BrowsingData.History))
        {
            Settings.ClearZooms();
            tasks.AddRange([History.ClearAsync(), Recent.ClearAsync(), Session.ClearAsync()]);
            files.AddRange([Settings.FileName, History.FileName, Recent.FileName, Session.FileName]);
        }
        if (data.HasFlag(BrowsingData.Cookies))
        {
            Storage.Clear();
            tasks.AddRange([Cookies.ClearAsync(), StrictHosts.ClearAsync(), _storage.ClearAsync(isLast)]);
            files.AddRange([CookieFile.FileName, StrictHostFile.FileName, StorageFiles.AllName]);
        }
        if (data.HasFlag(BrowsingData.Downloads))
        {
            Downloads.RemoveEnded();
            files.Add(Downloads.FileName);
        }
        await Task.WhenAll(tasks).ConfigureAwait(true);
        // One that could not be deleted is emptied with this.
        await Writer.FlushAsync().ConfigureAwait(true);
        // What was emptied and not deleted may have a copy beside it that tells the same.
        foreach (string copy in (string[])[.. files.SelectMany(name => (string[])[name + ".bad", name + ".tmp"])])
        {
            await Writer.DeleteAsync(copy).ConfigureAwait(true);
            files.Add(copy);
        }
        return !files.Exists(Writer.HasFailed);
    }

    /// <summary>
    /// Ends the browser's work on files: stops the downloads, clears the browsing data when the user wants that, and writes what is
    /// not written yet. The window saves the cookies, the sites that want https alone and the tabs before.
    /// </summary>
    /// <returns>A task that ends when the program may end.</returns>
    public async Task CloseAsync()
    {
        await Downloads.StopAsync(StopTime).ConfigureAwait(true);
        if (Settings.Values.ClearsOnExit)
            await ClearAsync(BrowsingData.All, isLast: true).ConfigureAwait(true);
        else
            Session.End();
        await Writer.FlushAsync().ConfigureAwait(false);
        _hold?.Dispose();
    }

    /// <summary>
    /// Writes what is not written yet, and waits for it: Windows is shutting down and ends the program soon, perhaps in the middle of
    /// <see cref="CloseAsync"/>. The window saves the cookies, the sites that want https alone and the tabs before.
    /// </summary>
    /// <param name="limit">The longest to wait.</param>
    /// <returns>Whether all was tried in time.</returns>
    public bool WriteLast(TimeSpan limit)
    {
        Session.End();
        return Task.Run(Writer.FlushAsync).Wait(limit);
    }
}
