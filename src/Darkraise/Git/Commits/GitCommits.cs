using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Commits;

public sealed record CommitRequest(string Message)
{
    public bool Amend { get; init; }

    public bool AllowEmpty { get; init; }

    // true signs (-S), false never signs (--no-gpg-sign), null follows commit.gpgsign.
    public bool? Sign { get; init; }

    public bool NoVerify { get; init; }
}

public static class GitCommits
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // The message goes through stdin (-F -), so it may hold any number of lines. With -F, git's default cleanup
    // keeps lines starting with '#'; the prepare-commit-msg and commit-msg hooks still run unless NoVerify.
    public static async Task<GitOperationResult> CreateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Message);

        var arguments = new List<string> { "commit", "-F", "-" };
        if (request.Amend)
            arguments.Add("--amend");
        if (request.AllowEmpty)
            arguments.Add("--allow-empty");
        if (request.Sign is { } sign)
            arguments.Add(sign ? "-S" : "--no-gpg-sign");
        if (request.NoVerify)
            arguments.Add("--no-verify");

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments)
                {
                    IsRead = false,
                    StandardInput = EncodeMessage(request.Message),
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // The file commit.template names (a relative path is taken from the work tree), or null when unset or missing.
    public static async Task<string?> ReadTemplateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["config", "--type=path", "--get", "commit.template"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return null;
        if (!result.Success)
            throw new GitCommandException(result);

        var path = Path.Combine(layout.CommandDirectory, result.OutputText.Trim());
        if (!File.Exists(path))
            return null;
        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    // HEAD's full message, to prefill an amend; null on an unborn branch.
    public static async Task<string?> ReadHeadMessageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.ExitCode == 1)
            return null;
        if (!head.Success)
            throw new GitCommandException(head);

        var message = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["show", "-s", "--no-show-signature", "--format=%B", head.OutputText.Trim()]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!message.Success)
            throw new GitCommandException(message);
        return message.OutputText.TrimEnd('\n');
    }

    // A Windows text box gives CRLF; under commit.cleanup=verbatim git would keep every CR.
    internal static byte[] EncodeMessage(string message) =>
        Utf8NoBom.GetBytes(message.Replace("\r\n", "\n", StringComparison.Ordinal));
}
