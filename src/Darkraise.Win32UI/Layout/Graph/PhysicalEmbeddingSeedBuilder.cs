namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record PhysicalEmbeddingSeedInput(
    IReadOnlyList<GraphRect> NodeContent,
    IReadOnlyList<GraphRect> NodeClearance,
    IReadOnlyList<OrganicBodyTemplate> Bodies,
    OrganicPhysicalEmbeddingResult Embedding,
    IReadOnlyList<OrganicPhysicalPrecedence> Precedence,
    float NodeGap);

internal sealed record PhysicalEmbeddingSeedResult(
    IReadOnlyDictionary<int, GraphPoint> NodePositions,
    IReadOnlyDictionary<int, GraphPoint> BodyTranslations,
    IReadOnlyList<OrganicBodyTemplate> FrozenBodies,
    OrganicPhysicalEmbeddingResult Embedding,
    PhysicalEmbeddingSeedCounters Counters);

internal sealed record PhysicalEmbeddingSeedCounters(
    int EventConstraints,
    int RegularizedContacts,
    int ScaleProbes,
    int MaximumScaleExponent);

/// <summary>
/// Fits immutable body templates to the exact planar seed, then searches a certified finite
/// dyadic family. Refusal means that family was exhausted; it is intentionally not a global
/// infeasibility claim.
/// </summary>
internal static class PhysicalEmbeddingSeedBuilder
{
    private const string CertifiedPrefix = "Certified physical seed family refused ";
    private const int MaximumBinary32ScaleExponent = 127;
    private const int MaximumDyadicParameterExponent = 149;

    internal static PhysicalEmbeddingSeedResult Build(PhysicalEmbeddingSeedInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);
        OrganicBodyTemplate[] bodies = input.Bodies.OrderBy(body => body.BodyId).ToArray();
        if (input.NodeContent.Count == 0)
            return new PhysicalEmbeddingSeedResult(
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeList<OrganicBodyTemplate>([]),
                input.Embedding,
                new PhysicalEmbeddingSeedCounters(0, 0, 0, 0));
        var bodyByNode = bodies
            .SelectMany(body => body.NodeIndices.Select(node => (node, body)))
            .ToDictionary(item => item.node, item => item.body);

        foreach (OrganicBodyTemplate body in bodies)
            ValidateOrientations(body);

        var fitted = FitTemplates(bodies, input.Embedding.SeedPositions);
        RefuseInvariantFixedContacts(input, bodies, fitted);
        RefuseFixedPrecedence(input, bodyByNode, fitted);
        RefuseFixedIncidentCones(input, bodies, fitted);

        PlanarEdge[] physical = input.Embedding.AcceptedEdges
            .Concat(input.Embedding.ResidualEdges)
            .OrderBy(edge => edge.Id)
            .ToArray();
        Contact[] contacts = CenterlineContacts(input, fitted, physical).ToArray();
        int eventConstraints = CountEventConstraints(input, physical);
        int scaleProbes = 0;
        int maximumScaleExponent = 0;
        Candidate? best = null;
        var regularizedFamily = new List<(IReadOnlyDictionary<int, GraphPoint> Positions, int DirectionIndex)>();

        if (input.NodeClearance.Any(rect => rect.Width >= float.MaxValue / 2f || rect.Height >= float.MaxValue / 2f)
            && HasNodeContact(input, fitted))
            throw Refusal(
                "exhausted finite binary32 scale.",
                bodies.Select(body => body.BodyId),
                Enumerable.Range(0, input.NodeClearance.Count),
                physical.Select(edge => edge.Id));

        ProbeCandidate(fitted, stableDirectionIndex: 0);

        MovableUnit[] units = MovableUnits(bodies).ToArray();
        int directionRadius = Math.Max(1, bodies.Max(body => body.NodeIndices.Count));
        int directionIndex = 0;
        foreach (MovableUnit unit in units)
        {
            foreach ((int Dx, int Dy) direction in RationalDirections(directionRadius))
            {
                directionIndex++;
                if (!AvoidsEveryContactLine(fitted, contacts, unit, direction))
                    continue;

                IReadOnlyDictionary<int, GraphPoint>? previous = null;
                int unchanged = 0;
                for (int parameterExponent = 0; parameterExponent <= MaximumDyadicParameterExponent; parameterExponent++)
                {
                    float parameter = MathF.ScaleB(1f, -parameterExponent);
                    var regularized = Move(fitted, unit, direction, parameter);
                    if (previous is not null && SamePositions(previous, regularized))
                    {
                        unchanged++;
                        if (unchanged == 2)
                            break;
                    }
                    else
                    {
                        unchanged = 0;
                    }
                    previous = regularized;
                    ProbeCandidate(regularized, directionIndex);
                }
            }
        }

        if (best is null)
        {
            foreach ((IReadOnlyDictionary<int, GraphPoint> regularized, int stableDirectionIndex) in regularizedFamily)
            {
                for (int scaleExponent = 1; scaleExponent <= MaximumBinary32ScaleExponent; scaleExponent++)
                {
                    scaleProbes++;
                    maximumScaleExponent = Math.Max(maximumScaleExponent, scaleExponent);
                    if (!TryScale(regularized, bodies, scaleExponent, out IReadOnlyDictionary<int, GraphPoint>? scaled))
                        break;
                    if (!IsExactValid(input, scaled, physical))
                        continue;
                    Candidate candidate = Score(input, scaled, physical, stableDirectionIndex, scaleExponent);
                    if (best is null || candidate.CompareTo(best) < 0)
                        best = candidate;
                    break;
                }
            }
        }

        if (best is null)
        {
            if (input.NodeClearance.Any(rect => rect.Width >= float.MaxValue / 2f || rect.Height >= float.MaxValue / 2f))
                throw Refusal(
                    "exhausted finite binary32 scale.",
                    bodies.Select(body => body.BodyId),
                    Enumerable.Range(0, input.NodeClearance.Count),
                    physical.Select(edge => edge.Id));
            throw Refusal(
                contacts.Length > 0
                    ? "outside the finite exact line-avoidance event family."
                    : "exhausted finite binary32 scale.",
                bodies.Select(body => body.BodyId),
                Enumerable.Range(0, input.NodeClearance.Count),
                physical.Select(edge => edge.Id));
        }

        var frozen = FreezeBodies(bodies, best.Positions);
        var translations = frozen.ToDictionary(
            body => body.BodyId,
            body => best.Positions[body.NodeIndices[0]]);
        return new PhysicalEmbeddingSeedResult(
            OrganicBodyTemplateFactory.FreezeDictionary(best.Positions.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeDictionary(translations.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeList(frozen),
            input.Embedding,
            new PhysicalEmbeddingSeedCounters(
                eventConstraints,
                contacts.Length,
                scaleProbes,
                maximumScaleExponent));

        void ProbeCandidate(IReadOnlyDictionary<int, GraphPoint> regularized, int stableDirectionIndex)
        {
            regularizedFamily.Add((regularized, stableDirectionIndex));
            scaleProbes++;
            if (!IsExactValid(input, regularized, physical))
                return;
            Candidate candidate = Score(input, regularized, physical, stableDirectionIndex, 0);
            if (best is null || candidate.CompareTo(best) < 0)
                best = candidate;
        }
    }

    private static void ValidateInput(PhysicalEmbeddingSeedInput input)
    {
        ArgumentNullException.ThrowIfNull(input.NodeContent);
        ArgumentNullException.ThrowIfNull(input.NodeClearance);
        ArgumentNullException.ThrowIfNull(input.Bodies);
        ArgumentNullException.ThrowIfNull(input.Embedding);
        ArgumentNullException.ThrowIfNull(input.Precedence);
        int count = input.Embedding.SeedPositions.Count;
        if (input.NodeContent.Count != count || input.NodeClearance.Count != count)
            throw new ArgumentException("Content and clearance must contain one rectangle per physical node.", nameof(input));
        if (!float.IsFinite(input.NodeGap) || input.NodeGap < 0f)
            throw new ArgumentOutOfRangeException(nameof(input), "Node gap must be finite and non-negative.");
        if (input.Bodies.Select(body => body.BodyId).Distinct().Count() != input.Bodies.Count
            || input.Bodies.Any(body => body.NodeIndices.Count == 0))
            throw new ArgumentException("Body templates must have unique ids and at least one physical member.", nameof(input));
        int[] members = input.Bodies.SelectMany(body => body.NodeIndices).OrderBy(node => node).ToArray();
        if (!members.SequenceEqual(Enumerable.Range(0, count)))
            throw new ArgumentException("Body templates must partition every physical node exactly once.", nameof(input));
        foreach (GraphRect rect in input.NodeContent.Concat(input.NodeClearance))
            if (!FiniteRect(rect) || rect.Width < 0f || rect.Height < 0f)
                throw new ArgumentException("Physical rectangles must be finite and non-negative.", nameof(input));
    }

    private static void ValidateOrientations(OrganicBodyTemplate body)
    {
        if (body.AllowedOrientations.Count == 0
            || body.AllowedOrientations.Any(orientation => orientation.QuarterTurns is < 0 or > 3))
            throw Refusal(
                "impossible fixed template orientation.", [body.BodyId], body.NodeIndices, []);
        if (body.Policy == OrganicBodyTemplatePolicy.FixedReference
            && body.NodeIndices.Any(node => !body.LocalPositions.ContainsKey(node)))
            throw Refusal(
                "impossible fixed template orientation.", [body.BodyId], body.NodeIndices, []);
    }

    private static IReadOnlyDictionary<int, GraphPoint> FitTemplates(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> seed)
    {
        var result = seed.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (OrganicBodyTemplate body in bodies.Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference))
        {
            double bestError = double.PositiveInfinity;
            int bestIndex = int.MaxValue;
            Dictionary<int, GraphPoint>? best = null;
            for (int orientationIndex = 0; orientationIndex < body.AllowedOrientations.Count; orientationIndex++)
            {
                OrganicTemplateOrientation orientation = body.AllowedOrientations[orientationIndex];
                var transformed = body.NodeIndices.ToDictionary(
                    node => node,
                    node => Transform(body.LocalPositions[node], orientation));
                float templateX = transformed.Values.Average(point => point.X);
                float templateY = transformed.Values.Average(point => point.Y);
                float seedX = body.NodeIndices.Average(node => seed[node].X);
                float seedY = body.NodeIndices.Average(node => seed[node].Y);
                var aligned = transformed.ToDictionary(
                    pair => pair.Key,
                    pair => new GraphPoint(pair.Value.X - templateX + seedX, pair.Value.Y - templateY + seedY));
                double error = body.NodeIndices.Sum(node =>
                {
                    double dx = aligned[node].X - seed[node].X;
                    double dy = aligned[node].Y - seed[node].Y;
                    return (dx * dx) + (dy * dy);
                });
                if (error < bestError || (error == bestError && orientationIndex < bestIndex))
                {
                    bestError = error;
                    bestIndex = orientationIndex;
                    best = aligned;
                }
            }
            foreach (var pair in best!) result[pair.Key] = pair.Value;
        }
        return result;
    }

    private static GraphPoint Transform(GraphPoint point, OrganicTemplateOrientation orientation)
    {
        float x = orientation.Reflected ? -point.X : point.X;
        float y = point.Y;
        return orientation.QuarterTurns switch
        {
            0 => new(x, y),
            1 => new(-y, x),
            2 => new(-x, -y),
            3 => new(y, -x),
            _ => throw new InvalidOperationException(),
        };
    }

    private static void RefuseInvariantFixedContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> fitted)
    {
        foreach (OrganicBodyTemplate body in bodies.Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference))
        {
            for (int first = 0; first < body.NodeIndices.Count; first++)
            for (int second = first + 1; second < body.NodeIndices.Count; second++)
            {
                int a = body.NodeIndices[first];
                int b = body.NodeIndices[second];
                if (!Overlap(Grow(At(input.NodeClearance[a], fitted[a]), input.NodeGap / 2f),
                    Grow(At(input.NodeClearance[b], fitted[b]), input.NodeGap / 2f)))
                    continue;
                int[] edgeIds = input.Embedding.AcceptedEdges.Concat(input.Embedding.ResidualEdges)
                    .Where(edge => (edge.A == a && edge.B == b) || (edge.A == b && edge.B == a))
                    .Select(edge => edge.Id).ToArray();
                throw Refusal("invariant fixed-template contact.", [body.BodyId], [a, b], edgeIds);
            }
        }
    }

    private static void RefuseFixedPrecedence(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, OrganicBodyTemplate> bodyByNode,
        IReadOnlyDictionary<int, GraphPoint> fitted)
    {
        foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
        {
            OrganicBodyTemplate before = bodyByNode[precedence.BeforeNode];
            OrganicBodyTemplate after = bodyByNode[precedence.AfterNode];
            if (before.BodyId != after.BodyId || before.Policy != OrganicBodyTemplatePolicy.FixedReference)
                continue;
            if (Precedes(fitted[precedence.BeforeNode], fitted[precedence.AfterNode]))
                continue;
            throw Refusal(
                "incompatible precedence direction.",
                [before.BodyId], [precedence.BeforeNode, precedence.AfterNode], []);
        }
    }

    private static void RefuseFixedIncidentCones(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> fitted)
    {
        IReadOnlyDictionary<int, PlanarEdge> physical = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in bodies.Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference))
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences.OrderBy(item => item.EdgeId))
        {
            if (!physical.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                continue;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            float dx = fitted[other].X - fitted[incident.MemberNode].X;
            float dy = fitted[other].Y - fitted[incident.MemberNode].Y;
            if (incident.PreferredSides.Any(side => InCone(side, dx, dy)))
                continue;
            throw Refusal(
                "incompatible fixed incident cone.", [body.BodyId], [incident.MemberNode], [incident.EdgeId]);
        }
    }

    private static bool InCone(OrganicTemplateSide side, float dx, float dy) => side switch
    {
        OrganicTemplateSide.Any => true,
        OrganicTemplateSide.Top => dy < 0f && -dy > MathF.Abs(dx),
        OrganicTemplateSide.Right => dx > 0f && dx > MathF.Abs(dy),
        OrganicTemplateSide.Bottom => dy > 0f && dy > MathF.Abs(dx),
        OrganicTemplateSide.Left => dx < 0f && -dx > MathF.Abs(dy),
        _ => false,
    };

    private static IEnumerable<Contact> CenterlineContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical)
    {
        foreach (PlanarEdge edge in physical)
        {
            GraphPoint a = Centre(At(input.NodeContent[edge.A], positions[edge.A]));
            GraphPoint b = Centre(At(input.NodeContent[edge.B], positions[edge.B]));
            for (int node = 0; node < input.NodeClearance.Count; node++)
            {
                if (node == edge.A || node == edge.B)
                    continue;
                GraphPoint c = Centre(At(input.NodeContent[node], positions[node]));
                if (ExactDeterminant(a, b, c) == 0d
                    && GraphGeometry.SegmentIntersectsRect(a, b, At(input.NodeClearance[node], positions[node])))
                    yield return new Contact(edge, node);
            }
        }
    }

    private static int CountEventConstraints(PhysicalEmbeddingSeedInput input, IReadOnlyList<PlanarEdge> physical) =>
        input.Embedding.AcceptedEdges.Count * Math.Max(0, input.NodeContent.Count - 2)
        + input.Embedding.ProtectedFaces.Count
        + input.Precedence.Count
        + input.Bodies.Sum(body => body.IncidentPreferences.Count)
        + (input.NodeClearance.Count * (input.NodeClearance.Count - 1) / 2)
        + physical.Count;

    private static IEnumerable<MovableUnit> MovableUnits(IReadOnlyList<OrganicBodyTemplate> bodies)
    {
        foreach (OrganicBodyTemplate body in bodies)
        {
            if (body.Policy == OrganicBodyTemplatePolicy.FixedReference)
            {
                yield return new MovableUnit(body.BodyId, body.NodeIndices.OrderBy(node => node).ToArray());
                continue;
            }
            yield return new MovableUnit(body.BodyId, body.NodeIndices.OrderBy(node => node).ToArray());
            foreach (int node in body.NodeIndices.OrderBy(node => node))
                yield return new MovableUnit(body.BodyId, [node]);
        }
    }

    private static IEnumerable<(int Dx, int Dy)> RationalDirections(int radius)
    {
        return Enumerable.Range(-radius, (2 * radius) + 1)
            .SelectMany(dx => Enumerable.Range(-radius, (2 * radius) + 1).Select(dy => (Dx: dx, Dy: dy)))
            .Where(direction => direction != (0, 0) && GreatestCommonDivisor(Math.Abs(direction.Dx), Math.Abs(direction.Dy)) == 1)
            .OrderBy(direction => (direction.Dx * direction.Dx) + (direction.Dy * direction.Dy))
            .ThenBy(direction => direction.Dx)
            .ThenBy(direction => direction.Dy);
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    private static bool AvoidsEveryContactLine(
        IReadOnlyDictionary<int, GraphPoint> fitted,
        IReadOnlyList<Contact> contacts,
        MovableUnit unit,
        (int Dx, int Dy) direction)
    {
        if (contacts.Count == 0)
            return true;
        var moved = unit.Nodes.ToHashSet();
        foreach (Contact contact in contacts)
        {
            GraphPoint a = Offset(fitted[contact.Edge.A], moved.Contains(contact.Edge.A), direction, 1f);
            GraphPoint b = Offset(fitted[contact.Edge.B], moved.Contains(contact.Edge.B), direction, 1f);
            GraphPoint c = Offset(fitted[contact.Node], moved.Contains(contact.Node), direction, 1f);
            if (ExactDeterminant(a, b, c) == 0d)
                return false;
        }
        return true;
    }

    private static IReadOnlyDictionary<int, GraphPoint> Move(
        IReadOnlyDictionary<int, GraphPoint> fitted,
        MovableUnit unit,
        (int Dx, int Dy) direction,
        float parameter)
    {
        var moved = unit.Nodes.ToHashSet();
        return fitted.ToDictionary(
            pair => pair.Key,
            pair => Offset(pair.Value, moved.Contains(pair.Key), direction, parameter));
    }

    private static GraphPoint Offset(GraphPoint point, bool moved, (int Dx, int Dy) direction, float parameter) =>
        moved
            ? new GraphPoint(point.X + (direction.Dx * parameter), point.Y + (direction.Dy * parameter))
            : point;

    private static bool TryScale(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        int exponent,
        out IReadOnlyDictionary<int, GraphPoint> scaled)
    {
        if (exponent == 0)
        {
            scaled = positions;
            return true;
        }
        float factor = MathF.ScaleB(1f, exponent);
        var result = new Dictionary<int, GraphPoint>(positions.Count);
        foreach (OrganicBodyTemplate body in bodies)
        {
            int anchor = body.NodeIndices.Min();
            GraphPoint at = positions[anchor];
            GraphPoint scaledAnchor = new(at.X * factor, at.Y * factor);
            if (!Finite(scaledAnchor))
            {
                scaled = null!;
                return false;
            }
            foreach (int node in body.NodeIndices)
            {
                GraphPoint point = body.Policy == OrganicBodyTemplatePolicy.FixedReference
                    ? new GraphPoint(
                        scaledAnchor.X + (positions[node].X - at.X),
                        scaledAnchor.Y + (positions[node].Y - at.Y))
                    : new GraphPoint(positions[node].X * factor, positions[node].Y * factor);
                if (!Finite(point))
                {
                    scaled = null!;
                    return false;
                }
                result[node] = point;
            }
        }
        scaled = result;
        return true;
    }

    private static bool IsExactValid(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical)
    {
        for (int node = 0; node < input.NodeClearance.Count; node++)
            if (!FiniteRect(At(input.NodeContent[node], positions[node]))
                || !FiniteRect(At(input.NodeClearance[node], positions[node])))
                return false;
        foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
            if (!Precedes(positions[precedence.BeforeNode], positions[precedence.AfterNode]))
                return false;

        for (int first = 0; first < input.NodeClearance.Count; first++)
        for (int second = first + 1; second < input.NodeClearance.Count; second++)
        {
            GraphRect a = Grow(At(input.NodeClearance[first], positions[first]), input.NodeGap / 2f);
            GraphRect b = Grow(At(input.NodeClearance[second], positions[second]), input.NodeGap / 2f);
            if (Overlap(a, b))
                return false;
            if (Overlap(At(input.NodeContent[first], positions[first]), At(input.NodeContent[second], positions[second])))
                return false;
        }

        foreach (PlanarEdge edge in physical)
        {
            GraphPoint a = Centre(At(input.NodeContent[edge.A], positions[edge.A]));
            GraphPoint b = Centre(At(input.NodeContent[edge.B], positions[edge.B]));
            for (int node = 0; node < input.NodeClearance.Count; node++)
                if (node != edge.A && node != edge.B
                    && GraphGeometry.SegmentIntersectsRect(a, b, Grow(At(input.NodeClearance[node], positions[node]), input.NodeGap)))
                    return false;
        }

        for (int first = 0; first < input.Embedding.AcceptedEdges.Count; first++)
        for (int second = first + 1; second < input.Embedding.AcceptedEdges.Count; second++)
        {
            PlanarEdge a = input.Embedding.AcceptedEdges[first];
            PlanarEdge b = input.Embedding.AcceptedEdges[second];
            bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
            SegmentIntersectionKind intersection = GraphGeometry.IntersectSegments(
                positions[a.A], positions[a.B], positions[b.A], positions[b.B]);
            if ((!shared && intersection != SegmentIntersectionKind.None)
                || (shared && intersection != SegmentIntersectionKind.SharedEndpoint))
                return false;
        }

        foreach (IReadOnlyList<int> face in input.Embedding.ProtectedFaces)
        {
            int expected = Math.Sign(SignedArea(input.Embedding.SeedPositions, face));
            int actual = Math.Sign(SignedArea(positions, face));
            if (expected == 0 || actual != expected)
                return false;
        }
        if (!RotationMatches(input.Embedding, positions))
            return false;

        IReadOnlyDictionary<int, PlanarEdge> physicalById = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in input.Bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!physicalById.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                return false;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            float dx = positions[other].X - positions[incident.MemberNode].X;
            float dy = positions[other].Y - positions[incident.MemberNode].Y;
            if (!incident.PreferredSides.Any(side => InCone(side, dx, dy)))
                return false;
        }
        return true;
    }

    private static bool HasNodeContact(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        for (int first = 0; first < input.NodeClearance.Count; first++)
        for (int second = first + 1; second < input.NodeClearance.Count; second++)
            if (Overlap(At(input.NodeClearance[first], positions[first]), At(input.NodeClearance[second], positions[second])))
                return true;
        return false;
    }

    private static IReadOnlyDictionary<int, PlanarEdge> PhysicalById(OrganicPhysicalEmbeddingResult embedding)
    {
        var result = new Dictionary<int, PlanarEdge>();
        foreach (PlanarEdge edge in embedding.AcceptedEdges.Concat(embedding.ResidualEdges))
        {
            result[edge.Id] = edge;
            if (!embedding.ParallelEdgeIds.TryGetValue(edge.Id, out IReadOnlyList<int>? copies))
                continue;
            foreach (int copy in copies)
                result[copy] = edge with { Id = copy };
        }
        return result;
    }

    private static bool RotationMatches(
        OrganicPhysicalEmbeddingResult embedding,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        var byId = embedding.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> expected) in embedding.Rotation)
        {
            if (expected.Count < 3)
                continue;
            int[] actual = expected.OrderBy(edgeId =>
            {
                PlanarEdge edge = byId[edgeId];
                int other = edge.A == node ? edge.B : edge.A;
                return Math.Atan2(positions[other].Y - positions[node].Y, positions[other].X - positions[node].X);
            }).ToArray();
            int start = Array.IndexOf(actual, expected[0]);
            for (int offset = 0; offset < actual.Length; offset++)
                if (actual[(start + offset) % actual.Length] != expected[offset])
                    return false;
        }
        return true;
    }

    private static Candidate Score(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical,
        int directionIndex,
        int scaleExponent)
    {
        GraphRect bounds = At(input.NodeClearance[0], positions[0]);
        for (int node = 1; node < input.NodeClearance.Count; node++)
            bounds = bounds.Union(At(input.NodeClearance[node], positions[node]));
        double length = physical.Sum(edge =>
        {
            GraphPoint a = Centre(At(input.NodeContent[edge.A], positions[edge.A]));
            GraphPoint b = Centre(At(input.NodeContent[edge.B], positions[edge.B]));
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        });
        double perturbation = positions.Sum(pair =>
        {
            GraphPoint seed = input.Embedding.SeedPositions[pair.Key];
            double dx = pair.Value.X - seed.X;
            double dy = pair.Value.Y - seed.Y;
            return (dx * dx) + (dy * dy);
        });
        return new Candidate(
            positions.ToDictionary(pair => pair.Key, pair => pair.Value),
            (double)bounds.Width * bounds.Height,
            length,
            perturbation,
            directionIndex,
            scaleExponent);
    }

    private static OrganicBodyTemplate[] FreezeBodies(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        return bodies.Select(body =>
        {
            int[] nodes = body.NodeIndices.OrderBy(node => node).ToArray();
            int anchor = nodes[0];
            var local = nodes.Select(node => new KeyValuePair<int, GraphPoint>(
                node,
                new GraphPoint(positions[node].X - positions[anchor].X, positions[node].Y - positions[anchor].Y)));
            return body with
            {
                NodeIndices = OrganicBodyTemplateFactory.FreezeList(nodes),
                LocalPositions = OrganicBodyTemplateFactory.FreezeDictionary(local),
                AllowedOrientations = OrganicBodyTemplateFactory.FreezeList(body.AllowedOrientations),
                IncidentPreferences = OrganicBodyTemplateFactory.FreezeList(body.IncidentPreferences.OrderBy(item => item.EdgeId)),
                InternalAcceptedEdgeIds = OrganicBodyTemplateFactory.FreezeList(body.InternalAcceptedEdgeIds.Order()),
                InternalResidualEdgeIds = OrganicBodyTemplateFactory.FreezeList(body.InternalResidualEdgeIds.Order()),
                InternalPrecedence = OrganicBodyTemplateFactory.FreezeList(body.InternalPrecedence),
            };
        }).ToArray();
    }

    private static OrganicPlacementException Refusal(
        string reason,
        IEnumerable<int> bodies,
        IEnumerable<int> nodes,
        IEnumerable<int> edges) =>
        new(
            OrganicPlacementStage.PhysicalSeed,
            bodies.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            nodes.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            edges.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            CertifiedPrefix + reason);

    private static bool SamePositions(
        IReadOnlyDictionary<int, GraphPoint> first,
        IReadOnlyDictionary<int, GraphPoint> second) =>
        first.Count == second.Count && first.All(pair => second.TryGetValue(pair.Key, out GraphPoint point) && pair.Value == point);

    private static bool Precedes(GraphPoint before, GraphPoint after) =>
        before.Y < after.Y || (before.Y == after.Y && before.X < after.X);

    private static double SignedArea(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<int> face)
    {
        double twice = 0d;
        for (int index = 0; index < face.Count; index++)
        {
            GraphPoint a = positions[face[index]];
            GraphPoint b = positions[face[(index + 1) % face.Count]];
            twice += ((double)a.X * b.Y) - ((double)a.Y * b.X);
        }
        return twice / 2d;
    }

    private static double ExactDeterminant(GraphPoint a, GraphPoint b, GraphPoint c) =>
        ((double)b.X - a.X) * ((double)c.Y - a.Y)
        - (((double)b.Y - a.Y) * ((double)c.X - a.X));

    private static bool Finite(GraphPoint point) => float.IsFinite(point.X) && float.IsFinite(point.Y);
    private static bool FiniteRect(GraphRect rect) =>
        float.IsFinite(rect.X) && float.IsFinite(rect.Y)
        && float.IsFinite(rect.Width) && float.IsFinite(rect.Height)
        && float.IsFinite(rect.Right) && float.IsFinite(rect.Bottom);
    private static GraphRect At(GraphRect rect, GraphPoint point) =>
        new(rect.X + point.X, rect.Y + point.Y, rect.Width, rect.Height);
    private static GraphPoint Centre(GraphRect rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
    private static GraphRect Grow(GraphRect rect, float amount) =>
        new(rect.X - amount, rect.Y - amount, rect.Width + (2f * amount), rect.Height + (2f * amount));
    private static bool Overlap(GraphRect a, GraphRect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private readonly record struct Contact(PlanarEdge Edge, int Node);
    private sealed record MovableUnit(int BodyId, IReadOnlyList<int> Nodes);

    private sealed record Candidate(
        IReadOnlyDictionary<int, GraphPoint> Positions,
        double Area,
        double EdgeLength,
        double Perturbation,
        int DirectionIndex,
        int ScaleExponent) : IComparable<Candidate>
    {
        public int CompareTo(Candidate? other)
        {
            if (other is null) return -1;
            int compare = Area.CompareTo(other.Area);
            if (compare != 0) return compare;
            compare = EdgeLength.CompareTo(other.EdgeLength);
            if (compare != 0) return compare;
            compare = Perturbation.CompareTo(other.Perturbation);
            if (compare != 0) return compare;
            compare = DirectionIndex.CompareTo(other.DirectionIndex);
            return compare != 0 ? compare : ScaleExponent.CompareTo(other.ScaleExponent);
        }
    }
}
