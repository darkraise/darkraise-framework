namespace Darkraise.Tests;

/// <summary>
/// Finds files of the repository from a test. A CI build maps source paths (<c>ContinuousIntegrationBuild</c>), so
/// <c>[CallerFilePath]</c> is no path on disk there, and the NativeAOT host runs from a folder outside the checkout:
/// the root is searched above the binary, then above the working directory.
/// </summary>
internal static class RepositoryFiles
{
    public static string Root { get; } = FindRoot();

    /// <summary>The full path of a file given relative to the repository root, with '/' separators.</summary>
    public static string Path(string relative) =>
        System.IO.Path.Combine([Root, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string FindRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? dir = new(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(System.IO.Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                    return dir.FullName;
            }
        }

        throw new InvalidOperationException(
            $"no 'Darkraise Framework.slnx' above '{AppContext.BaseDirectory}' or '{Directory.GetCurrentDirectory()}'"
        );
    }
}
