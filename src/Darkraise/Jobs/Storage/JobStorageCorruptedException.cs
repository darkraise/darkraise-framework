namespace Darkraise.Jobs.Storage;

/// <summary>
/// The exception thrown when a job storage file is unreadable and has no readable backup. Every later
/// operation on the store throws it too, until a person repairs or deletes both the file and its backup.
/// </summary>
public sealed class JobStorageCorruptedException : Exception
{
    /// <summary>
    /// Creates the exception for an unreadable storage file.
    /// </summary>
    /// <param name="filePath">The unreadable file: the storage file, or its backup when the storage file is missing.</param>
    /// <param name="preservedCopyPath">Where the unreadable content of <paramref name="filePath"/> is kept.</param>
    /// <param name="innerException">The error that made the file unreadable, if any.</param>
    public JobStorageCorruptedException(string filePath, string preservedCopyPath, Exception? innerException = null)
        : base(BuildMessage(filePath, preservedCopyPath), innerException)
    {
        FilePath = filePath;
        PreservedCopyPath = preservedCopyPath;
    }

    /// <summary>
    /// Gets the unreadable file: the storage file, or its backup when the storage file is missing.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// Gets the path of the kept copy of the unreadable content of <see cref="FilePath"/>.
    /// </summary>
    public string PreservedCopyPath { get; }

    private static string BuildMessage(string filePath, string preservedCopyPath)
    {
        var file = filePath.EndsWith(".bak", StringComparison.Ordinal) ? filePath[..^".bak".Length] : filePath;
        return $"Job storage file '{filePath}' is unreadable and has no readable backup. Repair or delete both '{file}' and '{file}.bak'; the unreadable content is kept as '{preservedCopyPath}'.";
    }
}
