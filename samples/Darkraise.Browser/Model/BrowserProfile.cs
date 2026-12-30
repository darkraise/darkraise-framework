namespace Darkraise.Browser.Model;

/// <summary>All that the browser keeps for its user, read when it starts. It belongs to the window's thread.</summary>
public sealed class BrowserProfile
{
    /// <summary>Reads the profile.</summary>
    /// <param name="folder">Where it is.</param>
    /// <param name="box">What encrypts the cookies.</param>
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
        Cookies = new CookieFile(folder, Writer, box);
    }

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

    /// <summary>Ends the browser's work on files: stops the downloads and writes what is not written yet.</summary>
    /// <returns>A task that ends when the program may end.</returns>
    public async Task CloseAsync()
    {
        await Downloads.StopAsync().ConfigureAwait(true);
        await Writer.FlushAsync().ConfigureAwait(false);
    }
}
