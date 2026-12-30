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
    private readonly IProfileFolder _folder;
    private readonly ProfileWriter _writer;
    private readonly ISecretBox _box;

    /// <summary>Creates the file; nothing is read yet.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="box">What encrypts it.</param>
    public CookieFile(IProfileFolder folder, ProfileWriter writer, ISecretBox box)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(box);
        (_folder, _writer, _box) = (folder, writer, box);
    }

    /// <summary>Reads the cookies, for <see cref="HttpPageNetwork.ImportCookies"/> before the first load.</summary>
    /// <returns>The cookies; none when there is no file, or one that cannot be read, which is set aside.</returns>
    public IReadOnlyList<WebCookie> Read() => throw new NotImplementedException();

    /// <summary>Has the cookies written soon. The same ones as last time are not written again.</summary>
    /// <param name="cookies">What <see cref="HttpPageNetwork.ExportCookies"/> gave.</param>
    public void Save(IReadOnlyList<WebCookie> cookies) => throw new NotImplementedException();

    /// <summary>Deletes the file at once.</summary>
    /// <returns>A task that ends when it is gone.</returns>
    public Task ClearAsync() => throw new NotImplementedException();
}
