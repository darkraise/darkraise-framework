using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Config;

public static class GitConfig
{
    // git evaluates include.path and includeIf itself; included values keep the scope of the file that includes them.
    // The runner's own -c flags (core.quotepath, color.ui, ...) are part of every command's effective config, so they
    // appear as Command entries.
    public static async Task<GitConfigSnapshot> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["config", "--list", "-z", "--show-origin", "--show-scope"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return new GitConfigSnapshot(Parse(result.StandardOutput));
    }

    // Each record is "<scope>\0<origin>\0<key>[\n<value>]\0"; a key with no newline was written without "=".
    internal static IReadOnlyList<GitConfigEntry> Parse(ReadOnlySpan<byte> output)
    {
        var entries = new List<GitConfigEntry>();
        while (!output.IsEmpty)
        {
            var scope = ReadField(ref output);
            var origin = ReadField(ref output);
            var item = ReadField(ref output);
            var newline = item.IndexOf((byte)'\n');
            var key = Encoding.UTF8.GetString(newline < 0 ? item : item[..newline]);
            var value = newline < 0 ? "true" : Encoding.UTF8.GetString(item[(newline + 1)..]);
            entries.Add(
                new GitConfigEntry(
                    key,
                    value,
                    ParseScope(Encoding.UTF8.GetString(scope)),
                    origin.IsEmpty ? null : Encoding.UTF8.GetString(origin)
                )
            );
        }
        return entries;
    }

    private static ReadOnlySpan<byte> ReadField(ref ReadOnlySpan<byte> output)
    {
        var end = output.IndexOf((byte)0);
        if (end < 0)
            throw new FormatException("git config --list -z ended inside a record.");
        var field = output[..end];
        output = output[(end + 1)..];
        return field;
    }

    // A scope a later git adds reads as Command rather than failing the whole read.
    private static GitConfigScope ParseScope(string scope) =>
        scope switch
        {
            "system" => GitConfigScope.System,
            "global" => GitConfigScope.Global,
            "local" => GitConfigScope.Local,
            "worktree" => GitConfigScope.Worktree,
            _ => GitConfigScope.Command,
        };
}
