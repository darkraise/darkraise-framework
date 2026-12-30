namespace Darkraise.Browser.Model;

/// <summary>A page the user wants to find again.</summary>
/// <param name="Address">Its address, or a file's.</param>
/// <param name="Title">The title as the page or the user gave it; <see cref="DisplayText.Line"/> before it is shown.</param>
/// <param name="Added">When it was added.</param>
public sealed record Bookmark(string Address, string Title, DateTimeOffset Added);

/// <summary>The bookmarks in the user's order, one for an address, in <c>bookmarks.json</c>.</summary>
public sealed class Bookmarks : ProfileStore
{
    /// <summary>Reads the bookmarks.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">When one was added.</param>
    public Bookmarks(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("bookmarks.json", folder, writer, clock) { }

    /// <summary>Gets the bookmarks.</summary>
    public IReadOnlyList<Bookmark> Items { get; private set; } = [];

    /// <summary>Gets the bookmark of an address; null for none. The star of the address bar follows it.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The bookmark.</returns>
    public Bookmark? Find(string address) => throw new NotImplementedException();

    /// <summary>Adds a page at the end; one that is there already gets the title and keeps its place.</summary>
    /// <param name="address">The address; a user name and a password in it are not kept.</param>
    /// <param name="title">The title; the address when it is empty.</param>
    /// <returns>The bookmark.</returns>
    public Bookmark Add(string address, string title) => throw new NotImplementedException();

    /// <summary>Gives a bookmark another title or address, in its place. The bookmark that had the new address goes.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    /// <param name="address">The address.</param>
    /// <param name="title">The title.</param>
    public void Edit(Bookmark bookmark, string address, string title) => throw new NotImplementedException();

    /// <summary>Removes a bookmark.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    public void Remove(Bookmark bookmark) => throw new NotImplementedException();

    /// <summary>Moves a bookmark.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    /// <param name="index">Its place once it has moved.</param>
    public void Move(Bookmark bookmark, int index) => throw new NotImplementedException();
}
