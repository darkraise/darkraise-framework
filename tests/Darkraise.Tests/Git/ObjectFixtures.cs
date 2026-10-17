using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

internal static class ObjectFixtures
{
    // One 200-line file rewritten once per revision with three random line edits, plus an annotated tag,
    // all in one pack.
    // Neighbouring versions differ by a few lines and distant ones by many, so a repack with a deep
    // --depth builds long delta chains instead of deltifying everything against the newest version.
    public static async Task<string> CreateEditedFileRepositoryAsync(
        GitTestEnvironment environment,
        string name,
        int revisions,
        int seed = 1
    )
    {
        var repository = await environment.InitRepositoryAsync(name);
        var random = new Random(seed);
        var lines = new string[200];
        for (var i = 0; i < lines.Length; i++)
            lines[i] = $"line {i}: {random.NextInt64():x16}";

        var script = new StringBuilder();
        for (var revision = 1; revision <= revisions; revision++)
        {
            for (var edit = 0; edit < 3; edit++)
                lines[random.Next(lines.Length)] = $"edit {revision}.{edit}: {random.NextInt64():x16}";
            var content = string.Join('\n', lines) + "\n";

            script.Append("commit refs/heads/main\n");
            script.Append(
                CultureInfo.InvariantCulture,
                $"committer Fixture <fixture@example.invalid> {1_700_000_000 + revision} +0000\n"
            );
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\nrevision {revision}\nEOF\n");
            script.Append("M 100644 inline big.txt\n");
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        }
        script.Append("tag v1\nfrom refs/heads/main\n");
        script.Append("tagger Fixture <fixture@example.invalid> 1700000000 +0000\n");
        script.Append("data <<EOF\nrelease one\nEOF\n");

        // fast-import explodes imports under fastimport.unpackLimit (100 objects) into loose objects; 0 keeps
        // every fixture in a single pack whatever its size.
        var import = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["-c", "fastimport.unpackLimit=0", "fast-import", "--quiet"])
            {
                IsRead = false,
                StandardInput = Encoding.UTF8.GetBytes(script.ToString()),
            }
        );
        Assert.True(import.Success, import.StandardError);
        await environment.GitAsync(repository, "reset", "-q", "--hard", "main");
        return repository;
    }

    public static string PackDirectory(string repository) => Path.Combine(repository, ".git", "objects", "pack");

    public static IReadOnlyList<string> IndexPaths(string repository) =>
        Directory.GetFiles(PackDirectory(repository), "*.idx").Order(StringComparer.Ordinal).ToArray();

    // The deepest "chain length = N" line that git verify-pack -v prints; 0 when the pack has no deltas.
    public static async Task<int> MaxChainLengthAsync(GitTestEnvironment environment, string repository, string indexPath)
    {
        var output = await environment.GitAsync(repository, "verify-pack", "-v", indexPath);
        var deepest = 0;
        foreach (var line in output.Split('\n'))
        {
            if (!line.StartsWith("chain length = ", StringComparison.Ordinal))
                continue;
            var colon = line.IndexOf(':');
            deepest = Math.Max(deepest, int.Parse(line["chain length = ".Length..colon], CultureInfo.InvariantCulture));
        }
        return deepest;
    }
}
