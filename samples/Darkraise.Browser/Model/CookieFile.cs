using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>
/// The cookies that outlive the session, encrypted, in <c>cookies.bin</c>. They sign the user in to sites: their names and values
/// go nowhere else, into no message either.
/// </summary>
public sealed class CookieFile
{
    internal const string FileName = "cookies.bin";

    private readonly SecretList<Key, WebCookie> _list;

    /// <summary>Creates the file; nothing is read yet.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="box">What encrypts it.</param>
    /// <param name="clock">The time.</param>
    public CookieFile(IProfileFolder folder, ProfileWriter writer, ISecretBox box, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(clock);
        _list = new(
            FileName,
            folder,
            writer,
            box,
            ProfileJson.Files.ListWebCookie,
            static cookie => cookie is { Name: not null, Value: not null, Domain: not null, Path: not null },
            static cookie => new(cookie.Domain, cookie.IsHostOnly, cookie.Path, cookie.Name),
            static cookie => cookie.Expires,
            clock
        );
    }

    private readonly record struct Key(string Domain, bool IsHostOnly, string Path, string Name);

    /// <summary>Reads the cookies, for <see cref="HttpPageNetwork.ImportCookies"/> before the first load.</summary>
    /// <returns>The cookies; none when there is no file, or one that cannot be read, which is set aside.</returns>
    public IReadOnlyList<WebCookie> Read() => _list.Read();

    /// <summary>Has the cookies written soon. The same ones as last time are not written again.</summary>
    /// <param name="cookies">What <see cref="HttpPageNetwork.ExportCookies"/> gave.</param>
    public void Save(IReadOnlyList<WebCookie> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        _list.Save(cookies.Where(cookie => cookie.Expires is not null));
    }

    /// <summary>Deletes the file at once. The cookies of the network are to be cleared before, or the next save brings them back.</summary>
    /// <returns>A task that ends when it is gone.</returns>
    public Task ClearAsync() => _list.ClearAsync();
}
