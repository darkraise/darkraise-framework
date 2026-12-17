using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Answers which work-tree paths a watcher may drop. check-ignore already reports a directory that holds a tracked file,
// at any depth, as not ignored, so "ignored" here also means "holds no tracked file".
public static class GitIgnoreCheck
{
    private const int FieldsPerRecord = 4;
    private const int PatternField = 2;

    public static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> Create(
        GitRunner runner,
        RepositoryLayout layout
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var workTree =
            layout.WorkTree
            ?? throw new ArgumentException("An ignore check needs a repository with a work tree.", nameof(layout));
        return (paths, cancellationToken) => CheckAsync(runner, workTree, paths, cancellationToken);
    }

    private static async Task<IReadOnlyList<bool>> CheckAsync(
        GitRunner runner,
        string workTree,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
            return [];

        var input = new StringBuilder();
        foreach (var path in paths)
            input.Append(path).Append('\0');
        var process = runner.Start(
            new GitInvocation(workTree, ["check-ignore", "-z", "--stdin", "--verbose", "--non-matching"])
            {
                StandardInput = Encoding.UTF8.GetBytes(input.ToString()),
            },
            cancellationToken
        );
        await using (process.ConfigureAwait(false))
        {
            using var output = new MemoryStream();
            await process.StandardOutput.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            var result = await process.Completion.ConfigureAwait(false);
            // Exit 1 with --non-matching means that nothing was ignored.
            if (result.ExitCode is not (0 or 1))
                throw new GitCommandException(result);
            return Parse(output.GetBuffer().AsSpan(0, (int)output.Length), paths.Count);
        }
    }

    // Records come back in input order, one per path: <source>\0<line>\0<pattern>\0<path>\0. A path no pattern matches
    // has three empty fields; a pattern starting with '!' re-includes the path.
    private static bool[] Parse(ReadOnlySpan<byte> output, int count)
    {
        var verdicts = new bool[count];
        var field = 0;
        while (!output.IsEmpty && field < count * FieldsPerRecord)
        {
            var end = output.IndexOf((byte)0);
            if (end < 0)
                break;
            if (field % FieldsPerRecord == PatternField)
                verdicts[field / FieldsPerRecord] = end > 0 && output[0] != (byte)'!';
            output = output[(end + 1)..];
            field++;
        }
        if (field != count * FieldsPerRecord)
            throw new FormatException($"git check-ignore returned {field} fields for {count} paths.");
        return verdicts;
    }
}
