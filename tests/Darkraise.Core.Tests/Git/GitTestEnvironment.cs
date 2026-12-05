using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

internal sealed class GitTestEnvironment : IDisposable
{
    private static readonly Version RequiredVersion = new(2, 45);

    // The tests create reftable repositories, which need git 2.45 even though the engine supports 2.43.1.
    private static readonly Lazy<GitExecutable> Git = new(() =>
    {
        var git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git is required to run the Git tests.");
        if (git.Version < RequiredVersion)
            throw new InvalidOperationException($"The Git tests need git {RequiredVersion}+; found {git.Version}.");
        return git;
    });

    public GitTestEnvironment()
    {
        // git reports paths with every symbolic link resolved (macOS's /var is a link to /private/var), so a root
        // under a link would never match the paths git returns.
        Root = Path.Combine(ResolveLinks(Path.GetTempPath()), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Home = Path.Combine(Root, "home");
        Directory.CreateDirectory(Home);
        File.WriteAllText(Path.Combine(Home, ".gitconfig"), string.Empty);
        Runner = new GitRunner(
            Git.Value,
            new GitRunnerOptions { Isolation = new GitIsolation(Home), Scheduler = new GitProcessScheduler() }
        );
    }

    public string Root { get; }

    private static string ResolveLinks(string path)
    {
        var full = Path.GetFullPath(path);
        var resolved = Path.GetPathRoot(full)!;
        foreach (var segment in full[resolved.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, segment);
            if (new DirectoryInfo(resolved).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                resolved = ResolveLinks(target.FullName);
        }
        return resolved;
    }

    public string Home { get; }

    public GitRunner Runner { get; }

    public string CreateDirectory(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    public async Task<string> GitAsync(string workingDirectory, params string[] arguments)
    {
        var result = await Runner.RunAsync(new GitInvocation(workingDirectory, arguments) { IsRead = false });
        if (!result.Success)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} failed ({result.ExitCode}): {result.StandardError}"
            );
        }

        return result.OutputText.TrimEnd('\n');
    }

    public async Task<string> InitRepositoryAsync(string name, params string[] initArguments)
    {
        var path = CreateDirectory(name);
        await GitAsync(path, ["init", "-q", .. initArguments]);
        return path;
    }

    public async Task<string> CommitFileAsync(
        string repository,
        string relativePath,
        string content,
        string message,
        params string[] commitArguments
    )
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content, new UTF8Encoding(false));
        await GitAsync(repository, "add", "--", relativePath);
        await GitAsync(repository, ["commit", "-q", "-m", message, .. commitArguments]);
        return await GitAsync(repository, "rev-parse", "HEAD");
    }

    // Off Windows git runs a hook, an alias target or a helper only when its execute bit is set, and a CRLF
    // shebang line names an interpreter that does not exist.
    public static void WriteExecutableScript(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // A junction needs no Developer Mode on Windows, unlike a directory symbolic link.
    internal static bool TryCreateDirectoryLink(string link, string target, out string error, bool symbolic = false)
    {
        link = Path.GetFullPath(link);
        target = Path.GetFullPath(target);
        error = "";
        if (symbolic || !OperatingSystem.IsWindows())
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error = exception.Message;
                return false;
            }
        }

        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        if (process is null)
        {
            error = "cmd.exe did not start.";
            return false;
        }
        var output = process.StandardOutput.ReadToEndAsync();
        var errorOutput = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000))
        {
            process.Kill(entireProcessTree: true);
            error = "mklink did not finish.";
            return false;
        }
        Task.WaitAll(output, errorOutput);
        if (process.ExitCode != 0)
        {
            error = $"mklink failed: {errorOutput.Result}";
            return false;
        }
        return true;
    }

    public void Dispose() => DeleteDirectory(Root);

    internal static void DeleteDirectory(string path) => DeleteDirectory(path, afterFailedAttempt: null);

    internal static void DeleteDirectory(string path, Action? afterFailedAttempt)
    {
        const int attempts = 5;
        for (var attempt = 1; Directory.Exists(path); attempt++)
        {
            try
            {
                // git writes object files read-only, and Directory.Delete refuses read-only files.
                ClearAttributes(Directory.GetFiles(path, "*", SearchOption.AllDirectories));
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < attempts)
            {
                // A gpg-agent or a scanner may still hold a file or a socket for a moment after its test ends.
                afterFailedAttempt?.Invoke();
                Thread.Sleep(100);
            }
        }
    }

    internal static void ClearAttributes(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        }
    }
}
