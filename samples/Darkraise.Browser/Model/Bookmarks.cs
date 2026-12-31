namespace Darkraise.Browser.Model;

/// <summary>A page the user wants to find again.</summary>
/// <param name="Address">Its address, or a file's.</param>
/// <param name="Title">The title as the page or the user gave it; <see cref="DisplayText.Line"/> before it is shown.</param>
/// <param name="Added">When it was added.</param>
public sealed record Bookmark(string Address, string Title, DateTimeOffset Added);

/// <summary>The bookmarks in the user's order, one for an address, in <c>bookmarks.json</c>.</summary>
public sealed class Bookmarks : ProfileStore
{
    private readonly ProfileFile<IReadOnlyList<Bookmark>> _file;

    /// <summary>Reads the bookmarks.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">When one was added.</param>
    public Bookmarks(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("bookmarks.json", folder, writer, clock)
    {
        _file = new(FileName, folder, writer, [], Parse, Format);
        Items = _file.Read();
    }

    /// <summary>Gets the bookmarks.</summary>
    public IReadOnlyList<Bookmark> Items { get; private set; }

    /// <summary>Gets the bookmark of an address; null for none. The star of the address bar follows it.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The bookmark.</returns>
    public Bookmark? Find(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return KeptText.Address(address) is { } kept ? Items.FirstOrDefault(item => KeptText.IsSame(item.Address, kept)) : null;
    }

    /// <summary>Adds a page at the end; one that is there already gets the title and keeps its place.</summary>
    /// <param name="address">The address; a user name and a password in it are not kept.</param>
    /// <param name="title">The title; the address when it is empty.</param>
    /// <returns>The bookmark; null for an address that is neither a web page's nor that of a file of this computer.</returns>
    public Bookmark? Add(string address, string title)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (Create(address, title, Clock.GetUtcNow()) is not { } added)
            return null;
        if (Find(added.Address) is { } old)
            added = old with { Title = added.Title };
        Change(items =>
            IndexOf(items, added) is >= 0 and var index
                ? Replaced(items, index, items[index] with { Title = added.Title })
                : [.. items, added]
        );
        return added;
    }

    /// <summary>Gives a bookmark another title or address, in its place. The bookmark that had the new address goes.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    /// <param name="address">The address.</param>
    /// <param name="title">The title; the address when it is empty.</param>
    /// <returns>Whether the address can be a bookmark's; else nothing has changed.</returns>
    public bool Edit(Bookmark bookmark, string address, string title)
    {
        ArgumentNullException.ThrowIfNull(bookmark);
        ArgumentNullException.ThrowIfNull(address);
        if (Create(address, title, bookmark.Added) is not { } edited)
            return false;
        if (Find(bookmark.Address) is { } old && old != edited)
            Change(items =>
                IndexOf(items, bookmark) is >= 0 and var index
                    ?
                    [
                        .. Replaced(items, index, edited)
                            .Where((item, at) => at == index || !KeptText.IsSame(item.Address, edited.Address)),
                    ]
                    : items
            );
        return true;
    }

    /// <summary>Removes a bookmark.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    public void Remove(Bookmark bookmark)
    {
        ArgumentNullException.ThrowIfNull(bookmark);
        if (IndexOf(Items, bookmark) >= 0)
            Change(items => [.. items.Where(item => !KeptText.IsSame(item.Address, bookmark.Address))]);
    }

    /// <summary>Moves a bookmark.</summary>
    /// <param name="bookmark">The bookmark; one that is gone changes nothing.</param>
    /// <param name="index">Its place once it has moved.</param>
    public void Move(Bookmark bookmark, int index)
    {
        ArgumentNullException.ThrowIfNull(bookmark);
        if (IndexOf(Items, bookmark) is >= 0 and var now && now != Math.Clamp(index, 0, Items.Count - 1))
            Change(items => Moved(items, bookmark, index));
    }

    /// <summary>
    /// Adds the bookmarks of a file (<see cref="BookmarkFile.Read"/>) at the end. An address that is there already keeps the
    /// user's title and place.
    /// </summary>
    /// <param name="bookmarks">The bookmarks.</param>
    /// <returns>How many were added.</returns>
    public int Import(IReadOnlyList<Bookmark> bookmarks)
    {
        ArgumentNullException.ThrowIfNull(bookmarks);
        Bookmark[] sound = [.. Sound(bookmarks)];
        int before = Items.Count;
        if (Merged(Items, sound).Count > before)
            Change(items => Merged(items, sound));
        return Items.Count - before;
    }

    /// <summary>Makes a bookmark of texts that may come from anywhere; null when the address is none that is kept.</summary>
    internal static Bookmark? Create(string? address, string? title, DateTimeOffset added) =>
        KeptText.Address(address) is { } kept
            ? new Bookmark(kept, KeptText.Title(title) is { Length: > 0 } line ? line : KeptText.Title(kept), added)
            : null;

    private static int IndexOf(IReadOnlyList<Bookmark> items, Bookmark bookmark)
    {
        for (int i = 0; i < items.Count; i++)
            if (KeptText.IsSame(items[i].Address, bookmark.Address))
                return i;
        return -1;
    }

    private static List<Bookmark> Replaced(IReadOnlyList<Bookmark> items, int index, Bookmark bookmark) =>
        [.. items.Take(index), bookmark, .. items.Skip(index + 1)];

    private static IReadOnlyList<Bookmark> Moved(IReadOnlyList<Bookmark> items, Bookmark bookmark, int index)
    {
        int from = IndexOf(items, bookmark);
        if (from < 0)
            return items;
        List<Bookmark> moved = [.. items];
        moved.RemoveAt(from);
        moved.Insert(Math.Clamp(index, 0, moved.Count), items[from]);
        return moved;
    }

    private static List<Bookmark> Merged(IReadOnlyList<Bookmark> items, IEnumerable<Bookmark> others)
    {
        var known = items.Select(Key).ToHashSet(StringComparer.Ordinal);
        return [.. items, .. others.Where(other => known.Add(Key(other)))];
    }

    private static string Key(Bookmark bookmark) =>
        LocalPath.Is(bookmark.Address) ? bookmark.Address.ToUpperInvariant() : bookmark.Address;

    private static IEnumerable<Bookmark> Sound(IEnumerable<Bookmark?> bookmarks) =>
        bookmarks
            .Select(bookmark => bookmark is null ? null : Create(bookmark.Address, bookmark.Title, bookmark.Added))
            .OfType<Bookmark>();

    private static List<Bookmark>? Parse(byte[] bytes) =>
        ProfileJson.Read(bytes, ProfileJson.Files.ListBookmark) is { } items ? Merged([], Sound(items)) : null;

    private static byte[] Format(IReadOnlyList<Bookmark> items) => ProfileJson.Write([.. items], ProfileJson.Files.ListBookmark);

    private void Change(Func<IReadOnlyList<Bookmark>, IReadOnlyList<Bookmark>> change)
    {
        Items = change(Items);
        _file.Change(change);
        RaiseChanged();
    }
}
