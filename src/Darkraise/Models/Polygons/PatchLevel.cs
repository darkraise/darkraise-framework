namespace Darkraise.Models.Polygons;

/// <summary>
/// The faces of a mesh, or of the part of it that is refined further, at one level of <see cref="PatchSurface"/>. Only the
/// first face round a point is kept: the order in which the others follow comes from walking on from it.
/// </summary>
internal sealed class PatchLevel
{
    /// <summary>For each face its first corner, and at the end the number of corners.</summary>
    public required int[] First { get; init; }

    /// <summary>The point of each corner.</summary>
    public required int[] Points { get; init; }

    /// <summary>The edge from each corner to the next.</summary>
    public required int[] Edges { get; init; }

    /// <summary>The points of each edge, in the order in which the first face with that edge goes along it.</summary>
    public required (int A, int B)[] Ends { get; init; }

    /// <summary>The first two faces of each edge; -1 where there is none here.</summary>
    public required (int A, int B)[] Beside { get; init; }

    public required bool[] IsBorder { get; init; }

    /// <summary>The first face at each point.</summary>
    public required int[] FaceAt { get; init; }

    /// <summary>For a border point its two border edges, first the one its face leaves by.</summary>
    public required (int A, int B)[] Rim { get; init; }

    public required PointKind[] Kinds { get; init; }

    /// <summary>How many faces lie at each point.</summary>
    public required int[] FacesAt { get; init; }

    /// <summary>Points whose faces are no plain patch on this level.</summary>
    public required bool[] IsOdd { get; init; }

    /// <summary>Those of them that are odd on every level, not only for a face beside them that is no square.</summary>
    public required bool[] StaysOdd { get; init; }

    /// <summary>For each face, the first of its children on the next level; -1 for one that has none.</summary>
    public int[] Children { get; private set; } = [];

    public int Size(int face) => First[face + 1] - First[face];

    /// <summary>The number of a corner within its face.</summary>
    public int CornerOf(int face, int point) => Array.IndexOf(Points, point, First[face], Size(face)) - First[face];

    /// <summary>The number of an edge within its face, which is that of the corner it leaves.</summary>
    public int EdgeOf(int face, int edge) => Array.IndexOf(Edges, edge, First[face], Size(face)) - First[face];

    public int PointAt(int face, int corner) => Points[First[face] + (corner % Size(face))];

    public int Across(int edge, int face) => Beside[edge].A == face ? Beside[edge].B : Beside[edge].A;

    public int Other(int edge, int point) => Ends[edge].A == point ? Ends[edge].B : Ends[edge].A;

    /// <summary>Whether the faces at a point make another pattern than those of a square grid would.</summary>
    public bool IsIrregular(int point) =>
        FacesAt[point]
        != Kinds[point] switch
        {
            PointKind.Inside => 4,
            PointKind.Border => 2,
            _ => 1,
        };

    /// <summary>A mesh as it stands.</summary>
    /// <param name="graph">Its faces.</param>
    /// <param name="kinds">What becomes of each point.</param>
    /// <param name="odd">The points where faces of some UV layer hang together beside a border of it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static PatchLevel Of(FaceGraph graph, PointKind[] kinds, bool[] odd, CancellationToken cancellationToken)
    {
        int edges = graph.EdgeEnds.Count;
        int[] first = new int[graph.Sizes.Length + 1];
        var ends = new (int A, int B)[edges];
        var beside = new (int A, int B)[edges];
        Array.Fill(beside, (-1, -1));
        int[] faceAt = new int[graph.PointCount];
        Array.Fill(faceAt, -1);
        int[] facesAt = new int[graph.PointCount];
        var rim = new (int A, int B)[graph.PointCount];
        Array.Fill(rim, (-1, -1));
        bool[] stays = [.. odd];
        for (int face = 0; face < graph.Sizes.Length; face++)
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = graph.Sizes[face];
            first[face + 1] = first[face] + size;
            for (int i = 0; i < size; i++)
            {
                int point = graph.Corners[first[face] + i];
                int next = graph.Corners[first[face] + ((i + 1) % size)];
                int edge = graph.Edge[first[face] + i];
                if (beside[edge].A < 0)
                    (beside[edge].A, ends[edge]) = (face, (point, next));
                else if (beside[edge].B < 0)
                    beside[edge].B = face;
                if (faceAt[point] < 0)
                    faceAt[point] = face;
                facesAt[point]++;
                if (graph.IsTorn(edge))
                {
                    rim[point] = Among(rim[point], edge);
                    rim[next] = Among(rim[next], edge);
                }
                else if (graph.IsBorder(edge))
                    (rim[point].A, rim[next].B) = (edge, edge);
            }
        }

        var level = new PatchLevel
        {
            First = first,
            Points = graph.Corners,
            Edges = graph.Edge,
            Ends = ends,
            Beside = beside,
            IsBorder = [.. Enumerable.Range(0, edges).Select(graph.IsBorder)],
            FaceAt = faceAt,
            Rim = rim,
            Kinds = kinds,
            FacesAt = facesAt,
            IsOdd = new bool[stays.Length],
            StaysOdd = stays,
        };
        for (int point = 0; point < stays.Length; point++)
            level.IsOdd[point] = stays[point] |= facesAt[point] > 0 && level.IsIrregular(point);
        for (int face = 0; face < graph.Sizes.Length; face++)
        {
            for (int corner = first[face]; corner < first[face + 1]; corner++)
                level.IsOdd[graph.Corners[corner]] |= graph.Sizes[face] != 4;
        }

        return level;

        static (int A, int B) Among((int A, int B) two, int edge) =>
            two.A < 0 ? (edge, -1)
            : two.B < 0 && two.A != edge ? (two.A, edge)
            : two;
    }

    /// <summary>
    /// The next level of the faces with an odd point and of all that touch them, which is what the patches of the former
    /// rest on. Its points are those of these faces, then one for each of their edges, then one for each face.
    /// </summary>
    /// <param name="cancellationToken">Stops the work.</param>
    public Refined Refine(CancellationToken cancellationToken)
    {
        bool[] touched = new bool[FaceAt.Length];
        int faces = First.Length - 1;
        for (int face = 0; face < faces; face++)
        {
            Span<int> own = Points.AsSpan(First[face]..First[face + 1]);
            if (!HasOdd(own))
                continue;
            foreach (int point in own)
                touched[point] = true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var parents = new List<int>();
        int corners = 0;
        Children = new int[faces];
        for (int face = 0; face < faces; face++)
        {
            Children[face] = -1;
            foreach (int point in Points.AsSpan(First[face]..First[face + 1]))
            {
                if (!touched[point])
                    continue;
                parents.Add(face);
                Children[face] = corners;
                corners += Size(face);
                break;
            }
        }

        var oldPoints = new Numbers(FaceAt.Length);
        var oldEdges = new Numbers(Ends.Length);
        foreach (int face in parents)
        {
            for (int corner = First[face]; corner < First[face + 1]; corner++)
            {
                oldPoints.Add(Points[corner]);
                oldEdges.Add(Edges[corner]);
            }
        }

        (int kept, int middles) = (oldPoints.Count, oldEdges.Count);
        int points = kept + middles + parents.Count;
        int[] newPoints = new int[corners * 4];
        int[] newEdges = new int[corners * 4];
        var ends = new (int A, int B)[(middles * 2) + corners];
        var beside = new (int A, int B)[ends.Length];
        Array.Fill(beside, (-1, -1));
        bool[] border = new bool[ends.Length];
        int[] faceAt = new int[points];
        var rim = new (int A, int B)[points];
        var kinds = new PointKind[points];
        int[] facesAt = new int[points];
        bool[] odd = new bool[points];
        int Half(int edge, int point) => (oldEdges[edge] * 2) + (Ends[edge].A == point ? 0 : 1);

        for (int i = 0; i < parents.Count; i++)
        {
            if ((i & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int face = parents[i];
            int size = Size(face);
            int middle = kept + middles + i;
            int inner = (middles * 2) + Children[face];
            (faceAt[middle], facesAt[middle], odd[middle]) = (Children[face], size, size != 4);
            for (int j = 0; j < size; j++)
            {
                int previous = (j + size - 1) % size;
                (int point, int leaving, int coming) = (
                    Points[First[face] + j],
                    Edges[First[face] + j],
                    Edges[First[face] + previous]
                );
                // A square's children keep its sides where they are; those of another face begin at its corner.
                int turn = size == 4 ? j : 0;
                Span<int> square = newPoints.AsSpan((Children[face] + j) * 4, 4);
                square[turn] = oldPoints[point];
                square[(turn + 1) % 4] = kept + oldEdges[leaving];
                square[(turn + 2) % 4] = middle;
                square[(turn + 3) % 4] = kept + oldEdges[coming];
                Span<int> sides = newEdges.AsSpan((Children[face] + j) * 4, 4);
                sides[turn] = Half(leaving, point);
                sides[(turn + 1) % 4] = inner + j;
                sides[(turn + 2) % 4] = inner + previous;
                sides[(turn + 3) % 4] = Half(coming, point);
                ends[inner + j] = (middle, kept + oldEdges[leaving]);
                beside[inner + j] = (Children[face] + j, Children[face] + ((j + 1) % size));
            }
        }

        foreach (int edge in oldEdges.All)
        {
            int half = oldEdges[edge] * 2;
            int middle = kept + oldEdges[edge];
            (int a, int b) = Ends[edge];
            (ends[half], ends[half + 1]) = ((middle, oldPoints[a]), (middle, oldPoints[b]));
            beside[half] = (ChildAt(Beside[edge].A, a), ChildAt(Beside[edge].B, a));
            beside[half + 1] = (ChildAt(Beside[edge].A, b), ChildAt(Beside[edge].B, b));
            border[half] = border[half + 1] = IsBorder[edge];
            int face = Beside[edge].A;
            int to = PointAt(face, EdgeOf(face, edge) + 1);
            faceAt[middle] = ChildAt(face, to);
            rim[middle] = (Half(edge, to), Half(edge, Other(edge, to)));
            kinds[middle] = IsBorder[edge] ? PointKind.Border : PointKind.Inside;
            facesAt[middle] = IsBorder[edge] ? 2 : 4;
        }

        foreach (int point in oldPoints.All)
        {
            int now = oldPoints[point];
            faceAt[now] = ChildAt(FaceAt[point], point);
            kinds[now] = Kinds[point];
            facesAt[now] = FacesAt[point];
            odd[now] = StaysOdd[point];
            // Both lie here only where all faces at the point do, and nothing asks for them elsewhere.
            if (Kinds[point] == PointKind.Border && oldEdges.Has(Rim[point].A) && oldEdges.Has(Rim[point].B))
                rim[now] = (Half(Rim[point].A, point), Half(Rim[point].B, point));
        }

        int[] first = new int[corners + 1];
        for (int i = 0; i < first.Length; i++)
            first[i] = i * 4;
        var level = new PatchLevel
        {
            First = first,
            Points = newPoints,
            Edges = newEdges,
            Ends = ends,
            Beside = beside,
            IsBorder = border,
            FaceAt = faceAt,
            Rim = rim,
            Kinds = kinds,
            FacesAt = facesAt,
            IsOdd = odd,
            StaysOdd = odd,
        };
        return new Refined(level, [.. oldPoints.All], [.. oldEdges.All], [.. parents]);

        int ChildAt(int face, int point) => face < 0 || Children[face] < 0 ? -1 : Children[face] + CornerOf(face, point);
    }

    public bool HasOdd(ReadOnlySpan<int> points)
    {
        foreach (int point in points)
        {
            if (IsOdd[point])
                return true;
        }

        return false;
    }

    /// <summary>A level, and the points, edges and faces of the one before that its points come from, in their order.</summary>
    internal sealed record Refined(PatchLevel Level, int[] Points, int[] Edges, int[] Faces);

    /// <summary>Gives those that are added numbers from 0 on.</summary>
    private sealed class Numbers(int count)
    {
        private readonly int[] _numbers = new int[count];

        public List<int> All { get; } = [];

        public int Count => All.Count;

        public int this[int one] => _numbers[one] - 1;

        public bool Has(int one) => _numbers[one] > 0;

        public void Add(int one)
        {
            if (_numbers[one] > 0)
                return;
            All.Add(one);
            _numbers[one] = All.Count;
        }
    }
}
