using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// Thrown before the first commit is produced when the managed reader cannot reproduce git for this
// repository or query; GitHistory then reads the history through git instead.
internal sealed class ManagedHistoryUnavailableException(string message) : Exception(message);

internal sealed class HistoryNode(string sha, string[] parents, ulong date)
{
    public string Sha { get; } = sha;

    public string[] Parents { get; } = parents;

    // The committer timestamp git sorts the starting commits by.
    public ulong Date { get; } = date;

    // Set when the walk already parsed the commit object (no commit-graph entry), so it is not read twice.
    public CommitInfo? Info { get; init; }

    internal int Indegree { get; set; }
}

internal static class HistoryWalker
{
    internal const int MaxTagDepth = 1000;

    // Every commit reachable from the starting objects, in git log --topo-order's order.
    public static List<HistoryNode> Walk(
        ObjectReadSession session,
        CommitGraph? graph,
        HashSet<string>? shallow,
        IReadOnlyList<string> startObjects,
        CancellationToken cancellationToken,
        IdentityPool? pool = null
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(startObjects);
        // git ignores the commit-graph in a shallow repository: the graph would still hold the cut parents.
        if (graph is not null && shallow is not null)
            throw new ArgumentException("A walk takes a commit-graph or a shallow set, not both.", nameof(graph));

        var loader = new NodeLoader(session, graph, shallow, pool);
        var starts = new List<HistoryNode>();
        var seen = new HashSet<HistoryNode>(ReferenceEqualityComparer.Instance);
        foreach (var sha in startObjects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = loader.Peel(sha);
            if (start is not null && seen.Add(start))
                starts.Add(start);
        }

        var pending = new Stack<HistoryNode>(starts);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            foreach (var parent in node.Parents)
            {
                if (loader.Nodes.ContainsKey(parent))
                    continue;
                pending.Push(loader.Load(parent));
                if ((loader.Nodes.Count & 1023) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return TopologicalOrder(starts, loader.Nodes, cancellationToken);
    }

    // git's sort_in_topological_order in REV_SORT_IN_GRAPH_ORDER over the whole reachable set. The starting
    // commits are first sorted by date with a stable sort (prepare_revision_walk); those no other commit
    // reaches become the initial LIFO stack, the first one on top; a parent is pushed when its last child
    // has been emitted, parents in their recorded order. git's incremental walk over a commit-graph emits
    // the same order, because it pushes the same parents at the same moments.
    internal static List<HistoryNode> TopologicalOrder(
        IReadOnlyList<HistoryNode> starts,
        IReadOnlyDictionary<string, HistoryNode> nodes,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var node in nodes.Values)
            node.Indegree = 1;
        foreach (var node in nodes.Values)
        {
            foreach (var parent in node.Parents)
            {
                if (nodes.TryGetValue(parent, out var target) && target.Indegree > 0)
                    target.Indegree++;
            }
        }

        var stack = starts.OrderByDescending(node => node.Date).Where(node => node.Indegree == 1).ToList();
        stack.Reverse();

        var order = new List<HistoryNode>(nodes.Count);
        while (stack.Count > 0)
        {
            if ((order.Count & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var node = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            foreach (var parent in node.Parents)
            {
                if (!nodes.TryGetValue(parent, out var target) || target.Indegree == 0)
                    continue;
                if (--target.Indegree == 1)
                    stack.Add(target);
            }
            node.Indegree = 0;
            order.Add(node);
        }
        return order;
    }

    // TopologicalOrder for commits held by position, as an update holds them: the positions the starts reach, in the
    // order TopologicalOrder gives those commits from the same starts. Null when a reached parent has no position.
    internal static int[]? TopologicalOrder(
        IReadOnlyList<int> starts,
        int count,
        Func<int, IReadOnlyList<string>> parentsOf,
        Func<string, int> positionOf,
        Func<int, ulong> dateOf,
        CancellationToken cancellationToken = default
    )
    {
        // indegree is 0 for a position outside the set. links[entry[p]] is p's parent count, followed by its parents'
        // positions in recorded order, so each parent is looked up once.
        var indegree = new int[count];
        var entry = new int[count];
        var links = new int[2 * count + count / 4 + 16];
        var used = 0;
        var kept = 0;
        var seeds = new List<int>();
        var pending = new Stack<int>();
        foreach (var start in starts)
        {
            if (indegree[start] != 0)
                continue;
            indegree[start] = 1;
            kept++;
            seeds.Add(start);
            pending.Push(start);
        }
        while (pending.Count > 0)
        {
            var position = pending.Pop();
            var parents = parentsOf(position);
            if (used + parents.Count + 1 > links.Length)
                Array.Resize(ref links, Math.Max(links.Length + links.Length / 2, used + parents.Count + 1));
            entry[position] = used;
            links[used++] = parents.Count;
            for (var i = 0; i < parents.Count; i++)
            {
                var parent = positionOf(parents[i]);
                if (parent < 0)
                    return null;
                links[used++] = parent;
                if (indegree[parent] != 0)
                    continue;
                indegree[parent] = 1;
                kept++;
                pending.Push(parent);
            }
            if ((kept & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
        }

        for (var position = 0; position < count; position++)
        {
            if (indegree[position] == 0)
                continue;
            var at = entry[position];
            for (var i = 1; i <= links[at]; i++)
                indegree[links[at + i]]++;
        }

        var stack = seeds.OrderByDescending(dateOf).Where(position => indegree[position] == 1).ToList();
        stack.Reverse();

        var order = new int[kept];
        var emitted = 0;
        while (stack.Count > 0)
        {
            if ((emitted & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var position = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            var at = entry[position];
            for (var i = 1; i <= links[at]; i++)
            {
                var parent = links[at + i];
                if (indegree[parent] == 0)
                    continue;
                if (--indegree[parent] == 1)
                    stack.Add(parent);
            }
            indegree[position] = 0;
            order[emitted++] = position;
        }
        return emitted == order.Length ? order : order[..emitted];
    }

    internal static string TagTarget(string sha, ReadOnlySpan<byte> content)
    {
        if (
            content.Length <= 7 + ObjectId.HexLength
            || !content.StartsWith("object "u8)
            || content[7 + ObjectId.HexLength] != (byte)'\n'
        )
            throw new InvalidDataException($"Tag {sha} has no object line.");
        var target = System.Text.Encoding.ASCII.GetString(content.Slice(7, ObjectId.HexLength));
        if (!target.All(char.IsAsciiHexDigit))
            throw new InvalidDataException($"Tag {sha} has a malformed object line.");
        return target.ToLowerInvariant();
    }

    // Every reference to a commit shares one SHA string: a parent takes the string its node has or will have.
    private sealed class NodeLoader(ObjectReadSession session, CommitGraph? graph, HashSet<string>? shallow, IdentityPool? pool)
    {
        private readonly List<int> _parentPositions = [];
        private readonly Dictionary<string, string> _shas = new(StringComparer.Ordinal);
        private readonly string?[] _byPosition = new string?[graph?.Count ?? 0];

        private string Shared(string sha)
        {
            ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_shas, sha, out _);
            return slot ??= sha;
        }

        private string Shared(int position) => _byPosition[position] ??= Shared(graph!.Sha(position));

        public Dictionary<string, HistoryNode> Nodes { get; } = new(StringComparer.Ordinal);

        // A starting object: tags peel to what they point at, and git skips a start that is not a commit.
        public HistoryNode? Peel(string sha)
        {
            for (var depth = 0; depth < MaxTagDepth; depth++)
            {
                if (Nodes.TryGetValue(sha, out var known))
                    return known;
                if (graph is not null && graph.TryFind(ObjectId.Parse(sha), out var position))
                    return FromGraph(sha, position);

                var obj = Read(sha);
                switch (obj.Type)
                {
                    case GitObjectType.Commit:
                        return FromObject(sha, obj);
                    case GitObjectType.Tag:
                        sha = TagTarget(sha, obj.Content.Span);
                        break;
                    default:
                        return null;
                }
            }
            throw new InvalidDataException($"Tag chain from {sha} is deeper than {MaxTagDepth}.");
        }

        public HistoryNode Load(string sha)
        {
            if (graph is not null && graph.TryFind(ObjectId.Parse(sha), out var position))
                return FromGraph(sha, position);

            var obj = Read(sha);
            if (obj.Type != GitObjectType.Commit)
                throw new InvalidDataException($"Parent {sha} is a {obj.Type}, not a commit.");
            return FromObject(sha, obj);
        }

        private HistoryNode FromGraph(string sha, int position)
        {
            sha = _byPosition[position] ??= Shared(sha);
            graph!.GetParents(position, _parentPositions);
            var parents = new string[_parentPositions.Count];
            for (var i = 0; i < parents.Length; i++)
                parents[i] = Shared(_parentPositions[i]);

            var node = new HistoryNode(sha, parents, graph.CommitDate(position));
            Nodes.Add(sha, node);
            return node;
        }

        private HistoryNode FromObject(string sha, GitObject obj)
        {
            sha = Shared(sha);
            var content = obj.Content.Span;
            var header = CommitObjectParser.ParseHeader(sha, content);
            var parsed = CommitObjectParser.Parse(sha, content, header, pool);
            // A shallow clone's boundary commits are read as roots, exactly as git's shallow graft does.
            var parents = shallow is not null && shallow.Contains(sha) ? [] : Array.ConvertAll(header.Parents, Shared);
            var node = new HistoryNode(sha, parents, header.CommitDate)
            {
                Info = new CommitInfo(
                    sha,
                    parents,
                    parsed.Author,
                    parsed.Committer,
                    CommitObjectParser.ExtractSubject(parsed.Message, pool),
                    CommitObjectParser.HasBody(parsed.Message)
                ),
            };
            Nodes.Add(sha, node);
            return node;
        }

        private GitObject Read(string sha)
        {
            if (!session.TryRead(sha, out var obj))
                throw new ManagedHistoryUnavailableException($"Object {sha} is not in the object store.");
            return obj;
        }
    }
}

// The commits an update reads from the store: reachable from new starting objects and not held by the state. The walk
// stops at every commit the state holds, whose SHA instance a parent then shares, and parses every other commit once.
internal sealed class DeltaReader(
    ObjectReadSession session,
    HistoryState state,
    HashSet<string>? shallow,
    Mailmap mailmap,
    IdentityPool pool
)
{
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _shas = new(StringComparer.Ordinal);

    public List<CommitInfo> Commits { get; } = [];

    public int ObjectsRead { get; private set; }

    public int IndexOf(string sha) => _index.TryGetValue(sha, out var position) ? position : -1;

    // The commit a new starting object resolves to, as the full walk peels it; null for a tree or a blob.
    public string? Peel(string id, CancellationToken cancellationToken)
    {
        for (var depth = 0; depth < HistoryWalker.MaxTagDepth; depth++)
        {
            if (Known(id) is { } known)
                return known;
            if (_index.TryGetValue(id, out var position))
                return Commits[position].Sha;
            var obj = Read(id);
            switch (obj.Type)
            {
                case GitObjectType.Commit:
                    return Load(id, obj, cancellationToken);
                case GitObjectType.Tag:
                    id = HistoryWalker.TagTarget(id, obj.Content.Span);
                    break;
                default:
                    return null;
            }
        }
        throw new InvalidDataException($"Tag chain from {id} is deeper than {HistoryWalker.MaxTagDepth}.");
    }

    private string Load(string sha, GitObject first, CancellationToken cancellationToken)
    {
        sha = Shared(sha);
        var pending = new Stack<(string Sha, GitObject? Object)>();
        pending.Push((sha, first));
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (next, obj) = pending.Pop();
            if (_index.ContainsKey(next))
                continue;
            obj ??= Read(next);
            if (obj.Type != GitObjectType.Commit)
                throw new InvalidDataException($"Parent {next} is a {obj.Type}, not a commit.");
            var content = obj.Content.Span;
            var header = CommitObjectParser.ParseHeader(next, content);
            var parsed = CommitObjectParser.Parse(next, content, header, pool);
            // A shallow clone's boundary commits are read as roots, exactly as git's shallow graft does.
            var parents =
                shallow is not null && shallow.Contains(next)
                    ? []
                    : Array.ConvertAll(header.Parents, parent => Known(parent) ?? Shared(parent));
            var author = Mapped(parsed.Author, null);
            var committer = Mapped(parsed.Committer, author);
            _index.Add(next, Commits.Count);
            Commits.Add(
                new CommitInfo(
                    next,
                    parents,
                    author,
                    committer,
                    CommitObjectParser.ExtractSubject(parsed.Message, pool),
                    CommitObjectParser.HasBody(parsed.Message)
                )
            );
            foreach (var parent in parents)
            {
                if (Known(parent) is null && !_index.ContainsKey(parent))
                    pending.Push((parent, null));
            }
        }
        return sha;
    }

    private string? Known(string sha)
    {
        var position = state.IndexOf(sha);
        return position < 0 ? null : state.Commits[position].Sha;
    }

    private string Shared(string sha)
    {
        ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_shas, sha, out _);
        return slot ??= sha;
    }

    // A mailmap replacement goes through the pool, as the managed reader's batches do.
    private GitSignature Mapped(GitSignature signature, GitSignature? author)
    {
        var mapped = mailmap.Apply(signature);
        return ReferenceEquals(mapped, signature) ? signature : pool.Signature(mapped.Name, mapped.Email, mapped.When, author);
    }

    private GitObject Read(string sha)
    {
        ObjectsRead++;
        if (!session.TryRead(sha, out var obj))
            throw new InvalidDataException($"Object {sha} is not in the object store.");
        return obj;
    }
}
