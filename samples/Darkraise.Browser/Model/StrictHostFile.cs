using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>
/// The sites that asked for https alone, encrypted, in <c>https.bin</c>: they are not asked over http at the next start either. They
/// tell where the user has been.
/// </summary>
public sealed class StrictHostFile
{
    internal const string FileName = "https.bin";

    private readonly SecretList<string, StrictHost> _list;

    /// <summary>Creates the file; nothing is read yet.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="box">What encrypts it.</param>
    /// <param name="clock">The time.</param>
    public StrictHostFile(IProfileFolder folder, ProfileWriter writer, ISecretBox box, TimeProvider clock)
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
            ProfileJson.Files.ListStrictHost,
            static host => host.Host is not null,
            static host => host.Host,
            static host => host.Ends,
            clock
        );
    }

    /// <summary>Reads the sites, for <see cref="HttpPageNetwork.ImportStrictHosts"/> before the first load.</summary>
    /// <returns>The sites; none when there is no file, or one that cannot be read, which is set aside.</returns>
    public IReadOnlyList<StrictHost> Read() => _list.Read();

    /// <summary>Has the sites written soon. The same ones as last time are not written again.</summary>
    /// <param name="hosts">What <see cref="HttpPageNetwork.ExportStrictHosts"/> gave.</param>
    public void Save(IReadOnlyList<StrictHost> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        _list.Save(hosts);
    }

    /// <summary>Deletes the file at once. Those of the network are to be cleared before, or the next save brings them back.</summary>
    /// <returns>A task that ends when it is gone.</returns>
    public Task ClearAsync() => _list.ClearAsync();
}
