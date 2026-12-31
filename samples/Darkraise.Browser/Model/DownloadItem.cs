namespace Darkraise.Browser.Model;

/// <summary>How a download stands.</summary>
public enum DownloadState
{
    /// <summary>The file arrives, into <c>Path.part</c>.</summary>
    Running,

    /// <summary>The file is whole and has its name.</summary>
    Finished,

    /// <summary>The user stopped it; nothing of the file is left.</summary>
    Cancelled,

    /// <summary>It broke off, or the browser ended before it did; nothing of the file is left.</summary>
    Failed,
}

/// <summary>A download as the list shows it. Its properties change on the window's thread, before <see cref="Downloads.ItemChanged"/>.</summary>
public sealed class DownloadItem
{
    /// <summary>Gets what tells the download from others in the file of the list.</summary>
    internal string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets the address the file came from, after the redirects, without a user name and a password.</summary>
    public required string Address { get; init; }

    /// <summary>
    /// Gets the full path of the file, which is there once the download has finished. It is another one then when a file has taken
    /// the name in the meantime.
    /// </summary>
    public string Path { get; internal set; } = "";

    /// <summary>Gets the file's name; <see cref="DisplayText.Line"/> before it is shown.</summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Gets when it began.</summary>
    public required DateTimeOffset Started { get; init; }

    /// <summary>Gets when it ended; null while it runs.</summary>
    public DateTimeOffset? Ended { get; internal set; }

    /// <summary>Gets how it stands.</summary>
    public DownloadState State { get; internal set; }

    /// <summary>Gets why it failed, one sentence for the user; null unless it did.</summary>
    public string? Reason { get; internal set; }

    /// <summary>Gets the bytes that are there.</summary>
    public long BytesReceived { get; internal set; }

    /// <summary>Gets the size of the file as the server told it; null when it did not.</summary>
    public long? BytesExpected { get; internal set; }

    /// <summary>Gets how fast the last seconds were, in bytes a second; 0 unless it runs.</summary>
    public double BytesPerSecond { get; internal set; }

    /// <summary>Gets how long it will take still; null when nobody can tell.</summary>
    public TimeSpan? Remaining =>
        State == DownloadState.Running && BytesExpected is { } all && BytesPerSecond > 0
            ? TimeSpan.FromSeconds(
                Math.Min(Math.Max(0, all - BytesReceived) / BytesPerSecond, TimeSpan.FromDays(99).TotalSeconds)
            )
            : null;

    /// <summary>
    /// Gets whether Windows can run the file or do what it says when it is opened: a program, a script, an installer, a shortcut, a
    /// disk image. The window asks before it runs one.
    /// </summary>
    public bool IsProgram => FileNames.IsProgram(Name);

    /// <summary>Gets whether the file's program only shows it. The window asks before it opens any other.</summary>
    public bool IsDocument => FileNames.IsDocument(Name);
}
