namespace Darkraise.Browser.Model;

/// <summary>The files of this computer that the user opened last, in <c>recent.json</c>.</summary>
public sealed class RecentFiles : ProfileStore
{
    /// <summary>The most files that are kept.</summary>
    public const int MaxFiles = 20;

    private readonly ProfileFile<IReadOnlyList<string>> _file;

    /// <summary>Reads the list. Whether a file is still there is not asked, because its disk may sleep.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes it.</param>
    /// <param name="clock">The time.</param>
    public RecentFiles(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("recent.json", folder, writer, clock)
    {
        _file = new(FileName, folder, writer, [], Parse, Format);
        Items = _file.Read();
    }

    /// <summary>Gets the full paths, the one opened last first.</summary>
    public IReadOnlyList<string> Items { get; private set; }

    /// <summary>Puts a file first, once it has loaded. A path that differs in case alone is the same file on Windows.</summary>
    /// <param name="path">Its full path; no address, and none of another computer.</param>
    public void Add(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (LocalPath.Is(path))
            Change(paths => [path, .. paths.Where(other => !IsSame(path, other)).Take(MaxFiles - 1)]);
    }

    /// <summary>Removes a file from the list.</summary>
    /// <param name="path">Its path; one that is not there changes nothing.</param>
    public void Remove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Items.Any(other => IsSame(path, other)))
            Change(paths => [.. paths.Where(other => !IsSame(path, other))]);
    }

    /// <summary>Removes all files from the list.</summary>
    public void Clear() => _ = ClearAsync();

    /// <summary>Removes all files from the list, and their file at once.</summary>
    /// <returns>A task that ends when the file is gone.</returns>
    public Task ClearAsync()
    {
        Items = [];
        Task gone = _file.DeleteAsync();
        RaiseChanged();
        return gone;
    }

    private static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string>? Parse(byte[] bytes) =>
        ProfileJson.Read(bytes, ProfileJson.Files.ListString) is { } paths
            ? [.. paths.Where(path => path is not null && LocalPath.Is(path)).Take(MaxFiles)]
            : null;

    private static byte[] Format(IReadOnlyList<string> paths) => ProfileJson.Write([.. paths], ProfileJson.Files.ListString);

    private void Change(Func<IReadOnlyList<string>, IReadOnlyList<string>> change)
    {
        Items = change(Items);
        _file.Change(change);
        RaiseChanged();
    }
}
