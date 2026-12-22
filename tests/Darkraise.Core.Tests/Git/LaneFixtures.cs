namespace Darkraise.Tests.Git;

// Lane layout inputs in topological order (children before parents), with distinct 40-character hex IDs.
internal static class LaneFixtures
{
    // 300 tips of one commit each, all children of the first commit of a 700-commit main line.
    public static IReadOnlyList<(string Sha, IReadOnlyList<string> Parents)> ThreeHundredLanes()
    {
        var commits = new List<(string, IReadOnlyList<string>)>(1000);
        for (var i = 0; i < 300; i++)
            commits.Add((Id(1, 0, i), [Id(2, 0, 0)]));
        for (var i = 0; i < 700; i++)
            commits.Add((Id(2, 0, i), i < 699 ? [Id(2, 0, i + 1)] : []));
        return commits;
    }

    // Each commit's parents come later in the list, so the order is topological; about one commit in six is a merge
    // and one in two hundred is a root, so lanes open, cross and close throughout.
    public static IReadOnlyList<(string Sha, IReadOnlyList<string> Parents)> RandomDag(int seed, int commits)
    {
        var random = new Random(seed);
        var list = new List<(string, IReadOnlyList<string>)>(commits);
        for (var i = 0; i < commits; i++)
        {
            var last = commits - 1;
            if (i == last || random.Next(200) == 0)
            {
                list.Add((Id(3, seed, i), []));
                continue;
            }

            var count = random.Next(100) switch
            {
                < 2 => 3,
                < 17 => 2,
                _ => 1,
            };
            var parents = new List<int>(count) { random.Next(10) < 8 ? i + 1 : Math.Min(last, i + 1 + random.Next(20)) };
            while (parents.Count < count)
            {
                var parent = Math.Min(last, i + 1 + random.Next(40));
                if (parents.Contains(parent))
                    break;
                parents.Add(parent);
            }
            list.Add((Id(3, seed, i), parents.Select(parent => Id(3, seed, parent)).ToArray()));
        }
        return list;
    }

    private static string Id(int kind, int seed, int index) => $"{kind:x2}{seed:x6}{index:x32}";
}
