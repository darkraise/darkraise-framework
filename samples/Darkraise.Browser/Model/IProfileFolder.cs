namespace Darkraise.Browser.Model;

/// <summary>A file of the profile.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Bytes">How long it is.</param>
/// <param name="Written">When it was written last.</param>
public readonly record struct ProfileEntry(string Name, long Bytes, DateTimeOffset Written);

/// <summary>
/// The user's profile: small files by name, such as <c>bookmarks.json</c>. Members may be called from any thread, for one file
/// by one thread at a time. Another browser of the same user may use the same profile.
/// </summary>
public interface IProfileFolder
{
    /// <summary>Reads a file.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>What it holds; null when there is none.</returns>
    /// <exception cref="IOException">It is there and could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It may not be read.</exception>
    byte[]? Read(string name);

    /// <summary>Writes a file whole: under another name first, which then takes its place, so that no half of one is ever there.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">What it holds.</param>
    /// <exception cref="IOException">It could not be written; the one before is still there.</exception>
    /// <exception cref="UnauthorizedAccessException">It may not be written; the one before is still there.</exception>
    void Write(string name, ReadOnlyMemory<byte> content);

    /// <summary>Keeps a file that makes no sense as <c>name.bad</c>, in place of one kept before; without a file it does nothing.</summary>
    /// <param name="name">Its name.</param>
    void SetAside(string name);

    /// <summary>Deletes a file and the one set aside, if they are there.</summary>
    /// <param name="name">Its name.</param>
    void Delete(string name);

    /// <summary>Lists files, also those set aside.</summary>
    /// <param name="prefix">What their names begin with: letters, digits and dashes.</param>
    /// <returns>The files, in no order.</returns>
    /// <exception cref="IOException">The profile could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The profile may not be read.</exception>
    IReadOnlyList<ProfileEntry> List(string prefix);

    /// <summary>Takes a lock that one holder has at a time, among all browsers that use the profile. It ends with its holder's process.</summary>
    /// <param name="name">The lock's name.</param>
    /// <returns>The lock, to be disposed; null when somebody has it.</returns>
    /// <exception cref="IOException">The profile takes no lock.</exception>
    /// <exception cref="UnauthorizedAccessException">The profile takes no lock.</exception>
    IDisposable? TryLock(string name);
}
