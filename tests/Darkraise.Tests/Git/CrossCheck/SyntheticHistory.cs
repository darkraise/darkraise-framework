using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git.CrossCheck;

internal static class SyntheticHistory
{
    private static readonly string[] Zones = ["+0000", "-0000", "-0500", "+0530", "+0700", "+1400", "-1200"];

    private static readonly string[] Subjects =
    [
        "c{0}",
        "\n\nsubject {0} after blank lines\nwrapped second line  \n\nbody text",
        "line one {0}\r\nline two\r\n\r\nbody",
        "  indented {0}\t \nnext\n",
        "Thêm tiếng Việt {0} ✓",
    ];

    public static async Task ImportAsync(GitTestEnvironment environment, string repository, byte[] script)
    {
        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"]) { IsRead = false, StandardInput = script }
        );
        Assert.True(result.Success, result.StandardError);
    }

    // The F0 benchmark's shape: one main line with a two-parent merge every 50 commits.
    public static byte[] MainLineScript(int commits)
    {
        var script = new StringBuilder();
        for (var i = 1; i <= commits; i++)
        {
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/main\nmark :{i}\n");
            script.Append(CultureInfo.InvariantCulture, $"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\ncommit {i}\nEOF\n");
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            if (i > 2 && i % 50 == 0)
                script.Append(CultureInfo.InvariantCulture, $"merge :{i - 2}\n");
            script.Append('\n');
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    // Each commit is written to a scratch ref with explicit parents, so any DAG shape is possible: about a
    // third of the dates collide within a few seconds, a tenth run backwards (clock skew), 4% of commits are
    // extra roots, and merges have up to four parents. Branches, remote refs and tags land on random commits.
    public static byte[] RandomDagScript(int seed, int commits)
    {
        var random = new Random(seed);
        var script = new StringBuilder();
        for (var i = 1; i <= commits; i++)
        {
            script.Append("reset refs/heads/scratch\n");
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/scratch\nmark :{i}\n");
            var mode = random.NextDouble();
            var time =
                mode < 0.3 ? 1_700_000_000 + random.Next(0, 4)
                : mode < 0.4 ? 1_700_000_000 - random.Next(0, 1000)
                : 1_700_000_000 + i * 10 + random.Next(0, 31);
            var zone = Zones[random.Next(Zones.Length)];
            script.Append(
                CultureInfo.InvariantCulture,
                $"author Author {i % 7} <author{i % 5}@example.invalid> {time - random.Next(0, 5000)} {zone}\n"
            );
            script.Append(
                CultureInfo.InvariantCulture,
                $"committer Committer {i % 3} <committer@example.invalid> {time} {zone}\n"
            );
            var message = string.Format(CultureInfo.InvariantCulture, Subjects[random.Next(Subjects.Length)], i);
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(message)}\n{message}\n");

            if (i > 1 && random.NextDouble() > 0.04)
            {
                var parentCount = random.NextDouble() switch
                {
                    < 0.70 => 1,
                    < 0.92 => 2,
                    < 0.98 => 3,
                    _ => 4,
                };
                var parents = new List<int>();
                int[] reach = [1, 2, 5, 20, i];
                for (var p = 0; p < parentCount; p++)
                {
                    var low = Math.Max(1, i - reach[random.Next(reach.Length)]);
                    var parent = random.Next(low, i);
                    if (!parents.Contains(parent))
                        parents.Add(parent);
                }
                script.Append(CultureInfo.InvariantCulture, $"from :{parents[0]}\n");
                foreach (var parent in parents.Skip(1))
                    script.Append(CultureInfo.InvariantCulture, $"merge :{parent}\n");
            }
            script.Append('\n');
        }

        string[] kinds = ["refs/heads/", "refs/remotes/origin/", "refs/tags/", "refs/heads/feature/"];
        var refCount = random.Next(2, 13);
        for (var j = 0; j < refCount; j++)
            script.Append(
                CultureInfo.InvariantCulture,
                $"reset {kinds[random.Next(kinds.Length)]}r{j}\nfrom :{random.Next(1, commits + 1)}\n\n"
            );
        script.Append(CultureInfo.InvariantCulture, $"reset refs/heads/main\nfrom :{random.Next(1, commits + 1)}\n\n");
        var tagCount = random.Next(1, 4);
        for (var j = 0; j < tagCount; j++)
        {
            script.Append(CultureInfo.InvariantCulture, $"tag a{j}\nfrom :{random.Next(1, commits + 1)}\n");
            script.Append("tagger Tagger <tagger@example.invalid> 1700000000 +0000\ndata 3\nhi\n\n");
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    // A random DAG plus the start objects git must skip or peel: a tag of a tag, a tag of a tree, and on odd
    // seeds a detached HEAD.
    public static async Task<string> CreateRandomDagAsync(GitTestEnvironment environment, string name, int seed, int commits)
    {
        var repository = await environment.InitRepositoryAsync(name);
        await ImportAsync(environment, repository, RandomDagScript(seed, commits));
        await environment.GitAsync(repository, "update-ref", "-d", "refs/heads/scratch");
        await environment.GitAsync(repository, "tag", "-a", "nested", "-m", "nested", "a0");
        await environment.GitAsync(repository, "tag", "tree-tag", "main^{tree}");
        if (seed % 2 == 1)
        {
            var all = (await environment.GitAsync(repository, "rev-list", "--all")).Split('\n');
            await environment.GitAsync(repository, "update-ref", "--no-deref", "HEAD", all[seed % all.Length]);
        }
        return repository;
    }
}
