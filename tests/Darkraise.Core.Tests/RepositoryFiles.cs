using System.Runtime.CompilerServices;

namespace Darkraise.Tests;

/// <summary>
/// Finds files of the repository from a test. A CI build maps source paths (<c>ContinuousIntegrationBuild</c>), so
/// <c>[CallerFilePath]</c> is no path on disk there, and the NativeAOT host runs from a folder outside the checkout:
/// the root is searched above the binary, then above the directory the process started in.
/// </summary>
internal static class RepositoryFiles
{
    public static string Root { get; } = FindRoot();

    /// <summary>The full path of a file given relative to the repository root, with '/' separators.</summary>
    public static string Path(string relative) =>
        System.IO.Path.Combine([Root, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    /// <summary>
    /// The pieces of a file between a line that is <paramref name="begin"/> and the next one that is <paramref name="end"/>,
    /// without indentation, so that a sample of a README equals the same lines of a test.
    /// </summary>
    public static List<string> Blocks(string relative, string begin, string end)
    {
        var blocks = new List<string>();
        List<string>? block = null;
        foreach (string line in File.ReadAllLines(Path(relative)).Select(line => line.Trim()))
        {
            if (line == begin)
                block = [];
            else if (line == end && block is not null)
            {
                blocks.Add(string.Join('\n', block).Trim());
                block = null;
            }
            else
                block?.Add(line);
        }

        return blocks;
    }

    private static string FindRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, StartDirectory.Path ?? Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? dir = new(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(System.IO.Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                    return dir.FullName;
            }
        }

        throw new InvalidOperationException(
            $"no 'Darkraise Framework.slnx' above '{AppContext.BaseDirectory}' or '{StartDirectory.Path ?? Directory.GetCurrentDirectory()}'"
        );
    }

    // With a TRX report the test platform runs the tests in a child process started in the binary's folder, which for the
    // NativeAOT host is outside the checkout, so the first process keeps the directory it started in in a variable its
    // children inherit. A class of its own, so that capturing it does not run the root search at start-up.
    internal static class StartDirectory
    {
        private const string Variable = "DARKRAISE_TESTS_START_DIRECTORY";

        public static string? Path { get; private set; }

        [ModuleInitializer]
        internal static void Capture()
        {
            Path = Environment.GetEnvironmentVariable(Variable) ?? Directory.GetCurrentDirectory();
            Environment.SetEnvironmentVariable(Variable, Path);
        }
    }
}
