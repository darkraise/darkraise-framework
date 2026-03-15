namespace Darkraise.Jobs.Storage;

/// <summary>
/// Configuration options for file-based job storage.
/// </summary>
public sealed class FileStorageOptions
{
    /// <summary>
    /// Gets or sets the root directory for job storage files. Default is "jobs".
    /// </summary>
    public string Directory { get; set; } = "jobs";

    /// <summary>
    /// Gets or sets the maximum number of history entries to retain per job. Default is 50.
    /// </summary>
    public int MaxHistoryEntriesPerJob { get; set; } = 50;
}
