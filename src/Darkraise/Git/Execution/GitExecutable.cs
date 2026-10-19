using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Darkraise.Git.Execution;

public sealed record GitExecutable(string Path, Version Version)
{
    // git 2.40.0-2.43.0 reject --end-of-options on switch and reset; 2.43.1 fixed it.
    public static readonly Version MinimumVersion = new(2, 43, 1);

    public bool MeetsMinimum => Version >= MinimumVersion;

    public static async Task<GitExecutable?> ResolveAsync(
        string? overridePath = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = Locate(overridePath);
        if (path is null)
            return null;

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--version");

        Process? started;
        try
        {
            started = Process.Start(startInfo);
        }
        catch (Win32Exception)
        {
            // The override exists but cannot be run (not an executable, no permission).
            return null;
        }

        using var process = started;
        if (process is null)
            return null;

        string output;
        try
        {
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await error.ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Disposing a Process does not stop it; a cancelled or failed probe must not outlive this call.
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
            catch (Win32Exception)
            {
                // Exiting while being killed.
            }
            catch (AggregateException)
            {
                // Some descendants could not be killed.
            }
            throw;
        }

        var version = ParseVersion(output);
        return version is null ? null : new GitExecutable(path, version);
    }

    public static string? Locate(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
            return File.Exists(overridePath) ? System.IO.Path.GetFullPath(overridePath) : null;

        return FindOnPath(Environment.GetEnvironmentVariable("PATH")) ?? FindInRegistry() ?? FindInWellKnownFolders();
    }

    internal static string ExecutableName => OperatingSystem.IsWindows() ? "git.exe" : "git";

    public static Version? ParseVersion(string versionOutput)
    {
        ArgumentNullException.ThrowIfNull(versionOutput);

        const string prefix = "git version ";
        var text = versionOutput.Trim();
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        var numbers = new List<int>(3);
        foreach (var part in text[prefix.Length..].Split('.'))
        {
            if (numbers.Count == 3 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                break;
            numbers.Add(number);
        }

        return numbers.Count switch
        {
            3 => new Version(numbers[0], numbers[1], numbers[2]),
            2 => new Version(numbers[0], numbers[1]),
            _ => null,
        };
    }

    internal static string? FindOnPath(string? pathVariable)
    {
        if (string.IsNullOrEmpty(pathVariable))
            return null;

        var entries = pathVariable.Split(
            System.IO.Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        foreach (var entry in entries)
        {
            var candidate = System.IO.Path.Combine(entry.Trim('"'), ExecutableName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string? FindInRegistry()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GitForWindows");
        if (key?.GetValue("InstallPath") is not string installPath)
            return null;

        var candidate = System.IO.Path.Combine(installPath, "cmd", "git.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private static string? FindInWellKnownFolders()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ?
            [
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "Git",
                    "cmd",
                    "git.exe"
                ),
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "Git",
                    "cmd",
                    "git.exe"
                ),
            ]
            : ["/usr/bin/git", "/usr/local/bin/git", "/opt/homebrew/bin/git"];
        foreach (var candidate in candidates)
        {
            if (System.IO.Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
