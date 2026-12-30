namespace Darkraise.Browser.Model;

/// <summary>The files of this computer that the user opened last, in <c>recent.json</c>.</summary>
public sealed class RecentFiles : ProfileStore
{
    /// <summary>The most files that are kept.</summary>
    public const int MaxFiles = 20;

    /// <summary>Reads the list. Whether a file is still there is not asked, because its disk may sleep.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="clock">The time.</param>
    public RecentFiles(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("recent.json", folder, writer, clock) { }

    /// <summary>Gets the full paths, the one opened last first.</summary>
    public IReadOnlyList<string> Items { get; private set; } = [];

    /// <summary>Puts a file first, once it has loaded. A path that differs in case alone is the same file on Windows.</summary>
    /// <param name="path">Its full path; no address, and none of another computer.</param>
    public void Add(string path) => throw new NotImplementedException();

    /// <summary>Removes a file from the list.</summary>
    /// <param name="path">Its path; one that is not there changes nothing.</param>
    public void Remove(string path) => throw new NotImplementedException();

    /// <summary>Removes all files from the list.</summary>
    public void Clear() => throw new NotImplementedException();
}
