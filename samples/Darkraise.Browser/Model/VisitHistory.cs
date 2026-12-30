namespace Darkraise.Browser.Model;

/// <summary>A visit to a page.</summary>
/// <param name="Address">Its address.</param>
/// <param name="Title">The page's title, which may be empty; <see cref="DisplayText.Line"/> before it is shown.</param>
/// <param name="At">When it was visited.</param>
public sealed record Visit(string Address, string Title, DateTimeOffset At);

/// <summary>
/// The web pages visited, in <c>history.json</c>: at most <see cref="MaxVisits"/> and <see cref="MaxAge"/>. Files of this computer
/// are in <see cref="RecentFiles"/> alone.
/// </summary>
public sealed class VisitHistory : ProfileStore
{
    /// <summary>The most visits that are kept.</summary>
    public const int MaxVisits = 10_000;

    /// <summary>Reads the visits and leaves out those that are too old.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">When a page is visited.</param>
    public VisitHistory(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("history.json", folder, writer, clock) { }

    /// <summary>Gets how long a visit is kept: 90 days.</summary>
    public static TimeSpan MaxAge { get; } = TimeSpan.FromDays(90);

    /// <summary>Gets the visits, the newest first.</summary>
    public IReadOnlyList<Visit> Items { get; private set; } = [];

    /// <summary>
    /// Notes a visit, once a page has loaded. The address visited last, as after a reload, only gets the new time and title.
    /// </summary>
    /// <param name="address">The address; one that is not http or https is left out, and a user name and a password in it.</param>
    /// <param name="title">The title.</param>
    public void Add(string address, string title) => throw new NotImplementedException();

    /// <summary>Gives the newest visit to an address its title, which a script may set after the load.</summary>
    /// <param name="address">The address; one that was not visited changes nothing.</param>
    /// <param name="title">The title.</param>
    public void SetTitle(string address, string title) => throw new NotImplementedException();

    /// <summary>Gets the visits whose title or address has every word of a text, whatever its case, the newest first.</summary>
    /// <param name="text">The text; an empty one finds all.</param>
    /// <param name="count">The most to give.</param>
    /// <returns>The visits.</returns>
    public IReadOnlyList<Visit> Search(string text, int count) => throw new NotImplementedException();

    /// <summary>Removes a visit.</summary>
    /// <param name="visit">The visit; one that is gone changes nothing.</param>
    public void Remove(Visit visit) => throw new NotImplementedException();

    /// <summary>Removes all visits, and their file at once.</summary>
    /// <returns>A task that ends when the file is gone.</returns>
    public Task ClearAsync() => throw new NotImplementedException();
}
