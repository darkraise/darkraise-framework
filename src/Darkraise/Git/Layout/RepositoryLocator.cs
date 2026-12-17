using Darkraise.Git.Execution;

namespace Darkraise.Git.Layout;

public static class RepositoryLocator
{
    public static async Task<RepositoryOpenResult> OpenAsync(
        GitRunner runner,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(path);

        if (!Directory.Exists(path))
            return new RepositoryOpenResult(null, RepositoryOpenError.NotFound, $"Directory not found: {path}");

        // The open is on the first screen's path, so its three reads run together instead of one after another;
        // the results are still judged in the order the reads used to run.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var probeRun = runner.RunAsync(
            new GitInvocation(
                path,
                [
                    "rev-parse",
                    "--path-format=absolute",
                    "--absolute-git-dir",
                    "--git-common-dir",
                    "--is-bare-repository",
                    "--show-object-format",
                    "--show-superproject-working-tree",
                ]
            ),
            linked.Token
        );
        var topRun = runner.RunAsync(new GitInvocation(path, ["rev-parse", "--show-toplevel"]), linked.Token);
        // extensions.refStorage is git's own record of the backend; a directory named reftable is not proof.
        var refFormatRun = runner.RunAsync(
            new GitInvocation(path, ["config", "--local", "--get", "extensions.refStorage"]),
            linked.Token
        );
        Task<GitRunResult>[] runs = [probeRun, topRun, refFormatRun];
        try
        {
            return await JudgeAsync(probeRun, topRun, refFormatRun).ConfigureAwait(false);
        }
        finally
        {
            // An early return leaves the other reads running: stop them and wait, so none outlives the open.
            if (!runs.All(run => run.IsCompleted))
                await linked.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(runs).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A read whose result was not needed may fail or be cancelled; the judged outcome stands.
            }
        }
    }

    private static async Task<RepositoryOpenResult> JudgeAsync(
        Task<GitRunResult> probeRun,
        Task<GitRunResult> topRun,
        Task<GitRunResult> refFormatRun
    )
    {
        var probe = await probeRun.ConfigureAwait(false);
        if (!probe.Success)
            return Failure(probe);

        var lines = probe.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 4)
        {
            return new RepositoryOpenResult(
                null,
                RepositoryOpenError.GitFailed,
                $"Unexpected rev-parse output: {probe.OutputText}"
            );
        }

        var gitDir = NormalizePath(lines[0]);
        var commonDir = NormalizePath(lines[1]);
        var isBare = lines[2] == "true";
        var objectFormat = lines[3] == "sha256" ? ObjectFormat.Sha256 : ObjectFormat.Sha1;
        var isSubmodule = lines.Length > 4;

        // A bare repository has no work tree, so its --show-toplevel read fails and its result is not used.
        var top = await topRun.ConfigureAwait(false);
        string? workTree = null;
        if (!isBare)
        {
            if (!top.Success)
                return Failure(top);
            workTree = NormalizePath(top.OutputText.Trim());
        }

        var refFormat = await refFormatRun.ConfigureAwait(false);
        if (refFormat.ExitCode is not (0 or 1))
            return Failure(refFormat);
        var refStorage = refFormat.Success && refFormat.OutputText.Trim() == "reftable" ? RefStorage.Reftable : RefStorage.Files;
        var isLinkedWorktree = !string.Equals(gitDir, commonDir, StringComparison.OrdinalIgnoreCase);

        var layout = new RepositoryLayout(
            workTree,
            gitDir,
            commonDir,
            isBare,
            isLinkedWorktree,
            isSubmodule,
            objectFormat,
            refStorage
        );
        return new RepositoryOpenResult(layout, RepositoryOpenError.None, null);
    }

    internal static RepositoryOpenError Classify(string standardError)
    {
        if (standardError.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase))
            return RepositoryOpenError.DubiousOwnership;
        if (standardError.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
            return RepositoryOpenError.NotARepository;
        return RepositoryOpenError.GitFailed;
    }

    private static RepositoryOpenResult Failure(GitRunResult result) =>
        new(null, Classify(result.StandardError), result.StandardError.Trim());

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
