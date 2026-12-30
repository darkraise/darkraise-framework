using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>Tells the system that a file came from the web, so that it warns before it runs it. Called on a thread of the pool.</summary>
public interface IWebMark
{
    /// <summary>Marks a file, before it gets its name. A disk that keeps no marks is no failure.</summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="address">The address it came from, without a user name, a password, a query and a fragment.</param>
    void Put(string path, string address);
}

/// <summary>
/// The downloads, the newest first, in <c>downloads.json</c>; at most <see cref="MaxItems"/> that have ended. A file is written on
/// threads of the pool to <c>name.part</c> beside its place, which this browser made and no other file had, gets the mark of the web and
/// then its name, and never replaces a file: one that has the name leads to <c>name (1)</c>. What the list shows changes on the
/// window's thread, through the function given for that. Nothing is ever opened here.
/// </summary>
public sealed class Downloads : ProfileStore
{
    /// <summary>The most ended downloads that are kept in the list.</summary>
    public const int MaxItems = 200;

    private readonly IWebMark _mark;
    private readonly Action<Action> _post;

    /// <summary>Reads the list. One that ran when the browser ended has failed, and its <c>.part</c> file is deleted.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes the list.</param>
    /// <param name="clock">The time.</param>
    /// <param name="mark">What marks the files.</param>
    /// <param name="post">Runs something on the window's thread later.</param>
    public Downloads(IProfileFolder folder, ProfileWriter writer, TimeProvider clock, IWebMark mark, Action<Action> post)
        : base("downloads.json", folder, writer, clock)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(post);
        (_mark, _post) = (mark, post);
    }

    /// <summary>
    /// Raised when a download went on or ended, at most ten times a second for one. <see cref="ProfileStore.Changed"/> is raised when
    /// one came or went.
    /// </summary>
    public event EventHandler<DownloadChangedEventArgs>? ItemChanged;

    /// <summary>Gets the downloads, the newest first.</summary>
    public IReadOnlyList<DownloadItem> Items { get; private set; } = [];

    /// <summary>Gets how many run.</summary>
    public int RunningCount => Items.Count(item => item.State == DownloadState.Running);

    /// <summary>Saves what a server answers. The answer is the list's from here on, which disposes it.</summary>
    /// <param name="answer">The open answer (<c>WebDownloadRequestedEventArgs.Answer</c>).</param>
    /// <param name="folder">The full path of the folder, which is made when it is not there.</param>
    /// <param name="name">
    /// The name: <c>WebDownloadRequestedEventArgs.SuggestedName</c>, or what the user chose. A folder in it is left out.
    /// </param>
    /// <returns>The download, which runs, or has failed already when the folder takes no file.</returns>
    public DownloadItem Start(NetworkResponse answer, string folder, string name) => throw new NotImplementedException();

    /// <summary>Stops a download and deletes what is there of it.</summary>
    /// <param name="item">The download; one that has ended is left as it is.</param>
    public void Cancel(DownloadItem item) => throw new NotImplementedException();

    /// <summary>Takes a download that has ended off the list. Its file stays.</summary>
    /// <param name="item">The download; one that runs is left.</param>
    public void Remove(DownloadItem item) => throw new NotImplementedException();

    /// <summary>Takes all downloads that have ended off the list. Their files stay.</summary>
    public void RemoveEnded() => throw new NotImplementedException();

    /// <summary>
    /// Stops what runs, at the end of the browser; the window has asked the user before when <see cref="RunningCount"/> is not 0.
    /// The list is saved after this, by <see cref="ProfileWriter.FlushAsync"/>.
    /// </summary>
    /// <returns>A task that ends when no file is written to any more.</returns>
    public Task StopAsync() => throw new NotImplementedException();

    private void RaiseItemChanged(DownloadItem item) => ItemChanged?.Invoke(this, new DownloadChangedEventArgs(item));
}

/// <summary>Which download changed.</summary>
/// <param name="item">The download.</param>
public sealed class DownloadChangedEventArgs(DownloadItem item) : EventArgs
{
    /// <summary>Gets the download.</summary>
    public DownloadItem Item { get; } = item;
}
