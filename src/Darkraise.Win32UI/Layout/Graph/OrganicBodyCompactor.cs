namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record OrganicBodyPlacementInput(
    IReadOnlyList<GraphRect> Bodies,
    IReadOnlyList<OrganicBodyEdge> Edges,
    IReadOnlyDictionary<int, GraphPoint> Seed,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    float NodeGap,
    int Iterations
)
{
    /// <summary>The horizontal gap eastward rest clearances use; the node gap when unset.</summary>
    public float? ColumnGap { get; init; }

    /// <summary>Per-body: whether its drawn links attach on its perimeter rather than at side
    /// ports — a fan or a ring. An edge touching one rests along its own direction, because a
    /// perimeter attachment draws a straight line from any angle.</summary>
    public IReadOnlyList<bool>? RadialBodies { get; init; }

    /// <summary>Every directed body pair the decomposer emitted, BEFORE the planar embedding
    /// merged opposite directions into one representative. Null derives mutuality from
    /// <see cref="Edges"/> — which, after that merge, can never find it.</summary>
    public IReadOnlyCollection<(int Source, int Target)>? DirectedBodyPairs { get; init; }
}

/// <summary>The kind of fault a validation failure found, where a local move could settle it.</summary>
internal enum OrganicBodyFaultKind
{
    None,
    BodyPair,
    BodyEdge,
}

/// <summary>
/// The offenders a validation failure names. For a body pair both fields are bodies; for a body
/// blocking an edge, <paramref name="Body"/> is the body in the way and <paramref name="Other"/>
/// the index of the edge it blocks. A failure string is enough to refuse on, but repairing a fault
/// where it lies rather than scaling the drawing until it goes away needs the offenders themselves.
/// </summary>
internal readonly record struct OrganicBodyFault(OrganicBodyFaultKind Kind, int Body, int Other);

internal sealed record OrganicBodyValidationDiagnostics(
    bool IsValid,
    string Failure,
    int BodyPairCandidates,
    int BodyEdgeCandidates,
    int EdgePairCandidates,
    int BodyPairBoundsTests,
    int BodyEdgeBoundsTests,
    int EdgePairBoundsTests,
    OrganicBodyFault Fault = default
);

internal sealed class OrganicBodyGeometryBoundaryException : Exception;

/// <summary>
/// Shortens quotient edges without leaving the straight-line embedding supplied by the planar
/// seed. Every quantized proposal is projected through the exact graph predicates before it is
/// committed; rejected proposals never mutate the accepted position map.
/// </summary>
internal static class OrganicBodyCompactor
{
    private const float Quantum = 1f / 16f;
    private const int ProjectionRetries = 8;
    private const int SeedScaleRetries = 24;
    private const int IndexedValidationCutoff = 32;

    /// <summary>
    /// How far short of the hard validation gap the descent stops pulling. The gap keeps bodies
    /// apart; the rest clearance keeps corridors between them wide enough that the routed drawing
    /// has room for lanes, detours and bridges. Descending to the bare gap packs bodies the
    /// router can no longer draw between (F7).
    /// </summary>
    private static float RestClearance(float nodeGap) => MathF.Max(2f * nodeGap, 24f);

    public static IReadOnlyDictionary<int, GraphPoint> Compact(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);
        int count = input.Bodies.Count;
        if (count == 0)
            return new StableDictionary([]);

        var seed = Enumerable.Range(0, count).ToDictionary(body => body, body => Quantize(input.Seed[body]));
        var accepted = PrepareValidSeed(input, seed);
        int iterations = Math.Min(input.Iterations, Math.Min(160, 24 + (4 * count)));

        // Descent, one body at a time: pull each body to its spring rest against its quotient
        // neighbours and keep as much of that move as the exact predicates admit. A rejected
        // proposal never lands in the accepted map. Unlike a cooled force step, whose travel is
        // bounded by the step budget, a rest-position pull covers any distance the seed scaling
        // introduced in one accepted move, so the doublings the seed needed are not permanent.
        var incident = new List<int>[count];
        for (int body = 0; body < count; body++)
            incident[body] = [];
        var pairs = input.DirectedBodyPairs is { } directed
            ? new HashSet<(int Source, int Target)>(directed)
            : input.Edges.Select(edge => (edge.SourceBody, edge.TargetBody)).ToHashSet();
        var bidirectional = new bool[input.Edges.Count];
        for (int edge = 0; edge < input.Edges.Count; edge++)
        {
            incident[input.Edges[edge].SourceBody].Add(edge);
            incident[input.Edges[edge].TargetBody].Add(edge);
            bidirectional[edge] = pairs.Contains((input.Edges[edge].TargetBody, input.Edges[edge].SourceBody));
        }

        // A body that did not move and whose neighbours did not move rests exactly where the last
        // pass left it, so only bodies adjacent to movement are worth revisiting.
        var dirty = new bool[count];
        Array.Fill(dirty, true);
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            // Start-of-iteration bounds in a grid, so a proposal's validity checks visit only
            // nearby bodies. A body that moved within this iteration is stale in the grid, so
            // those few are re-checked exactly from the list.
            var bodyIndex = new GraphSpatialIndex<int>(128f);
            for (int body = 0; body < count; body++)
                bodyIndex.Add(body, At(input.Bodies[body], accepted[body]));
            var movedThisIteration = new List<int>();
            float travelled = 0f;
            var moved = new bool[count];
            for (int body = 0; body < count; body++)
            {
                if (incident[body].Count == 0 || !dirty[body])
                    continue;
                var target = RestPosition(input, accepted, incident[body], bidirectional, body);
                float dx = target.X - accepted[body].X;
                float dy = target.Y - accepted[body].Y;
                float step = DescendTowards(input, accepted, body, dx, dy, bodyIndex, movedThisIteration);
                travelled += step;
                if (step > 0f)
                {
                    moved[body] = true;
                    movedThisIteration.Add(body);
                }
            }

            if (travelled <= 1f)
                break;
            Array.Fill(dirty, false);
            for (int body = 0; body < count; body++)
            {
                if (!moved[body])
                    continue;
                dirty[body] = true;
                foreach (int edgeIndex in incident[body])
                    dirty[Other(input.Edges[edgeIndex], body)] = true;
            }
        }

        return new StableDictionary(accepted.OrderBy(pair => pair.Key));
    }

    /// <summary>
    /// Where the body's springs rest: the mean, over its incident quotient edges, of the position
    /// that draws that edge cleanly. A drawn link leaves a card's right or bottom side and enters
    /// its target's left or top, so a target that is neither clearly east nor clearly south of its
    /// source has no attachment facing its line and the route hooks; the rest keeps each pair's
    /// own direction — the seed spread the island's edges angularly and that spread is what keeps
    /// a body's fan of neighbours apart — but never inside that hooked wedge. A preferred-flow
    /// edge's only escape is east.
    /// </summary>
    private static GraphPoint RestPosition(
        OrganicBodyPlacementInput input,
        Dictionary<int, GraphPoint> positions,
        IReadOnlyList<int> incident,
        IReadOnlyList<bool> bidirectional,
        int body
    )
    {
        var centre = Centre(input.Bodies[body], positions[body]);
        float sumX = 0f;
        float sumY = 0f;
        foreach (int edgeIndex in incident)
        {
            var edge = input.Edges[edgeIndex];
            int other = Other(edge, body);
            var source = input.Bodies[edge.SourceBody];
            var target = input.Bodies[edge.TargetBody];
            var anchor = Centre(input.Bodies[other], positions[other]);
            float acrossMin = (source.Width / 2f) + (target.Width / 2f) + RestClearance(input.ColumnGap ?? input.NodeGap);
            float downMin = (source.Height / 2f) + (target.Height / 2f) + RestClearance(input.NodeGap);
            RequireFinite(acrossMin, "rest across clearance");
            RequireFinite(downMin, "rest down clearance");

            // The flow vector, source to target, whichever end is being moved.
            float flowX = edge.TargetBody == body ? centre.X - anchor.X : anchor.X - centre.X;
            float flowY = edge.TargetBody == body ? centre.Y - anchor.Y : anchor.Y - centre.Y;
            RequireFinite(flowX, "rest delta X");
            RequireFinite(flowY, "rest delta Y");
            float distance = Length(flowX, flowY, "rest distance");
            bool radial =
                input.RadialBodies is { } radialBodies && (radialBodies[edge.SourceBody] || radialBodies[edge.TargetBody]);
            // Opposite edges between one pair ask for opposite flows; snapping both would average
            // to a collapse onto each other. The pair keeps its direction and one of the two draws
            // as the port model likes; the other is the return line the router bridges.
            (float X, float Y) rest;
            if ((radial || bidirectional[edgeIndex]) && !edge.PreferredFlow && distance > GraphGeometry.Epsilon)
            {
                float ux = flowX / distance;
                float uy = flowY / distance;
                float restLength =
                    DirectionalRadius(source, ux, uy) + DirectionalRadius(target, ux, uy) + RestClearance(input.NodeGap);
                rest = (ux * restLength, uy * restLength);
            }
            else if (edge.PreferredFlow)
            {
                rest = (acrossMin, 0f);
            }
            else if (flowX < acrossMin && flowY < downMin)
            {
                // Hooked: step out through the nearer of the two clean boundaries.
                float toEast = acrossMin - flowX;
                float toSouth = downMin - flowY;
                rest = toEast <= toSouth ? (acrossMin, flowY) : (flowX, downMin);
            }
            else if (distance <= GraphGeometry.Epsilon)
            {
                rest = (acrossMin, 0f);
            }
            else
            {
                float ux = flowX / distance;
                float uy = flowY / distance;
                float restLength =
                    DirectionalRadius(source, ux, uy) + DirectionalRadius(target, ux, uy) + RestClearance(input.NodeGap);
                rest = (ux * restLength, uy * restLength);
                if (rest.X < acrossMin && rest.Y < downMin)
                {
                    // The pull would land the pair back inside the hooked wedge; hold the line at
                    // the boundary it is closer to leaving through instead.
                    float scaleEast = rest.X > GraphGeometry.Epsilon ? acrossMin / rest.X : float.PositiveInfinity;
                    float scaleSouth = rest.Y > GraphGeometry.Epsilon ? downMin / rest.Y : float.PositiveInfinity;
                    float scale = MathF.Min(scaleEast, scaleSouth);
                    if (float.IsFinite(scale))
                        rest = (rest.X * scale, rest.Y * scale);
                    else
                        rest = (acrossMin, rest.Y);
                }
            }

            RequireFinite(rest.X, "rest position X");
            RequireFinite(rest.Y, "rest position Y");
            float sign = edge.TargetBody == body ? 1f : -1f;
            sumX += anchor.X + (sign * rest.X);
            sumY += anchor.Y + (sign * rest.Y);
        }

        var restCentre = FinitePoint(new GraphPoint(sumX / incident.Count, sumY / incident.Count), "rest centre");
        return FinitePoint(
            new GraphPoint(positions[body].X + (restCentre.X - centre.X), positions[body].Y + (restCentre.Y - centre.Y)),
            "rest translation"
        );
    }

    /// <summary>
    /// Moves one body as far toward its rest as validation admits: the full move first, halved on
    /// refusal, then each axis alone so a body can slide along a neighbour it cannot pass through.
    /// Returns the distance actually travelled; the accepted map holds only validated positions.
    /// </summary>
    private static float DescendTowards(
        OrganicBodyPlacementInput input,
        Dictionary<int, GraphPoint> accepted,
        int body,
        float dx,
        float dy,
        GraphSpatialIndex<int> bodyIndex,
        IReadOnlyList<int> movedThisIteration
    )
    {
        RequireFinite(dx, "descent delta X");
        RequireFinite(dy, "descent delta Y");
        float travelled = 0f;
        // Vertical before horizontal among the fallbacks: reading order is row-major, so rows are
        // the drawing's slack dimension, and a body blocked from its rest spot should queue below
        // it rather than wedge itself into the corridor east of the blocker.
        Span<(float X, float Y)> attempts = [(dx, dy), (0f, dy), (dx, 0f)];
        foreach (var attempt in attempts)
        {
            if (MathF.Abs(attempt.X) <= Quantum && MathF.Abs(attempt.Y) <= Quantum)
                continue;
            float scale = 1f;
            for (int retry = 0; retry < ProjectionRetries; retry++, scale *= 0.5f)
            {
                var original = accepted[body];
                var proposal = Quantize(new GraphPoint(original.X + (attempt.X * scale), original.Y + (attempt.Y * scale)));
                if (proposal == original)
                    break;
                accepted[body] = proposal;
                if (MoveIsValid(input, accepted, body, bodyIndex, movedThisIteration))
                {
                    travelled += Length(proposal.X - original.X, proposal.Y - original.Y, "descent travel");
                    return travelled;
                }

                accepted[body] = original;
            }
        }

        return travelled;
    }

    /// <summary>
    /// The exact predicates of <see cref="ValidateGeometry"/> restricted to what one body's move
    /// can newly break. The accepted map is valid before every proposal, and geometry not touching
    /// the moved body is unchanged by it, so this decides a single-body proposal identically to
    /// the full validation at a fraction of its cost.
    /// </summary>
    private static bool MoveIsValid(
        OrganicBodyPlacementInput input,
        Dictionary<int, GraphPoint> positions,
        int moved,
        GraphSpatialIndex<int> bodyIndex,
        IReadOnlyList<int> movedThisIteration
    )
    {
        int count = input.Bodies.Count;
        var movedBounds = At(input.Bodies[moved], positions[moved]);
        bool PairHolds(int other) =>
            other == moved || SeparatedBy(movedBounds, At(input.Bodies[other], positions[other]), input.NodeGap);
        foreach (int other in bodyIndex.Query(Inflate(movedBounds, input.NodeGap)))
        {
            if (!PairHolds(other))
                return false;
        }

        foreach (int other in movedThisIteration)
        {
            if (!PairHolds(other))
                return false;
        }

        var movedInflated = Inflate(movedBounds, input.NodeGap);
        for (int edgeIndex = 0; edgeIndex < input.Edges.Count; edgeIndex++)
        {
            var edge = input.Edges[edgeIndex];
            bool incident = edge.SourceBody == moved || edge.TargetBody == moved;
            var start = positions[edge.SourceBody];
            var end = positions[edge.TargetBody];
            if (incident)
            {
                bool EdgeClears(int body) =>
                    body == edge.SourceBody
                    || body == edge.TargetBody
                    || !GraphGeometry.SegmentIntersectsRect(
                        start,
                        end,
                        Inflate(At(input.Bodies[body], positions[body]), input.NodeGap)
                    );
                // Scanned, not queried. A grid query costs the AREA of its rectangle in cells, and
                // an edge's bounding box grows with the edge, so on a large drawing one long edge
                // sweeps far more cells than the graph has bodies -- the index is only a saving
                // when the rectangle stays small, as the pair check's does.
                for (int body = 0; body < count; body++)
                {
                    if (!EdgeClears(body))
                        return false;
                }

                for (int other = 0; other < input.Edges.Count; other++)
                {
                    if (other == edgeIndex)
                        continue;
                    var b = input.Edges[other];
                    bool shares =
                        edge.SourceBody == b.SourceBody
                        || edge.SourceBody == b.TargetBody
                        || edge.TargetBody == b.SourceBody
                        || edge.TargetBody == b.TargetBody;
                    SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                        start,
                        end,
                        positions[b.SourceBody],
                        positions[b.TargetBody]
                    );
                    if (
                        (!shares && kind != SegmentIntersectionKind.None)
                        || (shares && kind != SegmentIntersectionKind.SharedEndpoint)
                    )
                        return false;
                }
            }
            else if (GraphGeometry.SegmentIntersectsRect(start, end, movedInflated))
            {
                return false;
            }
        }

        foreach (var face in input.ProtectedFaces)
        {
            if (!face.Contains(moved))
                continue;
            double before = SignedArea(input.Seed, face);
            double after = SignedArea(positions, face);
            if (
                Math.Abs(before) <= GraphGeometry.Epsilon
                || Math.Abs(after) <= GraphGeometry.Epsilon
                || Math.Sign(before) != Math.Sign(after)
            )
                return false;
        }

        if (input.Rotation.Count != 0)
        {
            IReadOnlyDictionary<int, OrganicBodyEdge>? byId = null;
            foreach (int body in Enumerable.Range(0, count))
            {
                if (
                    body != moved
                    && input
                        .Edges.Where(edge => edge.SourceBody == body || edge.TargetBody == body)
                        .All(edge => edge.SourceBody != moved && edge.TargetBody != moved)
                )
                    continue;
                byId ??= input.Edges.ToDictionary(edge => edge.Id);
                if (RotationFailsAt(input, positions, byId, body))
                    return false;
            }
        }

        return true;
    }

    private static bool RotationFailsAt(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, OrganicBodyEdge> byId,
        int body
    )
    {
        var expected = input.Rotation[body];
        if (expected.Count < 3)
            return false;
        var actual = expected.OrderBy(edgeId => edgeId, Comparer<int>.Create(CompareRays)).ToArray();
        return !CyclicEqual(expected, actual);

        int CompareRays(int leftId, int rightId)
        {
            var at = positions[body];
            var left = positions[Other(byId[leftId], body)];
            var right = positions[Other(byId[rightId], body)];
            double leftX = left.X - at.X;
            double leftY = left.Y - at.Y;
            double rightX = right.X - at.X;
            double rightY = right.Y - at.Y;
            int half = HalfPlane(leftX, leftY).CompareTo(HalfPlane(rightX, rightY));
            if (half != 0)
                return half;
            double cross = (leftX * rightY) - (leftY * rightX);
            return cross != 0d ? (cross > 0d ? -1 : 1) : leftId.CompareTo(rightId);
        }
    }

    private static Dictionary<int, GraphPoint> PrepareValidSeed(OrganicBodyPlacementInput input, Dictionary<int, GraphPoint> seed)
    {
        Dictionary<int, GraphPoint> Scaled(float scale) =>
            seed.ToDictionary(pair => pair.Key, pair => Quantize(new GraphPoint(pair.Value.X * scale, pair.Value.Y * scale)));

        string failure = "unknown geometry failure";
        float valid = float.NaN;
        for (int retry = 0; retry <= SeedScaleRetries; retry++)
        {
            float scale = MathF.Pow(2f, retry);
            var diagnostics = ValidateGeometry(input, Scaled(scale));
            failure = diagnostics.Failure;
            if (diagnostics.IsValid)
            {
                valid = scale;
                break;
            }
        }

        if (float.IsNaN(valid))
            throw GeometryFailure($"The planar seed cannot be expanded to satisfy body clearance: {failure}");
        if (valid <= 1f)
            return Scaled(valid);

        // Doubling overshoots the least workable scale by up to twice. Bisect back toward the
        // last refused power so the descent starts from the tightest uniform blow-up that still
        // validates; a uniform scale is affine, so nothing about the embedding changes here.
        float low = valid / 2f;
        float high = valid;
        for (int step = 0; step < 12; step++)
        {
            float mid = (low + high) / 2f;
            RequireFinite(mid, "seed scale");
            if (ValidateGeometry(input, Scaled(mid)).IsValid)
                high = mid;
            else
                low = mid;
        }

        return Scaled(high);
    }

    internal static OrganicBodyValidationDiagnostics ValidateGeometry(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(positions);
        ValidateInput(input);
        if (
            positions.Count != input.Bodies.Count
            || Enumerable
                .Range(0, input.Bodies.Count)
                .Any(body => !positions.TryGetValue(body, out var point) || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
        )
            throw new ArgumentException("Positions must exactly name every body with finite coordinates.", nameof(positions));

        return input.Bodies.Count > IndexedValidationCutoff
            ? ValidateIndexed(input, positions)
            : ValidateExhaustive(input, positions);
    }

    private static OrganicBodyValidationDiagnostics ValidateExhaustive(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions
    )
    {
        int bodyPairs = 0;
        int bodyEdges = 0;
        int edgePairs = 0;
        for (int first = 0; first < input.Bodies.Count; first++)
        {
            var a = At(input.Bodies[first], positions[first]);
            for (int second = first + 1; second < input.Bodies.Count; second++)
            {
                bodyPairs++;
                var b = At(input.Bodies[second], positions[second]);
                if (!SeparatedBy(a, b, input.NodeGap))
                    return Invalid(
                        $"bodies {first} and {second}",
                        bodyPairs,
                        bodyEdges,
                        edgePairs,
                        fault: new OrganicBodyFault(OrganicBodyFaultKind.BodyPair, first, second)
                    );
            }
        }

        for (int edgeIndex = 0; edgeIndex < input.Edges.Count; edgeIndex++)
        {
            var edge = input.Edges[edgeIndex];
            var start = positions[edge.SourceBody];
            var end = positions[edge.TargetBody];
            for (int body = 0; body < input.Bodies.Count; body++)
            {
                if (body == edge.SourceBody || body == edge.TargetBody)
                    continue;
                bodyEdges++;
                if (
                    GraphGeometry.SegmentIntersectsRect(
                        start,
                        end,
                        Inflate(At(input.Bodies[body], positions[body]), input.NodeGap)
                    )
                )
                    return Invalid(
                        $"edge {edge.Id} and body {body}",
                        bodyPairs,
                        bodyEdges,
                        edgePairs,
                        fault: new OrganicBodyFault(OrganicBodyFaultKind.BodyEdge, body, edgeIndex)
                    );
            }
        }

        for (int first = 0; first < input.Edges.Count; first++)
        {
            var a = input.Edges[first];
            for (int second = first + 1; second < input.Edges.Count; second++)
            {
                edgePairs++;
                var b = input.Edges[second];
                bool incident =
                    a.SourceBody == b.SourceBody
                    || a.SourceBody == b.TargetBody
                    || a.TargetBody == b.SourceBody
                    || a.TargetBody == b.TargetBody;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                    positions[a.SourceBody],
                    positions[a.TargetBody],
                    positions[b.SourceBody],
                    positions[b.TargetBody]
                );
                if (
                    (!incident && kind != SegmentIntersectionKind.None)
                    || (incident && kind != SegmentIntersectionKind.SharedEndpoint)
                )
                    return Invalid($"edges {a.Id} and {b.Id}: {kind}", bodyPairs, bodyEdges, edgePairs);
            }
        }

        string invariantFailure = InvariantFailure(input, positions);
        return invariantFailure.Length == 0
            ? new(true, string.Empty, bodyPairs, bodyEdges, edgePairs, bodyPairs, bodyEdges, edgePairs)
            : Invalid(invariantFailure, bodyPairs, bodyEdges, edgePairs, bodyPairs, bodyEdges, edgePairs);
    }

    private static OrganicBodyValidationDiagnostics ValidateIndexed(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions
    )
    {
        var bodyBounds = new GraphRect[input.Bodies.Count];
        var bodyPairEntries = new BoundEntry[input.Bodies.Count];
        var bodyEdgeEntries = new BoundEntry[input.Bodies.Count];
        for (int body = 0; body < input.Bodies.Count; body++)
        {
            bodyBounds[body] = At(input.Bodies[body], positions[body]);
            bodyPairEntries[body] = new(body, Inflate(bodyBounds[body], (input.NodeGap / 2f) + GraphGeometry.Epsilon));
            var bodyEdgeMargins = BodyEdgeBoundsMargins(bodyBounds[body], input.NodeGap);
            bodyEdgeEntries[body] = new(body, Inflate(bodyBounds[body], bodyEdgeMargins.X, bodyEdgeMargins.Y));
        }

        var bodyIndex = new BoundsIndex(bodyPairEntries);
        var bodyPairCandidates = new HashSet<(int First, int Second)>();
        for (int first = 0; first < input.Bodies.Count; first++)
        {
            foreach (int second in bodyIndex.Query(bodyPairEntries[first].Bounds))
            {
                if (second > first)
                    bodyPairCandidates.Add((first, second));
            }
        }
        string? geometryFailure = null;
        var geometryFault = default(OrganicBodyFault);
        int bodyPairs = bodyPairCandidates.Count;
        foreach (var pair in bodyPairCandidates.OrderBy(pair => pair.First).ThenBy(pair => pair.Second))
        {
            if (!SeparatedBy(bodyBounds[pair.First], bodyBounds[pair.Second], input.NodeGap))
            {
                geometryFailure ??= $"bodies {pair.First} and {pair.Second}";
                geometryFault =
                    geometryFault.Kind == OrganicBodyFaultKind.None
                        ? new OrganicBodyFault(OrganicBodyFaultKind.BodyPair, pair.First, pair.Second)
                        : geometryFault;
            }
        }

        var clearanceIndex = new BoundsIndex(bodyEdgeEntries);
        var bodyEdgeCandidates = new List<(int Edge, int Body)>();
        for (int edge = 0; edge < input.Edges.Count; edge++)
        {
            var value = input.Edges[edge];
            var margins = SegmentRectBoundsMargins(positions[value.SourceBody], positions[value.TargetBody]);
            var bounds = Inflate(SegmentBounds(positions[value.SourceBody], positions[value.TargetBody]), margins.X, margins.Y);
            foreach (int body in clearanceIndex.Query(bounds))
            {
                if (body != value.SourceBody && body != value.TargetBody)
                    bodyEdgeCandidates.Add((edge, body));
            }
        }
        int bodyEdges = bodyEdgeCandidates.Count;
        foreach (var pair in bodyEdgeCandidates.OrderBy(pair => pair.Edge).ThenBy(pair => pair.Body))
        {
            var edge = input.Edges[pair.Edge];
            if (
                GraphGeometry.SegmentIntersectsRect(
                    positions[edge.SourceBody],
                    positions[edge.TargetBody],
                    Inflate(bodyBounds[pair.Body], input.NodeGap)
                )
            )
            {
                geometryFailure ??= $"edge {edge.Id} and body {pair.Body}";
                geometryFault =
                    geometryFault.Kind == OrganicBodyFaultKind.None
                        ? new OrganicBodyFault(OrganicBodyFaultKind.BodyEdge, pair.Body, pair.Edge)
                        : geometryFault;
            }
        }

        var segmentEntries = new BoundEntry[input.Edges.Count];
        for (int edge = 0; edge < input.Edges.Count; edge++)
        {
            var value = input.Edges[edge];
            var margins = SegmentIntersectionBoundsMargins(positions[value.SourceBody], positions[value.TargetBody]);
            segmentEntries[edge] = new(
                edge,
                Inflate(SegmentBounds(positions[value.SourceBody], positions[value.TargetBody]), margins.X, margins.Y)
            );
        }
        var segmentIndex = new BoundsIndex(segmentEntries);
        var edgePairCandidates = new HashSet<(int First, int Second)>();
        for (int first = 0; first < input.Edges.Count; first++)
        {
            foreach (int second in segmentIndex.Query(segmentEntries[first].Bounds))
            {
                if (second > first)
                    edgePairCandidates.Add((first, second));
            }
        }
        int edgePairs = edgePairCandidates.Count;
        foreach (var pair in edgePairCandidates.OrderBy(pair => pair.First).ThenBy(pair => pair.Second))
        {
            var a = input.Edges[pair.First];
            var b = input.Edges[pair.Second];
            bool incident =
                a.SourceBody == b.SourceBody
                || a.SourceBody == b.TargetBody
                || a.TargetBody == b.SourceBody
                || a.TargetBody == b.TargetBody;
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                positions[a.SourceBody],
                positions[a.TargetBody],
                positions[b.SourceBody],
                positions[b.TargetBody]
            );
            if (
                (!incident && kind != SegmentIntersectionKind.None)
                || (incident && kind != SegmentIntersectionKind.SharedEndpoint)
            )
                geometryFailure ??= $"edges {a.Id} and {b.Id}: {kind}";
        }

        if (geometryFailure is not null)
            return Invalid(
                geometryFailure,
                bodyPairs,
                bodyEdges,
                edgePairs,
                bodyIndex.BoundsTests,
                clearanceIndex.BoundsTests,
                segmentIndex.BoundsTests,
                geometryFault
            );

        string invariantFailure = InvariantFailure(input, positions);
        return invariantFailure.Length == 0
            ? new(
                true,
                string.Empty,
                bodyPairs,
                bodyEdges,
                edgePairs,
                bodyIndex.BoundsTests,
                clearanceIndex.BoundsTests,
                segmentIndex.BoundsTests
            )
            : Invalid(
                invariantFailure,
                bodyPairs,
                bodyEdges,
                edgePairs,
                bodyIndex.BoundsTests,
                clearanceIndex.BoundsTests,
                segmentIndex.BoundsTests
            );
    }

    private static string InvariantFailure(OrganicBodyPlacementInput input, IReadOnlyDictionary<int, GraphPoint> positions)
    {
        foreach (var face in input.ProtectedFaces)
        {
            double before = SignedArea(input.Seed, face);
            double after = SignedArea(positions, face);
            if (
                Math.Abs(before) <= GraphGeometry.Epsilon
                || Math.Abs(after) <= GraphGeometry.Epsilon
                || Math.Sign(before) != Math.Sign(after)
            )
                return $"protected face {string.Join(',', face)}";
        }

        if (input.Rotation.Count != 0)
        {
            var byId = input.Edges.ToDictionary(edge => edge.Id);
            foreach (int body in Enumerable.Range(0, input.Bodies.Count))
            {
                var expected = input.Rotation[body];
                if (expected.Count < 3)
                    continue;
                var actual = expected.OrderBy(edgeId => edgeId, Comparer<int>.Create(CompareRays)).ToArray();
                if (!CyclicEqual(expected, actual))
                    return $"rotation at body {body}";

                int CompareRays(int leftId, int rightId)
                {
                    var at = positions[body];
                    var left = positions[Other(byId[leftId], body)];
                    var right = positions[Other(byId[rightId], body)];
                    double leftX = left.X - at.X;
                    double leftY = left.Y - at.Y;
                    double rightX = right.X - at.X;
                    double rightY = right.Y - at.Y;
                    int half = HalfPlane(leftX, leftY).CompareTo(HalfPlane(rightX, rightY));
                    if (half != 0)
                        return half;
                    double cross = (leftX * rightY) - (leftY * rightX);
                    return cross != 0d ? (cross > 0d ? -1 : 1) : leftId.CompareTo(rightId);
                }
            }
        }

        return string.Empty;
    }

    private static OrganicBodyValidationDiagnostics Invalid(
        string failure,
        int bodyPairs,
        int bodyEdges,
        int edgePairs,
        int bodyPairBoundsTests = 0,
        int bodyEdgeBoundsTests = 0,
        int edgePairBoundsTests = 0,
        OrganicBodyFault fault = default
    ) =>
        new(
            false,
            failure,
            bodyPairs,
            bodyEdges,
            edgePairs,
            bodyPairBoundsTests,
            bodyEdgeBoundsTests,
            edgePairBoundsTests,
            fault
        );

    private static void ValidateInput(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input.Bodies);
        ArgumentNullException.ThrowIfNull(input.Edges);
        ArgumentNullException.ThrowIfNull(input.Seed);
        ArgumentNullException.ThrowIfNull(input.ProtectedFaces);
        ArgumentNullException.ThrowIfNull(input.Rotation);
        if (!float.IsFinite(input.NodeGap) || input.NodeGap < 0f)
            throw new ArgumentOutOfRangeException(nameof(input), "Node gap must be finite and non-negative.");
        if (input.Iterations < 0)
            throw new ArgumentOutOfRangeException(nameof(input), "Iteration hint cannot be negative.");

        for (int body = 0; body < input.Bodies.Count; body++)
        {
            var rect = input.Bodies[body];
            if (
                !float.IsFinite(rect.X)
                || !float.IsFinite(rect.Y)
                || !float.IsFinite(rect.Width)
                || !float.IsFinite(rect.Height)
                || rect.Width < 0f
                || rect.Height < 0f
            )
                throw new ArgumentException($"Body {body} has invalid bounds.", nameof(input));
            if (!input.Seed.TryGetValue(body, out var point) || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
                throw new ArgumentException($"Body {body} has no finite seed position.", nameof(input));
        }
        if (input.Seed.Count != input.Bodies.Count)
            throw new ArgumentException("Seed keys must exactly match body indices.", nameof(input));

        foreach (var edge in input.Edges)
            if (
                (uint)edge.SourceBody >= (uint)input.Bodies.Count
                || (uint)edge.TargetBody >= (uint)input.Bodies.Count
                || edge.SourceBody == edge.TargetBody
            )
                throw new ArgumentException($"Edge {edge.Id} has invalid body endpoints.", nameof(input));
        foreach (var face in input.ProtectedFaces)
            if (face.Count < 3 || face.Any(body => (uint)body >= (uint)input.Bodies.Count))
                throw new ArgumentException("Protected faces must name at least three valid bodies.", nameof(input));

        if (input.Rotation.Count != 0)
        {
            if (input.Rotation.Count != input.Bodies.Count)
                throw new ArgumentException("Rotation must contain exactly one entry for every body.", nameof(input));
            var edgeById = input.Edges.ToDictionary(edge => edge.Id);
            for (int body = 0; body < input.Bodies.Count; body++)
            {
                if (!input.Rotation.TryGetValue(body, out var around) || around is null)
                    throw new ArgumentException($"Rotation at body {body} is missing.", nameof(input));
                var incident = input
                    .Edges.Where(edge => edge.SourceBody == body || edge.TargetBody == body)
                    .Select(edge => edge.Id)
                    .OrderBy(id => id)
                    .ToArray();
                if (
                    around.Distinct().OrderBy(id => id).SequenceEqual(incident) == false
                    || around.Any(id => !edgeById.ContainsKey(id))
                )
                    throw new ArgumentException($"Rotation at body {body} must contain every incident edge once.", nameof(input));
            }
        }
    }

    private static int Other(OrganicBodyEdge edge, int body) => edge.SourceBody == body ? edge.TargetBody : edge.SourceBody;

    private static int HalfPlane(double x, double y) => y > 0d || (y == 0d && x >= 0d) ? 0 : 1;

    private static bool CyclicEqual(IReadOnlyList<int> expected, IReadOnlyList<int> actual)
    {
        for (int start = 0; start < actual.Count; start++)
        {
            bool equal = true;
            for (int index = 0; index < expected.Count; index++)
                equal &= expected[index] == actual[(start + index) % actual.Count];
            if (equal)
                return true;
        }
        return false;
    }

    private static GraphPoint Quantize(GraphPoint point)
    {
        RequireFinite(point.X, "quantization input X");
        RequireFinite(point.Y, "quantization input Y");
        float x = MathF.Round(point.X / Quantum, MidpointRounding.AwayFromZero) * Quantum;
        float y = MathF.Round(point.Y / Quantum, MidpointRounding.AwayFromZero) * Quantum;
        RequireFinite(x, "quantized X");
        RequireFinite(y, "quantized Y");
        return new(x, y);
    }

    private static GraphRect At(GraphRect body, GraphPoint position) =>
        FiniteRect(new(position.X + body.X, position.Y + body.Y, body.Width, body.Height), "placed body bounds");

    private static GraphPoint Centre(GraphRect body, GraphPoint position) =>
        FinitePoint(new(position.X + body.X + (body.Width / 2f), position.Y + body.Y + (body.Height / 2f)), "body centre");

    private static GraphRect Inflate(GraphRect rect, float amount) =>
        FiniteRect(
            new(rect.X - amount, rect.Y - amount, rect.Width + (2f * amount), rect.Height + (2f * amount)),
            "inflated body bounds"
        );

    private static GraphRect Inflate(GraphRect rect, float xAmount, float yAmount) =>
        FiniteRect(
            new(rect.X - xAmount, rect.Y - yAmount, rect.Width + (2f * xAmount), rect.Height + (2f * yAmount)),
            "inflated body bounds"
        );

    private static GraphRect SegmentBounds(GraphPoint first, GraphPoint second) =>
        FiniteRect(
            new(
                MathF.Min(first.X, second.X),
                MathF.Min(first.Y, second.Y),
                MathF.Abs(second.X - first.X),
                MathF.Abs(second.Y - first.Y)
            ),
            "segment bounds"
        );

    private static (float X, float Y) BodyEdgeBoundsMargins(GraphRect rect, float gap) =>
        CheckedMargins(
            (double)gap + GraphGeometry.Epsilon + AxisRoundoff(rect.X, rect.Right),
            (double)gap + GraphGeometry.Epsilon + AxisRoundoff(rect.Y, rect.Bottom),
            "body/edge bounds"
        );

    // SegmentIntersectsRect compares slab parameters with epsilon. Apply that endpoint extension
    // independently on each axis, plus the coordinate tolerance and that axis's float roundoff.
    // A huge horizontal delta or X ULP must not widen the Y broad phase.
    private static (float X, float Y) SegmentRectBoundsMargins(GraphPoint first, GraphPoint second)
    {
        double marginX =
            (GraphGeometry.Epsilon * Math.Abs((double)second.X - first.X))
            + GraphGeometry.Epsilon
            + AxisRoundoff(first.X, second.X);
        double marginY =
            (GraphGeometry.Epsilon * Math.Abs((double)second.Y - first.Y))
            + GraphGeometry.Epsilon
            + AxisRoundoff(first.Y, second.Y);
        return CheckedMargins(marginX, marginY, "segment/rectangle bounds");
    }

    // IntersectSegments' perpendicular-distance tolerance cannot create a contact between
    // disjoint coordinate intervals. Fixed coordinate epsilon and axis-local endpoint ULPs are
    // therefore conservative without importing the other axis's scale.
    private static (float X, float Y) SegmentIntersectionBoundsMargins(GraphPoint first, GraphPoint second) =>
        CheckedMargins(
            GraphGeometry.Epsilon + AxisRoundoff(first.X, second.X),
            GraphGeometry.Epsilon + AxisRoundoff(first.Y, second.Y),
            "segment bounds"
        );

    private static (float X, float Y) CheckedMargins(double x, double y, string name)
    {
        if (!double.IsFinite(x) || x > float.MaxValue || !double.IsFinite(y) || y > float.MaxValue)
            throw GeometryFailure($"Compaction derived a non-finite {name} margin.");
        return ((float)x, (float)y);
    }

    private static double AxisRoundoff(float first, float second) => RoundoffAt(MathF.Max(MathF.Abs(first), MathF.Abs(second)));

    private static double RoundoffAt(float magnitude)
    {
        float next = MathF.BitIncrement(magnitude);
        double roundoff = (double)next - magnitude;
        if (!double.IsFinite(roundoff))
            throw GeometryFailure("Compaction derived a non-finite coordinate roundoff.");
        return roundoff;
    }

    private static bool BoundsOverlap(GraphRect left, GraphRect right) =>
        left.X <= right.Right && right.X <= left.Right && left.Y <= right.Bottom && right.Y <= left.Bottom;

    private static bool SeparatedBy(GraphRect a, GraphRect b, float gap) =>
        a.Right + gap <= b.X + GraphGeometry.Epsilon
        || b.Right + gap <= a.X + GraphGeometry.Epsilon
        || a.Bottom + gap <= b.Y + GraphGeometry.Epsilon
        || b.Bottom + gap <= a.Y + GraphGeometry.Epsilon;

    private static float DirectionalRadius(GraphRect rect, float ux, float uy) =>
        (MathF.Abs(ux) * rect.Width / 2f) + (MathF.Abs(uy) * rect.Height / 2f);

    private static double SignedArea(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<int> face)
    {
        double area = 0d;
        for (int i = 0; i < face.Count; i++)
        {
            var a = positions[face[i]];
            var b = positions[face[(i + 1) % face.Count]];
            area += ((double)a.X * b.Y) - ((double)a.Y * b.X);
            if (!double.IsFinite(area))
                throw GeometryFailure("Compaction derived a non-finite protected-face area.");
        }
        return area;
    }

    private static float Length(float x, float y, string name)
    {
        double length = Math.Sqrt(((double)x * x) + ((double)y * y));
        if (!double.IsFinite(length) || length > float.MaxValue)
            throw GeometryFailure($"Compaction derived a non-finite {name}.");
        return (float)length;
    }

    private static GraphPoint FinitePoint(GraphPoint point, string name)
    {
        RequireFinite(point.X, $"{name} X");
        RequireFinite(point.Y, $"{name} Y");
        return point;
    }

    private static GraphRect FiniteRect(GraphRect rect, string name)
    {
        RequireFinite(rect.X, $"{name} X");
        RequireFinite(rect.Y, $"{name} Y");
        RequireFinite(rect.Width, $"{name} width");
        RequireFinite(rect.Height, $"{name} height");
        return rect;
    }

    private static void RequireFinite(float value, string name)
    {
        if (!float.IsFinite(value))
            throw GeometryFailure($"Compaction derived a non-finite {name}.");
    }

    private static InvalidOperationException GeometryFailure(string message) =>
        new(message, new OrganicBodyGeometryBoundaryException());

    private readonly record struct BoundEntry(int Id, GraphRect Bounds);

    /// <summary>
    /// Deterministic bounded-volume hierarchy used only by the large-map validator. Unlike the
    /// grid used for local force lookup, its work depends on hierarchy visits and emitted overlap
    /// candidates, never on the number of coordinate cells crossed by a large body or segment.
    /// </summary>
    private sealed class BoundsIndex
    {
        private const int LeafSize = 8;
        private readonly Node? _root;

        public BoundsIndex(IEnumerable<BoundEntry> entries)
        {
            var ordered = entries.OrderBy(entry => entry.Id).ToArray();
            _root = ordered.Length == 0 ? null : Build(ordered);
        }

        public int BoundsTests { get; private set; }

        public IReadOnlyList<int> Query(GraphRect bounds)
        {
            var result = new List<int>();
            Query(_root, bounds, result);
            result.Sort();
            return result;
        }

        private void Query(Node? node, GraphRect bounds, List<int> result)
        {
            if (node is null)
                return;
            BoundsTests++;
            if (!OrganicBodyCompactor.BoundsOverlap(node.Bounds, bounds))
                return;
            if (node.Entries is not null)
            {
                foreach (var entry in node.Entries)
                {
                    BoundsTests++;
                    if (OrganicBodyCompactor.BoundsOverlap(entry.Bounds, bounds))
                        result.Add(entry.Id);
                }
                return;
            }

            Query(node.Left, bounds, result);
            Query(node.Right, bounds, result);
        }

        private static Node Build(BoundEntry[] entries)
        {
            GraphRect bounds = Union(entries.Select(entry => entry.Bounds));
            if (entries.Length <= LeafSize)
                return new(bounds, entries.OrderBy(entry => entry.Id).ToArray(), null, null);

            double minX = entries.Min(entry => CentreX(entry.Bounds));
            double maxX = entries.Max(entry => CentreX(entry.Bounds));
            double minY = entries.Min(entry => CentreY(entry.Bounds));
            double maxY = entries.Max(entry => CentreY(entry.Bounds));
            bool splitX = maxX - minX >= maxY - minY;
            var sorted = entries
                .OrderBy(entry => splitX ? CentreX(entry.Bounds) : CentreY(entry.Bounds))
                .ThenBy(entry => entry.Id)
                .ToArray();
            int middle = sorted.Length / 2;
            return new(bounds, null, Build(sorted[..middle]), Build(sorted[middle..]));
        }

        private static GraphRect Union(IEnumerable<GraphRect> values)
        {
            using var enumerator = values.GetEnumerator();
            if (!enumerator.MoveNext())
                throw new InvalidOperationException("Cannot build an empty bounds hierarchy.");
            GraphRect first = enumerator.Current;
            float left = first.X;
            float top = first.Y;
            float right = first.Right;
            float bottom = first.Bottom;
            while (enumerator.MoveNext())
            {
                var current = enumerator.Current;
                left = MathF.Min(left, current.X);
                top = MathF.Min(top, current.Y);
                right = MathF.Max(right, current.Right);
                bottom = MathF.Max(bottom, current.Bottom);
            }
            return FiniteRect(new(left, top, right - left, bottom - top), "validation hierarchy bounds");
        }

        private static double CentreX(GraphRect rect) => (double)rect.X + (rect.Width / 2d);

        private static double CentreY(GraphRect rect) => (double)rect.Y + (rect.Height / 2d);

        private sealed record Node(GraphRect Bounds, BoundEntry[]? Entries, Node? Left, Node? Right);
    }

    private sealed class StableDictionary(IEnumerable<KeyValuePair<int, GraphPoint>> values)
        : IReadOnlyDictionary<int, GraphPoint>
    {
        private readonly KeyValuePair<int, GraphPoint>[] _ordered = values.ToArray();
        private readonly Dictionary<int, GraphPoint> _values = values.ToDictionary(pair => pair.Key, pair => pair.Value);

        public int Count => _ordered.Length;
        public IEnumerable<int> Keys => _ordered.Select(pair => pair.Key);
        public IEnumerable<GraphPoint> Values => _ordered.Select(pair => pair.Value);
        public GraphPoint this[int key] => _values[key];

        public bool ContainsKey(int key) => _values.ContainsKey(key);

        public bool TryGetValue(int key, out GraphPoint value) => _values.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<int, GraphPoint>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<int, GraphPoint>>)_ordered).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public override bool Equals(object? obj) =>
            obj is IReadOnlyDictionary<int, GraphPoint> other
            && Count == other.Count
            && _ordered.All(pair => other.TryGetValue(pair.Key, out var value) && value == pair.Value);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var pair in _ordered)
            {
                hash.Add(pair.Key);
                hash.Add(pair.Value);
            }
            return hash.ToHashCode();
        }
    }
}
