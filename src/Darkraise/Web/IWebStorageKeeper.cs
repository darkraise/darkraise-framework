namespace Darkraise.Web;

/// <summary>Whose items they are: those of an origin on the pages of one site.</summary>
/// <param name="Site">The site of the page in the window, such as <c>https://example.org</c>.</param>
/// <param name="Origin">The origin of the page that keeps them, the same site's outside of frames.</param>
public readonly record struct WebStorageKey(string Site, string Origin);

/// <summary>
/// Keeps what a <see cref="WebStorage"/> holds for longer than the program runs. It is called on the thread of the pages, in the
/// middle of a script, so it writes later and elsewhere.
/// </summary>
public interface IWebStorageKeeper
{
    /// <summary>Reads what was kept, with the changes that are not written yet. It is asked when a page first uses its storage.</summary>
    /// <param name="key">Whose items.</param>
    /// <returns>The items in their order; none when nothing was kept or it cannot be read.</returns>
    IReadOnlyCollection<KeyValuePair<string, string>> Read(WebStorageKey key);

    /// <summary>Tells of an item that has another value or is gone.</summary>
    /// <param name="key">Whose item.</param>
    /// <param name="name">The item's name.</param>
    /// <param name="value">Its value; null when it was removed.</param>
    /// <param name="all">
    /// Copies all items as they are now, for a keeper that has gathered too many changes; on the thread of the pages alone.
    /// </param>
    void Change(WebStorageKey key, string name, string? value, Func<KeyValuePair<string, string>[]> all);

    /// <summary>Tells that all items were removed.</summary>
    /// <param name="key">Whose items.</param>
    void Clear(WebStorageKey key);
}
