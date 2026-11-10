using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Archiving;

public static class GitArchive
{
    // What "git archive --list" prints on git 2.43.1+; tar.gz and tgz are compressed by git itself.
    internal static readonly string[] Formats = ["zip", "tar", "tar.gz", "tgz"];

    // Writes the revision's tree to outputPath (relative paths resolve against layout.CommandDirectory), replacing an
    // existing file only on success. git creates and truncates its -o file before it checks the revision, so it
    // writes to a temporary file beside outputPath that is moved over it on success and deleted on failure. Runs as
    // a read: the repository itself is not changed.
    public static async Task<GitOperationResult> CreateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        string outputPath,
        string format,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        ArgumentNullException.ThrowIfNull(format);
        if (!Formats.Contains(format))
            throw new ArgumentException($"'{format}' is not one of {string.Join(", ", Formats)}.", nameof(format));

        var output = Path.GetFullPath(outputPath, layout.CommandDirectory);
        var temporary = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.{Guid.NewGuid():N}.tmp");
        var moved = false;
        try
        {
            var run = await runner
                .RunAsync(
                    new GitInvocation(
                        layout.CommandDirectory,
                        ["archive", "--format=" + format, "-o", temporary, "--end-of-options", revision]
                    ),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (run.Success)
            {
                try
                {
                    File.Move(temporary, output, overwrite: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    var message = $"The archive could not be written to '{output}': {exception.Message}";
                    return new GitOperationResult(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown);
                }
                moved = true;
            }
            return GitOperationResult.From(run);
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Still held by something else; the result already says what went wrong.
                }
            }
        }
    }
}
