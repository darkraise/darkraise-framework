using Darkraise.Git.Log;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class HistoryWalkerTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static HistoryNode N(string sha, ulong date, params string[] parents) => new(sha, parents, date);

    private static string[] Order(IReadOnlyList<HistoryNode> starts, params HistoryNode[] others)
    {
        var nodes = starts.Concat(others).ToDictionary(node => node.Sha);
        return HistoryWalker.TopologicalOrder(starts, nodes).Select(node => node.Sha).ToArray();
    }

    [Fact]
    public void Starting_commits_come_newest_first_and_equal_dates_keep_their_order()
    {
        Assert.Equal(new[] { "b", "c", "a" }, Order([N("a", 5), N("b", 7), N("c", 7)]));
    }

    [Fact]
    public void A_merge_shows_its_last_parent_line_first()
    {
        var order = Order([N("m", 9, "p1", "p2")], N("p1", 5, "base"), N("p2", 6, "base"), N("base", 1));

        Assert.Equal(new[] { "m", "p2", "p1", "base" }, order);
    }

    [Fact]
    public void A_start_another_start_reaches_waits_for_its_children()
    {
        Assert.Equal(new[] { "x", "y" }, Order([N("x", 10, "y"), N("y", 20)]));
    }

    [Fact]
    public void A_parent_listed_twice_is_emitted_once()
    {
        Assert.Equal(new[] { "c", "p" }, Order([N("c", 2, "p", "p")], N("p", 1)));
    }

    public static TheoryData<int, bool, bool> UpdateOrderCases()
    {
        var data = new TheoryData<int, bool, bool>();
        foreach (var leaveOutABranch in new[] { false, true })
        {
            for (var seed = 1; seed <= 5; seed++)
                data.Add(seed, false, leaveOutABranch);
            data.Add(6, true, leaveOutABranch);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(UpdateOrderCases))]
    public void The_update_order_equals_TopologicalOrder(int seed, bool tipsShareADate, bool leaveOutABranch)
    {
        const int count = 2000;
        var random = new Random(seed);
        var parents = new string[count][];
        var dates = new ulong[count];
        var hasChild = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var list = new List<int>();
            if (i > 0 && random.Next(100) > 0)
                list.Add(random.Next(Math.Max(0, i - 30), i));
            if (list.Count == 1 && random.Next(100) < 15)
                list.Add(random.Next(0, i));
            foreach (var parent in list)
                hasChild[parent] = true;
            parents[i] = [.. list.Select(parent => $"c{parent}")];
            dates[i] = (ulong)random.Next(1000, 100000);
        }
        var tips = Enumerable.Range(0, count).Where(i => !hasChild[i]).OrderBy(_ => random.Next()).ToList();
        Assert.True(tips.Count > 2);
        if (tipsShareADate)
        {
            foreach (var tip in tips)
                dates[tip] = 5000;
        }
        var nodes = Enumerable.Range(0, count).Select(i => N($"c{i}", dates[i], parents[i])).ToArray();

        // The starts: every tip but a left-out one, a commit from the middle of the history, and a repeated tip.
        var startShas = tips.Skip(leaveOutABranch ? 1 : 0).Select(tip => $"c{tip}").ToList();
        startShas.Insert(1, $"c{count / 2}");
        startShas.Add(startShas[0]);

        var bySha = nodes.ToDictionary(node => node.Sha);
        var reached = new Dictionary<string, HistoryNode>();
        var pending = new Stack<string>(startShas);
        while (pending.Count > 0)
        {
            var sha = pending.Pop();
            if (!reached.TryAdd(sha, bySha[sha]))
                continue;
            foreach (var parent in bySha[sha].Parents)
                pending.Push(parent);
        }
        if (leaveOutABranch)
            Assert.True(reached.Count < count);
        var startNodes = startShas.Distinct().Select(sha => bySha[sha]).ToList();
        var expected = HistoryWalker.TopologicalOrder(startNodes, reached).Select(node => node.Sha).ToList();

        var byPosition = nodes.OrderBy(_ => random.Next()).ToArray();
        var position = byPosition.Select((node, i) => (node.Sha, i)).ToDictionary(pair => pair.Sha, pair => pair.i);
        var order = HistoryWalker.TopologicalOrder(
            startShas.Select(sha => position[sha]).ToList(),
            count,
            at => byPosition[at].Parents,
            sha => position.GetValueOrDefault(sha, -1),
            at => byPosition[at].Date
        );

        Assert.NotNull(order);
        Assert.Equal(expected, order.Select(at => byPosition[at].Sha));
    }

    [Fact]
    public async Task Starting_tags_peel_and_starting_trees_are_skipped()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "tag", "-a", "inner", "-m", "inner", first);
        await _environment.GitAsync(repository, "tag", "-a", "outer", "-m", "outer", "inner");
        var outer = await _environment.GitAsync(repository, "rev-parse", "outer");
        var tree = await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        using var session = database.OpenSession();

        var order = HistoryWalker.Walk(session, null, null, [tree, outer, second], default);

        Assert.Equal(new[] { second, first }, order.Select(node => node.Sha));
        Assert.All(order, node => Assert.NotNull(node.Info));
    }

    [Fact]
    public async Task A_missing_object_makes_the_managed_reader_unavailable()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        using var session = database.OpenSession();

        Assert.Throws<ManagedHistoryUnavailableException>(() =>
            HistoryWalker.Walk(session, null, null, [new string('a', 40)], default)
        );
    }

    [Fact]
    public async Task A_walk_given_a_commit_graph_and_a_shallow_set_is_rejected()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        var graph = CommitGraph.Load(database.Directories);
        Assert.NotNull(graph);
        using var session = database.OpenSession();

        var error = Assert.Throws<ArgumentException>(() => HistoryWalker.Walk(session, graph, [head], [head], default));

        Assert.Equal("graph", error.ParamName);
    }

    [Fact]
    public async Task The_shallow_file_lists_boundary_commits()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);
        var shallow = Path.Combine(repository, ".git", "shallow");

        Assert.Null(ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, new string('A', 40) + "\n" + new string('b', 40) + " trailing\n");
        Assert.Equal(new[] { new string('a', 40), new string('b', 40) }, ShallowFile.Read(layout)!.Order());
        await File.WriteAllTextAsync(shallow, "not a commit\n");
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        // git does not strip a byte-order mark, and its 1024-byte line buffer would split a longer line.
        await File.WriteAllBytesAsync(
            shallow,
            [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.ASCII.GetBytes(new string('a', 40) + "\n")]
        );
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, new string('a', 40) + new string(' ', 983) + "\n");
        Assert.Throws<InvalidDataException>(() => ShallowFile.Read(layout));
        await File.WriteAllTextAsync(shallow, "");
        Assert.Empty(ShallowFile.Read(layout)!);
    }

    [Fact]
    public async Task A_batch_mixing_nodes_with_and_without_parsed_commits_yields_every_commit_in_order()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var subjects = Enumerable.Range(1, 6).Select(i => $"commit {i}").ToArray();
        var head = "";
        foreach (var subject in subjects)
            head = await _environment.CommitFileAsync(repository, "a.txt", subject, subject);
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        List<HistoryNode> walked;
        using (var session = database.OpenSession())
            walked = HistoryWalker.Walk(session, null, null, [head], default);
        Assert.All(walked, node => Assert.NotNull(node.Info));
        var mixed = walked.Select((node, i) => i % 2 == 0 ? node : new HistoryNode(node.Sha, node.Parents, node.Date)).ToArray();
        Assert.Equal(3, mixed.Count(node => node.Info is null));
        var history = new ManagedHistory(database, mixed, Mailmap.Parse(""));

        var commits = new List<CommitInfo>();
        await foreach (var commit in history.ReadAsync(default))
            commits.Add(commit);

        Assert.Equal(walked.Select(node => node.Sha), commits.Select(commit => commit.Sha));
        Assert.Equal(subjects.Reverse(), commits.Select(commit => commit.Subject));
    }

    public void Dispose() => _environment.Dispose();
}
