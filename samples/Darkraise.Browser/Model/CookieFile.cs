using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>Encrypts what the profile keeps so that only this user of this computer reads it. Members may be called from any thread.</summary>
public interface ISecretBox
{
    /// <summary>Encrypts bytes.</summary>
    /// <param name="content">The bytes.</param>
    /// <returns>What to write to the disk.</returns>
    /// <exception cref="IOException">The system cannot encrypt now; nothing is written then.</exception>
    byte[] Close(ReadOnlySpan<byte> content);

    /// <summary>Decrypts what <see cref="Close"/> gave.</summary>
    /// <param name="closed">The encrypted bytes, from a file that may be damaged.</param>
    /// <returns>The bytes, or null when they are not this user's or are damaged.</returns>
    byte[]? Open(ReadOnlySpan<byte> closed);
}

/// <summary>
/// The cookies that outlive the session, encrypted, in <c>cookies.bin</c>. They sign the user in to sites: their names and values
/// go nowhere else, into no message either. The network says nothing when a cookie changes, so the window saves them a while after a
/// load, and at the end.
/// </summary>
public sealed class CookieFile
{
    internal const string FileName = "cookies.bin";

    private readonly ProfileFile<IReadOnlyList<WebCookie>> _file;

    // What the file has of this browser, as far as it knows. Another browser may keep other cookies there.
    private Dictionary<Key, WebCookie> _saved = [];

    private bool _isCleared;

    /// <summary>Creates the file; nothing is read yet.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="box">What encrypts it.</param>
    public CookieFile(IProfileFolder folder, ProfileWriter writer, ISecretBox box)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(box);
        _file = new(
            FileName,
            folder,
            writer,
            [],
            bytes =>
                box.Open(bytes) is { } open && ProfileJson.Read(open, ProfileJson.Files.ListWebCookie) is { } cookies
                    ?
                    [
                        .. cookies.Where(cookie =>
                            cookie is { Name: not null, Value: not null, Domain: not null, Path: not null }
                        ),
                    ]
                    : null,
            cookies => box.Close(ProfileJson.Write([.. cookies], ProfileJson.Files.ListWebCookie))
        );
    }

    private readonly record struct Key(string Domain, bool IsHostOnly, string Path, string Name)
    {
        public static Key Of(WebCookie cookie) => new(cookie.Domain, cookie.IsHostOnly, cookie.Path, cookie.Name);
    }

    /// <summary>Reads the cookies, for <see cref="HttpPageNetwork.ImportCookies"/> before the first load.</summary>
    /// <returns>The cookies; none when there is no file, or one that cannot be read, which is set aside.</returns>
    public IReadOnlyList<WebCookie> Read()
    {
        if (_isCleared)
            return [];
        IReadOnlyList<WebCookie> cookies = _file.Read();
        _saved = ByKey(cookies);
        return cookies;
    }

    /// <summary>Has the cookies written soon. The same ones as last time are not written again.</summary>
    /// <param name="cookies">What <see cref="HttpPageNetwork.ExportCookies"/> gave.</param>
    public void Save(IReadOnlyList<WebCookie> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        Dictionary<Key, WebCookie> now = ByKey(cookies.Where(cookie => cookie.Expires is not null));
        WebCookie[] changed = [.. now.Values.Where(cookie => _saved.GetValueOrDefault(Key.Of(cookie)) != cookie)];
        HashSet<Key> replaced = [.. changed.Select(Key.Of), .. _saved.Keys.Where(key => !now.ContainsKey(key))];
        if (replaced.Count == 0)
            return;
        _saved = now;
        _file.Change(others => [.. others.Where(cookie => !replaced.Contains(Key.Of(cookie))), .. changed]);
    }

    /// <summary>Deletes the file at once. The cookies of the network are to be cleared before, or the next save brings them back.</summary>
    /// <returns>A task that ends when it is gone.</returns>
    public Task ClearAsync()
    {
        _saved = [];
        _isCleared = true;
        return _file.DeleteAsync();
    }

    private static Dictionary<Key, WebCookie> ByKey(IEnumerable<WebCookie> cookies)
    {
        var byKey = new Dictionary<Key, WebCookie>();
        foreach (WebCookie cookie in cookies)
            byKey[Key.Of(cookie)] = cookie;
        return byKey;
    }
}
