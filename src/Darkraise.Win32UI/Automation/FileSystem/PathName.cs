namespace Darkraise.Win32UI.Automation.FileSystem;

/// <summary>
/// Path manipulation utilities. Pure BCL — zero external dependencies.
/// </summary>
public static class PathName
{
    /// <summary>Expands environment variables and resolves to a full path.</summary>
    public static string Expand(string path) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));

    /// <summary>Returns true if the path is fully qualified (absolute).</summary>
    public static bool IsFullPath(string path) => Path.IsPathFullyQualified(path);

    /// <summary>Returns the normalized full path with consistent separators.</summary>
    public static string Normalize(string path) => Path.GetFullPath(path);

    /// <summary>Gets the directory name from a path.</summary>
    public static string? GetDirectory(string path) => Path.GetDirectoryName(path);

    /// <summary>Gets the file name and extension from a path.</summary>
    public static string GetFileName(string path) => Path.GetFileName(path);

    /// <summary>Gets the file name without extension from a path.</summary>
    public static string GetFileNameWithoutExtension(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>Gets the extension (including the dot) from a path.</summary>
    public static string GetExtension(string path) => Path.GetExtension(path);

    /// <summary>Changes the extension of a path.</summary>
    public static string ChangeExtension(string path, string extension) => Path.ChangeExtension(path, extension);

    /// <summary>Combines multiple path segments.</summary>
    public static string Combine(params string[] parts) => Path.Combine(parts);

    /// <summary>Gets the path of the system temporary folder.</summary>
    public static string GetTempPath() => Path.GetTempPath();

    /// <summary>Creates a temporary file and returns its path.</summary>
    public static string GetTempFileName() => Path.GetTempFileName();
}
