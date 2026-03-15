using System.Runtime.InteropServices;
using Darkraise.Text.Ini;

namespace Darkraise.Git;

/// <summary>
/// Helper class for Git operations.
/// </summary>
public static class GitHelper
{
    private static string? _cachedGitPath;
    private static IniScheme? _gitConfigScheme;

    /// <summary>
    /// Gets the path to the installed Git executable.
    /// </summary>
    /// <returns>The path to the git executable, or null if not found.</returns>
    public static string? GetInstalledGitPath()
    {
        if (_cachedGitPath != null && File.Exists(_cachedGitPath))
            return _cachedGitPath;

        _cachedGitPath = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? FindGitOnWindows()
            : FindGitOnUnix();

        return _cachedGitPath;
    }

    /// <summary>
    /// Checks if Git is installed and available.
    /// </summary>
    public static bool IsGitInstalled() => GetInstalledGitPath() != null;

    /// <summary>
    /// Gets the default INI scheme for parsing Git config files.
    /// </summary>
    public static IniScheme DefaultGitConfigScheme
    {
        get
        {
            _gitConfigScheme ??= new IniSchemeBuilder()
                .SectionStartBy("[")
                .SectionEndBy("]")
                .SectionValueStartBy("\"")
                .SectionValueEndBy("\"")
                .HasPropertyAssignment("=")
                .WriteIndentation(true)
                .IndentBy('\t')
                .IndentMultiplyBy(1)
                .CommentStartBy(";")
                .AllowBlankLines(false)
                .Build();
            return _gitConfigScheme;
        }
    }

    private static string? FindGitOnWindows()
    {
        // Try common installation paths first
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        string[] commonPaths =
        [
            Path.Combine(programFiles, "Git", "bin", "git.exe"),
            Path.Combine(programFilesX86, "Git", "bin", "git.exe"),
            Path.Combine(programFiles, "Git", "cmd", "git.exe"),
            Path.Combine(programFilesX86, "Git", "cmd", "git.exe"),
        ];

        foreach (var path in commonPaths)
        {
            if (File.Exists(path))
                return path;
        }

        // Search in PATH environment variable
        return FindInPath("git.exe");
    }

    private static string? FindGitOnUnix()
    {
        // Common Unix paths
        string[] commonPaths =
        [
            "/usr/bin/git",
            "/usr/local/bin/git",
            "/opt/homebrew/bin/git", // macOS Homebrew
            "/opt/local/bin/git",    // macOS MacPorts
        ];

        foreach (var path in commonPaths)
        {
            if (File.Exists(path))
                return path;
        }

        // Search in PATH environment variable
        return FindInPath("git");
    }

    private static string? FindInPath(string executable)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
            return null;

        var separator = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ';' : ':';
        var paths = pathEnv.Split(separator, StringSplitOptions.RemoveEmptyEntries);

        foreach (var dir in paths)
        {
            try
            {
                var fullPath = Path.Combine(dir, executable);
                if (File.Exists(fullPath))
                    return fullPath;
            }
            catch
            {
                // Ignore invalid paths
            }
        }

        return null;
    }

    /// <summary>
    /// Checks if the specified directory is a Git repository.
    /// </summary>
    /// <param name="directory">The directory to check.</param>
    /// <returns>True if the directory is a Git repository.</returns>
    public static bool IsGitRepository(string directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return false;

        var gitDir = Path.Combine(directory, ".git");
        return Directory.Exists(gitDir) || File.Exists(gitDir); // File for worktrees
    }

    /// <summary>
    /// Finds the root directory of a Git repository.
    /// </summary>
    /// <param name="startDirectory">The directory to start searching from.</param>
    /// <returns>The root directory of the Git repository, or null if not found.</returns>
    public static string? FindRepositoryRoot(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);

        while (dir != null)
        {
            if (IsGitRepository(dir.FullName))
                return dir.FullName;

            dir = dir.Parent;
        }

        return null;
    }
}
