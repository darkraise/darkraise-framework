namespace Darkraise.Win32UI.Layout.Graph;

using System.Numerics;
using Darkraise.Win32UI.Controls;

internal sealed record OrganicClusterPlacementInput(
    IReadOnlyList<GraphRect> NodeContent,
    IReadOnlyList<GraphRect> NodeClearance,
    IReadOnlyDictionary<int, int> BodyOfNode,
    IReadOnlyDictionary<int, GraphPoint> SeedPositions,
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyList<OrganicPhysicalPrecedence> Precedence,
    IReadOnlyList<IReadOnlyList<int>> ClosedBodyBlocks,
    float NodeGap);

internal sealed record OrganicClusterCompactionCounters(
    int Scales,
    int CandidateMoves,
    int ExactProbes,
    int SpatialCandidates);

internal sealed record OrganicClusterValidationDiagnostics(
    bool IsValid,
    string Failure,
    IReadOnlyList<(int LeftNode, int RightNode)> ContentNodePairs,
    IReadOnlyList<(int LeftNode, int RightNode)> FootprintPairs,
    IReadOnlyList<(int EdgeId, int NodeId)> EdgeNodePairs,
    IReadOnlyList<(int LeftEdge, int RightEdge)> EdgePairs);

internal sealed record OrganicClusterPlacementResult(
    IReadOnlyDictionary<int, GraphPoint> NodePositions,
    OrganicClusterCompactionCounters Counters);

/// <summary>
/// Compacts a valid physical placement by deterministic rigid translations. Broad phases only
/// remove impossible contacts; every reported decision is made by exact binary32-dyadic geometry.
/// </summary>
internal static class OrganicClusterCompactor
{
    private const float Quantum = 1f / 16f;
    private const int MaximumScales = 278;
    private static readonly (float X, float Y)[] Directions =
    [
        (-1f, 0f),
        (0f, -1f),
        (1f, 0f),
        (0f, 1f),
    ];

    internal static OrganicClusterPlacementResult Compact(OrganicClusterPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);
        var current = input.SeedPositions.OrderBy(pair => pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        Work initialWork = default;
        OrganicClusterValidationDiagnostics initial = ValidateCore(input, current, ref initialWork);
        if (!initial.IsValid)
            throw Refusal(input, initial, "Clustered compaction requires an exact-valid physical seed.");

        MoveUnit[] units = BuildUnits(input);
        if (input.NodeContent.Count == 0 || units.Length == 0
            || input.BodyOfNode.Values.Distinct().Count() <= 1)
        {
            return Result(current, new Work
            {
                Scales = 0,
                ExactProbes = initialWork.ExactProbes,
                SpatialCandidates = initialWork.SpatialCandidates,
            });
        }

        float step = InitialStep(input, current);
        Work total = initialWork;
        for (int scale = 0; scale < MaximumScales; scale++)
        {
            total.Scales++;
            bool acceptedScale = false;
            var context = new ScaleContext(input, current);
            var proposals = new List<Proposal>(units.Length * Directions.Length);
            foreach (MoveUnit unit in units)
            {
                for (int directionIndex = 0; directionIndex < Directions.Length; directionIndex++)
                {
                    total.CandidateMoves++;
                    Candidate? snapshot = TryCandidate(input, context, current, unit, directionIndex, step);
                    proposals.Add(new(unit, directionIndex, snapshot?.Objective));
                }
            }

            proposals.Sort();
            var acceptedComponents = new HashSet<int>();
            foreach (Proposal proposal in proposals)
            {
                if (acceptedComponents.Contains(proposal.Unit.StableId))
                    continue;
                Candidate? regenerated = TryCandidate(
                    input, context, current, proposal.Unit, proposal.Direction, step);
                if (regenerated is null)
                    continue;
                Candidate candidate = regenerated.Value;
                Objective baseline = context.Baseline;
                if (candidate.Objective.Area > baseline.Area
                    || candidate.Objective.AcceptedLength > baseline.AcceptedLength
                    || (candidate.Objective.Area >= baseline.Area
                        && candidate.Objective.AcceptedLength >= baseline.AcceptedLength)
                    || !context.IsExactValid(candidate.Unit,
                        new CandidateAccessor(current, candidate.Moved), ref total))
                    continue;

                foreach ((int node, GraphPoint point) in candidate.Moved)
                    current[node] = point;
                context.Accept(candidate);
                acceptedComponents.Add(proposal.Unit.StableId);
                acceptedScale = true;
            }

            if (acceptedScale)
            {
                Work acceptedWork = default;
                OrganicClusterValidationDiagnostics accepted = ValidateCore(input, current, ref acceptedWork);
                total.AddValidation(acceptedWork);
                if (!accepted.IsValid)
                    throw Refusal(input, accepted, "An accepted compaction scale failed the full exact oracle.");
            }

            if (step == Quantum)
                break;
            step = MathF.Max(Quantum, step * 0.5f);
        }

        return Result(current, total);
    }

    private static Candidate? TryCandidate(
        OrganicClusterPlacementInput input,
        ScaleContext context,
        IReadOnlyDictionary<int, GraphPoint> current,
        MoveUnit unit,
        int directionIndex,
        float step)
    {
        if (unit.Nodes.Length == input.NodeContent.Count)
            return null;
        (float ux, float uy) = Directions[directionIndex];
        float dx = ux * step;
        float dy = uy * step;
        if (!float.IsFinite(dx) || !float.IsFinite(dy)
            || !TryMovedPositions(current, unit.Nodes, dx, dy, out Dictionary<int, GraphPoint>? moved)
            || !CandidateGeometryIsFinite(input, moved))
            return null;
        var accessor = new CandidateAccessor(current, moved);
        return new(unit, directionIndex, moved, context.Objective(unit, accessor));
    }

    internal static OrganicClusterValidationDiagnostics Validate(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(positions);
        ValidateInput(input);
        ValidatePositions(input, positions);
        Work ignored = default;
        return ValidateCore(input, positions, ref ignored);
    }

    private static OrganicClusterPlacementResult Result(
        IReadOnlyDictionary<int, GraphPoint> positions,
        Work work) => new(
            new StableDictionary(positions.OrderBy(pair => pair.Key)),
            new OrganicClusterCompactionCounters(
                work.Scales, work.CandidateMoves, work.ExactProbes, work.SpatialCandidates));

    private static OrganicClusterValidationDiagnostics ValidateCore(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        ref Work work)
    {
        ValidatePositions(input, positions);
        var contentPairs = new SortedSet<(int, int)>();
        var footprintPairs = new SortedSet<(int, int)>();
        var edgeNodes = new SortedSet<(int, int)>();
        var edgePairs = new SortedSet<(int, int)>();
        var failures = new SortedSet<string>(StringComparer.Ordinal);
        ExactNumber halfGap = ExactNumber.FromSingle(input.NodeGap).Scale(-1);
        ExactNumber edgeGap = ExactNumber.FromSingle(input.NodeGap);

        ExactRect[] content = new ExactRect[input.NodeContent.Count];
        ExactRect[] clearance = new ExactRect[input.NodeClearance.Count];
        var nodeEntries = new DeterministicAabbIndex<int>.Entry[input.NodeContent.Count];
        for (int node = 0; node < input.NodeContent.Count; node++)
        {
            content[node] = Place(input.NodeContent[node], positions[node], ExactNumber.Zero);
            clearance[node] = Place(input.NodeClearance[node], positions[node], halfGap);
            nodeEntries[node] = new(node, node, DeterministicAabbIndex<int>.Bounds.Enclose(
                content[node].BroadBounds, clearance[node].BroadBounds));
        }
        var nodeIndex = new DeterministicAabbIndex<int>(nodeEntries);
        foreach (var entry in nodeEntries.OrderBy(entry => entry.StableId))
        foreach (var other in nodeIndex.Query(entry.Box))
        {
            if (entry.Value >= other.Value)
                continue;
            work.SpatialCandidates++;
            work.ExactProbes++;
            if (content[entry.Value].Overlaps(content[other.Value]))
                contentPairs.Add((entry.Value, other.Value));
            work.ExactProbes++;
            if (clearance[entry.Value].Overlaps(clearance[other.Value]))
                footprintPairs.Add((entry.Value, other.Value));
        }

        PlanarEdge[] physical = PhysicalEdges(input);
        var clearanceEntries = Enumerable.Range(0, input.NodeClearance.Count)
            .Select(node => new DeterministicAabbIndex<int>.Entry(
                node, node, Place(input.NodeClearance[node], positions[node], edgeGap).BroadBounds))
            .ToArray();
        var clearanceIndex = new DeterministicAabbIndex<int>(clearanceEntries);
        foreach (PlanarEdge edge in physical)
        {
            ExactPoint a = Endpoint(input, positions, edge.A);
            ExactPoint b = Endpoint(input, positions, edge.B);
            foreach (var node in clearanceIndex.Query(SegmentBounds(a, b)))
            {
                if (node.Value == edge.A || node.Value == edge.B)
                    continue;
                work.SpatialCandidates++;
                work.ExactProbes++;
                if (Place(input.NodeClearance[node.Value], positions[node.Value], edgeGap)
                    .IntersectsSegment(a, b))
                    edgeNodes.Add((edge.Id, node.Value));
            }
        }

        var acceptedEntries = input.AcceptedEdges.OrderBy(edge => edge.Id)
            .Select(edge => new DeterministicAabbIndex<PlanarEdge>.Entry(
                edge.Id, edge, EdgeBounds(
                    Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B))))
            .ToArray();
        var acceptedIndex = new DeterministicAabbIndex<PlanarEdge>(acceptedEntries);
        foreach (PlanarEdge edge in input.AcceptedEdges.OrderBy(edge => edge.Id))
        {
            work.ExactProbes++;
            if (SamePoint(Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B)))
            {
                edgePairs.Add((edge.Id, edge.Id));
                failures.Add($"collapsed accepted edge {edge.Id}");
            }
        }
        foreach (var entry in acceptedEntries)
        foreach (var other in acceptedIndex.Query(entry.Box))
        {
            if (entry.Value.Id >= other.Value.Id)
                continue;
            work.SpatialCandidates++;
            work.ExactProbes++;
            if (!AcceptedPairIsValid(input, positions, entry.Value, other.Value))
                edgePairs.Add((entry.Value.Id, other.Value.Id));
        }

        AddInvariantFailures(input, positions, failures, ref work);
        if (contentPairs.Count != 0)
            failures.Add("content node overlap");
        if (footprintPairs.Count != 0)
            failures.Add("clearance footprint overlap");
        if (edgeNodes.Count != 0)
            failures.Add("physical edge intersects a foreign node footprint");
        if (edgePairs.Count != 0)
            failures.Add("accepted physical edges cross or overlap");

        return new(
            failures.Count == 0,
            string.Join("; ", failures),
            contentPairs.ToArray(), footprintPairs.ToArray(), edgeNodes.ToArray(), edgePairs.ToArray());
    }

    private static void AddInvariantFailures(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        SortedSet<string> failures,
        ref Work work)
    {
        var byId = input.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> expected) in input.Rotation.OrderBy(pair => pair.Key))
        {
            if (expected.Count < 3)
                continue;
            work.ExactProbes++;
            ExactPoint centreExact = Endpoint(input, positions, node);
            GraphPoint centre = centreExact.ToGraphPoint();
            var rays = expected.Select(edgeId =>
            {
                PlanarEdge edge = byId[edgeId];
                int other = edge.A == node ? edge.B : edge.A;
                return (edgeId, Endpoint(input, positions, other).ToGraphPoint());
            }).ToArray();
            int[] actual = ExactCyclicRotation.Order(centre, rays);
            if (!CyclicEqual(expected, actual))
                failures.Add($"rotation at node {node}");
        }

        foreach (IReadOnlyList<int> face in input.ProtectedFaces.Select(CanonicalCycle)
            .GroupBy(value => string.Join(',', value), StringComparer.Ordinal)
            .Select(group => (IReadOnlyList<int>)group.First()).OrderBy(value => string.Join(',', value)))
        {
            work.ExactProbes++;
            int expected = AreaSign(input, input.SeedPositions, face);
            int actual = AreaSign(input, positions, face);
            if (expected == 0 || actual != expected)
                failures.Add($"protected face {string.Join(',', face)}");
        }

        foreach (OrganicPhysicalPrecedence precedence in input.Precedence.Distinct()
            .OrderBy(value => value.BeforeNode).ThenBy(value => value.AfterNode))
        {
            work.ExactProbes++;
            ExactPoint before = Endpoint(input, positions, precedence.BeforeNode);
            ExactPoint after = Endpoint(input, positions, precedence.AfterNode);
            if (!Precedes(before, after))
                failures.Add($"precedence {precedence.BeforeNode},{precedence.AfterNode}");
        }

        var bodyGroups = input.BodyOfNode.GroupBy(pair => pair.Value).OrderBy(group => group.Key)
            .Select(group => (Body: group.Key, Nodes: group.Select(pair => pair.Key).Order().ToArray()))
            .ToArray();
        foreach ((int body, int[] nodes) in bodyGroups)
        {
            if (nodes.Length < 2)
                continue;
            ExactPoint expected = Translation(input.SeedPositions, positions, nodes[0]);
            foreach (int node in nodes.Skip(1))
            {
                work.ExactProbes++;
                if (!SamePoint(Translation(input.SeedPositions, positions, node), expected))
                    failures.Add($"rigid body {body}");
            }
        }

        Dictionary<int, int> bodyAnchors = bodyGroups.ToDictionary(
            group => group.Body, group => group.Nodes[0]);
        foreach (MoveUnit component in BuildUnits(input).Where(unit => unit.Bodies.Length > 1))
        {
            int[] anchors = component.Bodies.Select(body => bodyAnchors[body]).ToArray();
            ExactPoint expected = Translation(input.SeedPositions, positions, anchors[0]);
            foreach (int node in anchors.Skip(1))
            {
                work.ExactProbes++;
                if (!SamePoint(Translation(input.SeedPositions, positions, node), expected))
                    failures.Add($"closed block {string.Join(',', component.Bodies)}");
            }
        }
    }

    private sealed class ScaleContext
    {
        private readonly OrganicClusterPlacementInput _input;
        private readonly IReadOnlyDictionary<int, GraphPoint> _current;
        private readonly PlanarEdge[] _physical;
        private readonly Dictionary<int, PlanarEdge> _acceptedById;
        private readonly Dictionary<int, PlanarEdge[]> _incidentByNode;
        private readonly DeterministicAabbIndex<int> _nodeIndex;
        private readonly DeterministicAabbIndex<int> _clearanceIndex;
        private readonly DeterministicAabbIndex<PlanarEdge> _acceptedIndex;
        private readonly DeterministicAabbIndex<PlanarEdge> _physicalIndex;
        private readonly ObjectiveIndex _objective;
        private readonly Dictionary<int, OrganicPhysicalPrecedence[]> _precedenceByNode;
        private readonly IReadOnlyList<int>[] _faces;
        private readonly Dictionary<int, int[]> _faceIdsByNode;

        internal ScaleContext(
            OrganicClusterPlacementInput input,
            IReadOnlyDictionary<int, GraphPoint> current)
        {
            _input = input;
            _current = current;
            _physical = PhysicalEdges(input);
            _acceptedById = input.AcceptedEdges.ToDictionary(edge => edge.Id);
            _incidentByNode = IncidentByNode(input.NodeContent.Count, _physical);
            ExactNumber halfGap = ExactNumber.FromSingle(input.NodeGap).Scale(-1);
            ExactNumber edgeGap = ExactNumber.FromSingle(input.NodeGap);
            var nodes = Enumerable.Range(0, input.NodeContent.Count).Select(node =>
            {
                ExactRect content = Place(input.NodeContent[node], current[node], ExactNumber.Zero);
                ExactRect clearance = Place(input.NodeClearance[node], current[node], halfGap);
                return new DeterministicAabbIndex<int>.Entry(
                    node, node, DeterministicAabbIndex<int>.Bounds.Enclose(
                        content.BroadBounds, clearance.BroadBounds));
            }).ToArray();
            _nodeIndex = new(nodes);
            _clearanceIndex = new(Enumerable.Range(0, input.NodeClearance.Count).Select(node =>
                new DeterministicAabbIndex<int>.Entry(
                    node, node, Place(input.NodeClearance[node], current[node], edgeGap).BroadBounds)));
            _acceptedIndex = EdgeIndex(input, current, input.AcceptedEdges);
            _physicalIndex = EdgeIndex(input, current, _physical);
            _objective = new(input, current, _physical);
            OrganicPhysicalPrecedence[] precedence = input.Precedence.Distinct()
                .OrderBy(value => value.BeforeNode).ThenBy(value => value.AfterNode).ToArray();
            var precedenceLists = Enumerable.Range(0, input.NodeContent.Count)
                .Select(_ => new List<OrganicPhysicalPrecedence>()).ToArray();
            foreach (OrganicPhysicalPrecedence value in precedence)
            {
                precedenceLists[value.BeforeNode].Add(value);
                precedenceLists[value.AfterNode].Add(value);
            }
            _precedenceByNode = Enumerable.Range(0, input.NodeContent.Count)
                .ToDictionary(node => node, node => precedenceLists[node].ToArray());
            _faces = input.ProtectedFaces.Select(CanonicalCycle)
                .GroupBy(face => string.Join(',', face), StringComparer.Ordinal)
                .Select(group => (IReadOnlyList<int>)group.First()).OrderBy(face => string.Join(',', face))
                .ToArray();
            var faceLists = Enumerable.Range(0, input.NodeContent.Count)
                .Select(_ => new List<int>()).ToArray();
            for (int faceId = 0; faceId < _faces.Length; faceId++)
                foreach (int node in _faces[faceId].Distinct().Order())
                    faceLists[node].Add(faceId);
            _faceIdsByNode = Enumerable.Range(0, input.NodeContent.Count)
                .ToDictionary(node => node, node => faceLists[node].ToArray());
        }

        internal Objective Baseline => _objective.Baseline;

        internal Objective Objective(MoveUnit unit, CandidateAccessor positions) =>
            _objective.ForCandidate(unit, positions);

        internal void Accept(Candidate candidate)
        {
            ExactNumber halfGap = ExactNumber.FromSingle(_input.NodeGap).Scale(-1);
            ExactNumber edgeGap = ExactNumber.FromSingle(_input.NodeGap);
            var envelopeEntries = candidate.Unit.Nodes.Select(node =>
            {
                ExactRect content = Place(_input.NodeContent[node], _current[node], ExactNumber.Zero);
                ExactRect clearance = Place(_input.NodeClearance[node], _current[node], halfGap);
                return new DeterministicAabbIndex<int>.Entry(
                    node, node, DeterministicAabbIndex<int>.Bounds.Enclose(
                        content.BroadBounds, clearance.BroadBounds));
            }).ToArray();
            var clearanceEntries = candidate.Unit.Nodes.Select(node =>
                new DeterministicAabbIndex<int>.Entry(
                    node, node, Place(_input.NodeClearance[node], _current[node], edgeGap).BroadBounds));
            PlanarEdge[] affected = candidate.Unit.Nodes.SelectMany(node => _incidentByNode[node])
                .DistinctBy(edge => edge.Id).OrderBy(edge => edge.Id).ToArray();
            PlanarEdge[] accepted = affected.Where(edge => _acceptedById.ContainsKey(edge.Id))
                .OrderBy(edge => edge.Id).ToArray();

            // Materialize and therefore validate every binary32/exact geometry batch before any
            // index is mutated. DeterministicAabbIndex.Update then validates its IDs transactionally.
            DeterministicAabbIndex<int>.Entry[] envelopes = envelopeEntries.ToArray();
            DeterministicAabbIndex<int>.Entry[] clearances = clearanceEntries.ToArray();
            DeterministicAabbIndex<PlanarEdge>.Entry[] physical =
                EdgeEntries(_input, _current, affected).ToArray();
            DeterministicAabbIndex<PlanarEdge>.Entry[] acceptedEntries =
                EdgeEntries(_input, _current, accepted).ToArray();
            _nodeIndex.ValidateUpdate(envelopes);
            _clearanceIndex.ValidateUpdate(clearances);
            _physicalIndex.ValidateUpdate(physical);
            _acceptedIndex.ValidateUpdate(acceptedEntries);
            _nodeIndex.Update(envelopes);
            _clearanceIndex.Update(clearances);
            _physicalIndex.Update(physical);
            _acceptedIndex.Update(acceptedEntries);
            _objective.Accept(candidate.Unit, candidate.Objective);
        }

        internal bool IsExactValid(MoveUnit unit, CandidateAccessor positions, ref Work work)
        {
            var moved = unit.NodeSet;
            ExactNumber halfGap = ExactNumber.FromSingle(_input.NodeGap).Scale(-1);
            ExactNumber edgeGap = ExactNumber.FromSingle(_input.NodeGap);
            var movedContent = new Dictionary<int, ExactRect>();
            var movedClearance = new Dictionary<int, ExactRect>();
            var movedEnvelopeEntries = new List<DeterministicAabbIndex<int>.Entry>();
            foreach (int node in unit.Nodes)
            {
                ExactRect content = Place(_input.NodeContent[node], positions[node], ExactNumber.Zero);
                ExactRect clearance = Place(_input.NodeClearance[node], positions[node], halfGap);
                movedContent.Add(node, content);
                movedClearance.Add(node, clearance);
                movedEnvelopeEntries.Add(new(
                    node, node, DeterministicAabbIndex<int>.Bounds.Enclose(
                        content.BroadBounds, clearance.BroadBounds)));
            }

            var movedEnvelopeIndex = new DeterministicAabbIndex<int>(movedEnvelopeEntries);
            foreach (int node in unit.Nodes)
            {
                var bounds = DeterministicAabbIndex<int>.Bounds.Enclose(
                    movedContent[node].BroadBounds, movedClearance[node].BroadBounds);
                foreach (var other in movedEnvelopeIndex.Query(bounds))
                {
                    if (other.Value <= node)
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (movedContent[node].Overlaps(movedContent[other.Value]))
                        return false;
                    work.ExactProbes++;
                    if (movedClearance[node].Overlaps(movedClearance[other.Value]))
                        return false;
                }
            }

            foreach (int node in unit.Nodes)
            {
                ExactRect content = movedContent[node];
                ExactRect clearance = movedClearance[node];
                var candidates = new SortedSet<int>();
                foreach (var other in _nodeIndex.Query(
                    DeterministicAabbIndex<int>.Bounds.Enclose(content.BroadBounds, clearance.BroadBounds)))
                    candidates.Add(other.Value);
                foreach (int other in candidates)
                {
                    if (other == node || moved.Contains(other))
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (content.Overlaps(Place(
                        _input.NodeContent[other], positions[other], ExactNumber.Zero)))
                        return false;
                    work.ExactProbes++;
                    if (clearance.Overlaps(Place(
                        _input.NodeClearance[other], positions[other], halfGap)))
                        return false;
                }
            }

            PlanarEdge[] affectedPhysical = unit.Nodes.SelectMany(node => _incidentByNode[node])
                .DistinctBy(edge => edge.Id).OrderBy(edge => edge.Id).ToArray();
            var affectedPhysicalIds = affectedPhysical.Select(edge => edge.Id).ToHashSet();

            var movedFootprints = new DeterministicAabbIndex<int>(unit.Nodes.Order().Select(node =>
                new DeterministicAabbIndex<int>.Entry(
                    node, node, Place(_input.NodeClearance[node], positions[node], edgeGap).BroadBounds)));
            foreach (PlanarEdge edge in affectedPhysical)
            {
                ExactPoint a = Endpoint(_input, positions, edge.A);
                ExactPoint b = Endpoint(_input, positions, edge.B);
                foreach (var node in _clearanceIndex.Query(SegmentBounds(a, b)))
                {
                    if (node.Value == edge.A || node.Value == edge.B || moved.Contains(node.Value))
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (Place(_input.NodeClearance[node.Value], positions[node.Value], edgeGap)
                        .IntersectsSegment(a, b))
                        return false;
                }

                // The scale-start index contains stale boxes for moved nodes. Check the complete
                // moved-node/boundary-edge relation in a candidate-local index; only true endpoints
                // are exempt, never every node that happens to move in the same component.
                foreach (var node in movedFootprints.Query(SegmentBounds(a, b)))
                {
                    if (node.Value == edge.A || node.Value == edge.B)
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (Place(_input.NodeClearance[node.Value], positions[node.Value], edgeGap)
                        .IntersectsSegment(a, b))
                        return false;
                }
            }
            foreach (int node in unit.Nodes)
            {
                ExactRect footprint = Place(_input.NodeClearance[node], positions[node], edgeGap);
                foreach (var entry in _physicalIndex.Query(EdgeBounds(footprint.BroadBounds)))
                {
                    PlanarEdge edge = entry.Value;
                    if (affectedPhysicalIds.Contains(edge.Id) || edge.A == node || edge.B == node)
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (footprint.IntersectsSegment(
                        Endpoint(_input, positions, edge.A), Endpoint(_input, positions, edge.B)))
                        return false;
                }
            }

            PlanarEdge[] affectedAccepted = affectedPhysical
                .Where(edge => _acceptedById.ContainsKey(edge.Id)).ToArray();
            foreach (PlanarEdge edge in affectedAccepted)
            {
                work.ExactProbes++;
                if (SamePoint(
                    Endpoint(_input, positions, edge.A), Endpoint(_input, positions, edge.B)))
                    return false;
            }
            var checkedPairs = new HashSet<(int, int)>();
            foreach (PlanarEdge edge in affectedAccepted)
            {
                var bounds = EdgeBounds(
                    Endpoint(_input, positions, edge.A), Endpoint(_input, positions, edge.B));
                foreach (var otherEntry in _acceptedIndex.Query(bounds))
                {
                    PlanarEdge other = otherEntry.Value;
                    int left = Math.Min(edge.Id, other.Id);
                    int right = Math.Max(edge.Id, other.Id);
                    if (left == right || !checkedPairs.Add((left, right)))
                        continue;
                    work.SpatialCandidates++;
                    work.ExactProbes++;
                    if (!AcceptedPairIsValid(_input, positions, edge, other))
                        return false;
                }
            }
            PlanarEdge[] boundaryAccepted = affectedAccepted
                .Where(edge => moved.Contains(edge.A) ^ moved.Contains(edge.B)).ToArray();
            foreach (PlanarEdge a in boundaryAccepted)
            foreach (PlanarEdge b in affectedAccepted)
            {
                int left = Math.Min(a.Id, b.Id);
                int right = Math.Max(a.Id, b.Id);
                if (left == right || !checkedPairs.Add((left, right)))
                    continue;
                var firstBounds = EdgeBounds(
                    Endpoint(_input, positions, a.A), Endpoint(_input, positions, a.B));
                var secondBounds = EdgeBounds(
                    Endpoint(_input, positions, b.A), Endpoint(_input, positions, b.B));
                if (!firstBounds.Intersects(secondBounds))
                    continue;
                work.SpatialCandidates++;
                work.ExactProbes++;
                if (!AcceptedPairIsValid(_input, positions, a, b))
                    return false;
            }

            OrganicPhysicalPrecedence[] affectedPrecedence = unit.Nodes
                .SelectMany(node => _precedenceByNode[node]).Distinct()
                .OrderBy(value => value.BeforeNode).ThenBy(value => value.AfterNode).ToArray();
            foreach (OrganicPhysicalPrecedence precedence in affectedPrecedence)
            {
                work.ExactProbes++;
                if (!Precedes(
                    Endpoint(_input, positions, precedence.BeforeNode),
                    Endpoint(_input, positions, precedence.AfterNode)))
                    return false;
            }
            int[] affectedFaces = unit.Nodes.SelectMany(node => _faceIdsByNode[node])
                .Distinct().Order().ToArray();
            foreach (int faceId in affectedFaces)
            {
                IReadOnlyList<int> face = _faces[faceId];
                work.ExactProbes++;
                if (AreaSign(_input, positions, face) != AreaSign(_input, _input.SeedPositions, face))
                    return false;
            }
            int[] rotationNodes = affectedAccepted.SelectMany(edge => new[] { edge.A, edge.B })
                .Distinct().Order().ToArray();
            foreach (int node in rotationNodes)
            {
                IReadOnlyList<int> expected = _input.Rotation[node];
                if (expected.Count < 3)
                    continue;
                work.ExactProbes++;
                GraphPoint centre = Endpoint(_input, positions, node).ToGraphPoint();
                int[] actual = ExactCyclicRotation.Order(centre, expected.Select(edgeId =>
                {
                    PlanarEdge edge = _acceptedById[edgeId];
                    int other = edge.A == node ? edge.B : edge.A;
                    return (edgeId, Endpoint(_input, positions, other).ToGraphPoint());
                }).ToArray());
                if (!CyclicEqual(expected, actual))
                    return false;
            }
            return true;
        }

    }

    private sealed class ObjectiveIndex
    {
        private readonly OrganicClusterPlacementInput _input;
        private readonly IReadOnlyDictionary<int, GraphPoint> _current;
        private readonly PlanarEdge[] _physical;
        private readonly HashSet<int> _acceptedIds;
        private readonly Dictionary<int, PlanarEdge[]> _incidentByNode;
        private readonly BoundsValue[] _bounds;
        private readonly SortedSet<AxisValue> _left = [];
        private readonly SortedSet<AxisValue> _top = [];
        private readonly SortedSet<AxisValue> _right = [];
        private readonly SortedSet<AxisValue> _bottom = [];

        internal ObjectiveIndex(
            OrganicClusterPlacementInput input,
            IReadOnlyDictionary<int, GraphPoint> current,
            PlanarEdge[] physical)
        {
            _input = input;
            _current = current;
            _physical = physical;
            _acceptedIds = input.AcceptedEdges.Select(edge => edge.Id).ToHashSet();
            _incidentByNode = IncidentByNode(input.NodeContent.Count, physical);
            _bounds = Enumerable.Range(0, input.NodeClearance.Count)
                .Select(node => BoundsValue.From(Place(
                    input.NodeClearance[node], current[node], ExactNumber.Zero), node)).ToArray();
            foreach (BoundsValue bounds in _bounds)
                Add(bounds);
            Baseline = CalculateBaseline();
        }

        internal Objective Baseline { get; private set; }

        internal Objective ForCandidate(
            MoveUnit unit,
            CandidateAccessor positions)
        {
            BoundsValue[] moved = unit.Nodes.Select(node => BoundsValue.From(
                Place(_input.NodeClearance[node], positions[node], ExactNumber.Zero), node)).ToArray();
            ExactNumber left = Minimum(Extreme(_left, unit.NodeSet, true), moved.Select(value => value.Left));
            ExactNumber top = Minimum(Extreme(_top, unit.NodeSet, true), moved.Select(value => value.Top));
            ExactNumber right = Maximum(Extreme(_right, unit.NodeSet, false), moved.Select(value => value.Right));
            ExactNumber bottom = Maximum(Extreme(_bottom, unit.NodeSet, false), moved.Select(value => value.Bottom));
            ExactNumber area = (right - left) * (bottom - top);
            PlanarEdge[] affected = unit.Nodes.SelectMany(node => _incidentByNode[node])
                .DistinctBy(edge => edge.Id).OrderBy(edge => edge.Id).ToArray();
            double accepted = Baseline.AcceptedLength;
            double total = Baseline.TotalLength;
            foreach (PlanarEdge edge in affected)
            {
                double before = EdgeLength(_input, _current, edge);
                double after = EdgeLength(_input, positions, edge);
                total += after - before;
                if (_acceptedIds.Contains(edge.Id))
                    accepted += after - before;
            }
            return new(area, accepted, total);
        }

        internal void Accept(MoveUnit unit, Objective objective)
        {
            foreach (int node in unit.Nodes.Order())
            {
                Remove(_bounds[node]);
                _bounds[node] = BoundsValue.From(Place(
                    _input.NodeClearance[node], _current[node], ExactNumber.Zero), node);
                Add(_bounds[node]);
            }
            Baseline = objective;
        }

        private Objective CalculateBaseline()
        {
            ExactNumber left = _bounds.Select(value => value.Left).Min();
            ExactNumber top = _bounds.Select(value => value.Top).Min();
            ExactNumber right = _bounds.Select(value => value.Right).Max();
            ExactNumber bottom = _bounds.Select(value => value.Bottom).Max();
            double accepted = 0d;
            foreach (PlanarEdge edge in _input.AcceptedEdges.OrderBy(edge => edge.Id))
                accepted += EdgeLength(_input, _current, edge);
            double total = 0d;
            foreach (PlanarEdge edge in _physical.OrderBy(edge => edge.Id))
                total += EdgeLength(_input, _current, edge);
            return new((right - left) * (bottom - top), accepted, total);
        }

        private static ExactNumber? Extreme(
            SortedSet<AxisValue> values,
            HashSet<int> excluded,
            bool minimum)
        {
            IEnumerable<AxisValue> ordered = minimum ? values : values.Reverse();
            foreach (AxisValue value in ordered)
            {
                if (excluded.Contains(value.Node))
                    continue;
                return value.Value;
            }
            return null;
        }

        private void Add(BoundsValue value)
        {
            _left.Add(new(value.Left, value.Node));
            _top.Add(new(value.Top, value.Node));
            _right.Add(new(value.Right, value.Node));
            _bottom.Add(new(value.Bottom, value.Node));
        }

        private void Remove(BoundsValue value)
        {
            _left.Remove(new(value.Left, value.Node));
            _top.Remove(new(value.Top, value.Node));
            _right.Remove(new(value.Right, value.Node));
            _bottom.Remove(new(value.Bottom, value.Node));
        }

        private static ExactNumber Minimum(ExactNumber? fixedValue, IEnumerable<ExactNumber> dynamic)
        {
            ExactNumber value = dynamic.Min();
            return fixedValue is not null && fixedValue.Value < value ? fixedValue.Value : value;
        }

        private static ExactNumber Maximum(ExactNumber? fixedValue, IEnumerable<ExactNumber> dynamic)
        {
            ExactNumber value = dynamic.Max();
            return fixedValue is not null && fixedValue.Value > value ? fixedValue.Value : value;
        }
    }

    private static MoveUnit[] BuildUnits(OrganicClusterPlacementInput input)
    {
        int[] bodies = input.BodyOfNode.Values.Distinct().Order().ToArray();
        var parent = bodies.ToDictionary(body => body, body => body);
        int Find(int body)
        {
            int root = body;
            while (parent[root] != root)
                root = parent[root];
            while (parent[body] != body)
            {
                int next = parent[body];
                parent[body] = root;
                body = next;
            }
            return root;
        }
        void Union(int left, int right)
        {
            int a = Find(left);
            int b = Find(right);
            if (a == b)
                return;
            int low = Math.Min(a, b);
            int high = Math.Max(a, b);
            parent[high] = low;
        }

        foreach (int[] block in input.ClosedBodyBlocks
            .Select(block => block.Distinct().Order().ToArray())
            .OrderBy(block => block[0]).ThenBy(block => block.Length)
            .ThenBy(block => string.Join(',', block)))
        {
            for (int index = 1; index < block.Length; index++)
                Union(block[0], block[index]);
        }

        Dictionary<int, int[]> nodesByBody = input.BodyOfNode.GroupBy(pair => pair.Value)
            .ToDictionary(group => group.Key, group => group.Select(pair => pair.Key).Order().ToArray());
        return bodies.GroupBy(Find).Select(group => group.Order().ToArray())
            .Select(component => new MoveUnit(
                component[0], component,
                component.SelectMany(body => nodesByBody[body]).Order().ToArray()))
            .OrderBy(unit => unit.StableId).ToArray();
    }

    private static float InitialStep(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        if (input.NodeClearance.Count == 0)
            return Quantum;
        ExactRect[] rects = Enumerable.Range(0, input.NodeClearance.Count)
            .Select(node => Place(input.NodeClearance[node], positions[node], ExactNumber.Zero)).ToArray();
        double extent = Math.Max(
            rects.Max(rect => rect.Right.ToDouble()) - rects.Min(rect => rect.Left.ToDouble()),
            rects.Max(rect => rect.Bottom.ToDouble()) - rects.Min(rect => rect.Top.ToDouble()));
        extent = Math.Max(extent, Quantum);
        int exponent = Math.ILogB(extent);
        double candidate = Math.ScaleB(1d, exponent);
        if (candidate < extent)
            candidate *= 2d;
        if (!double.IsFinite(candidate) || candidate > MathF.ScaleB(1f, 127))
            candidate = MathF.ScaleB(1f, 127);
        return (float)candidate;
    }

    private static OrganicPlacementException Refusal(
        OrganicClusterPlacementInput input,
        OrganicClusterValidationDiagnostics diagnostics,
        string message)
    {
        var nodes = new SortedSet<int>();
        var edges = new SortedSet<int>();
        foreach ((int left, int right) in diagnostics.ContentNodePairs.Concat(diagnostics.FootprintPairs))
        {
            nodes.Add(left);
            nodes.Add(right);
        }
        foreach ((int edge, int node) in diagnostics.EdgeNodePairs)
        {
            edges.Add(edge);
            nodes.Add(node);
            PlanarEdge physical = PhysicalEdges(input).Single(value => value.Id == edge);
            nodes.Add(physical.A);
            nodes.Add(physical.B);
        }
        foreach ((int left, int right) in diagnostics.EdgePairs)
        {
            edges.Add(left);
            edges.Add(right);
            foreach (PlanarEdge edge in input.AcceptedEdges.Where(value => value.Id == left || value.Id == right))
            {
                nodes.Add(edge.A);
                nodes.Add(edge.B);
            }
        }
        foreach (string failure in diagnostics.Failure.Split("; ", StringSplitOptions.RemoveEmptyEntries))
        {
            if (failure.StartsWith("rotation at node ", StringComparison.Ordinal)
                && int.TryParse(failure[17..], out int rotationNode))
            {
                nodes.Add(rotationNode);
                foreach (PlanarEdge edge in input.AcceptedEdges.Where(
                    edge => edge.A == rotationNode || edge.B == rotationNode))
                    edges.Add(edge.Id);
            }
            else if (failure.StartsWith("precedence ", StringComparison.Ordinal))
            {
                foreach (string value in failure[11..].Split(','))
                    if (int.TryParse(value, out int node)) nodes.Add(node);
            }
            else if (failure.StartsWith("protected face ", StringComparison.Ordinal))
            {
                int[] faceNodes = failure[15..].Split(',')
                    .Select(value => int.Parse(value, System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray();
                nodes.UnionWith(faceNodes);
                var faceSet = faceNodes.ToHashSet();
                foreach (PlanarEdge edge in input.AcceptedEdges.Where(
                    edge => faceSet.Contains(edge.A) && faceSet.Contains(edge.B)))
                    edges.Add(edge.Id);
            }
            else if (failure.StartsWith("rigid body ", StringComparison.Ordinal)
                && int.TryParse(failure[11..], out int body))
                nodes.UnionWith(input.BodyOfNode.Where(pair => pair.Value == body).Select(pair => pair.Key));
            else if (failure.StartsWith("closed block ", StringComparison.Ordinal))
            {
                int[] blockBodies = failure[13..].Split(',')
                    .Select(value => int.Parse(value, System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray();
                nodes.UnionWith(input.BodyOfNode.Where(pair => blockBodies.Contains(pair.Value))
                    .Select(pair => pair.Key));
            }
        }
        if (nodes.Count == 0)
            nodes.UnionWith(input.BodyOfNode.Keys);
        return new(
            OrganicPlacementStage.ClusteredCompaction,
            nodes.Select(node => input.BodyOfNode[node]).Distinct().Select(Invariant),
            nodes.Select(Invariant),
            edges.Select(Invariant),
            $"{message} {diagnostics.Failure}".Trim());
    }

    private static void ValidateInput(OrganicClusterPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input.NodeContent);
        ArgumentNullException.ThrowIfNull(input.NodeClearance);
        ArgumentNullException.ThrowIfNull(input.BodyOfNode);
        ArgumentNullException.ThrowIfNull(input.SeedPositions);
        ArgumentNullException.ThrowIfNull(input.AcceptedEdges);
        ArgumentNullException.ThrowIfNull(input.ResidualEdges);
        ArgumentNullException.ThrowIfNull(input.Rotation);
        ArgumentNullException.ThrowIfNull(input.ProtectedFaces);
        ArgumentNullException.ThrowIfNull(input.Precedence);
        ArgumentNullException.ThrowIfNull(input.ClosedBodyBlocks);
        int count = input.NodeContent.Count;
        if (input.NodeClearance.Count != count
            || input.BodyOfNode.Count != count
            || input.SeedPositions.Count != count
            || Enumerable.Range(0, count).Any(node => !input.BodyOfNode.ContainsKey(node)
                || !input.SeedPositions.ContainsKey(node)))
            throw InputRefusal(input, "Node rectangles, membership, and seed keys must name the same dense node range.");
        if (!float.IsFinite(input.NodeGap) || input.NodeGap < 0f)
            throw InputRefusal(input, "Node gap must be finite and non-negative.");
        for (int node = 0; node < count; node++)
        {
            ValidateRect(input, input.NodeContent[node], node, "content");
            ValidateRect(input, input.NodeClearance[node], node, "clearance");
            GraphPoint seed = input.SeedPositions[node];
            if (!PlacedGeometryIsFinite(input.NodeContent[node], seed, requireCentre: true)
                || !PlacedGeometryIsFinite(input.NodeClearance[node], seed, requireCentre: false))
                throw NodeRefusal(input, node,
                    $"Node {node} has a non-finite translated rectangle endpoint or content centre.");
        }
        ValidatePositions(input, input.SeedPositions);
        PlanarEdge[] physical = PhysicalEdges(input);
        if (physical.Select(edge => edge.Id).Distinct().Count() != physical.Length
            || physical.Any(edge => edge.A == edge.B || (uint)edge.A >= (uint)count || (uint)edge.B >= (uint)count))
            throw InputRefusal(input, "Physical edges require unique IDs and two distinct valid endpoints.");
        var acceptedById = input.AcceptedEdges.ToDictionary(edge => edge.Id);
        if (input.Rotation.Count != count)
            throw InputRefusal(input, "Rotation must name every physical node.");
        for (int node = 0; node < count; node++)
        {
            if (!input.Rotation.TryGetValue(node, out IReadOnlyList<int>? around) || around is null)
                throw InputRefusal(input, $"Rotation at node {node} is missing.");
            int[] incident = input.AcceptedEdges.Where(edge => edge.A == node || edge.B == node)
                .Select(edge => edge.Id).Order().ToArray();
            if (!around.Order().SequenceEqual(incident) || around.Distinct().Count() != around.Count
                || around.Any(id => !acceptedById.ContainsKey(id)))
                throw InputRefusal(input, $"Rotation at node {node} must name each accepted incident edge once.");
        }
        if (input.ProtectedFaces.Any(face => face.Count < 3 || face.Any(node => (uint)node >= (uint)count))
            || input.Precedence.Any(value => (uint)value.BeforeNode >= (uint)count
                || (uint)value.AfterNode >= (uint)count || value.BeforeNode == value.AfterNode))
            throw InputRefusal(input, "Protected faces and precedence must use valid physical nodes.");
        int[] bodies = input.BodyOfNode.Values.Distinct().Order().ToArray();
        if (input.ClosedBodyBlocks.Any(block => block.Count < 2
            || block.Distinct().Count() != block.Count || block.Any(body => !bodies.Contains(body))))
            throw InputRefusal(input, "Closed blocks must contain at least two distinct known bodies.");
    }

    private static void ValidateRect(
        OrganicClusterPlacementInput input,
        GraphRect rect,
        int node,
        string kind)
    {
        if (!float.IsFinite(rect.X) || !float.IsFinite(rect.Y)
            || !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height)
            || rect.Width < 0f || rect.Height < 0f)
            throw NodeRefusal(input, node, $"Node {node} has an invalid {kind} rectangle.");
    }

    private static void ValidatePositions(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        int count = input.NodeContent.Count;
        int[] invalid = Enumerable.Range(0, count).Where(node =>
            !positions.TryGetValue(node, out GraphPoint point) || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
            .Concat(positions.Keys.Where(node => (uint)node >= (uint)count)).Distinct().Order().ToArray();
        if (positions.Count != count || invalid.Length != 0)
            throw new OrganicPlacementException(
                OrganicPlacementStage.ClusteredCompaction,
                invalid.Where(input.BodyOfNode.ContainsKey).Select(node => input.BodyOfNode[node]).Select(Invariant),
                invalid.Select(Invariant), [],
                "Positions must exactly name every node with finite binary32 coordinates.");
    }

    private static OrganicPlacementException InputRefusal(
        OrganicClusterPlacementInput input,
        string message) => new(
            OrganicPlacementStage.ClusteredCompaction,
            input.BodyOfNode?.Values.Select(Invariant),
            input.BodyOfNode?.Keys.Select(Invariant),
            [],
            message);

    private static OrganicPlacementException NodeRefusal(
        OrganicClusterPlacementInput input,
        int node,
        string message) => new(
            OrganicPlacementStage.ClusteredCompaction,
            input.BodyOfNode.TryGetValue(node, out int body) ? [Invariant(body)] : [],
            [Invariant(node)], [], message);

    private static ExactRect Place(GraphRect rect, GraphPoint position, ExactNumber grow)
    {
        float left = rect.X + position.X;
        float top = rect.Y + position.Y;
        float right = left + rect.Width;
        float bottom = top + rect.Height;
        if (!float.IsFinite(left) || !float.IsFinite(top)
            || !float.IsFinite(right) || !float.IsFinite(bottom))
            throw new OrganicPlacementException(
                OrganicPlacementStage.ClusteredCompaction, [], [], [],
                "Placed node rectangle has a non-finite binary32 endpoint.");
        return new(
            ExactNumber.FromSingle(left) - grow,
            ExactNumber.FromSingle(top) - grow,
            ExactNumber.FromSingle(right) + grow,
            ExactNumber.FromSingle(bottom) + grow);
    }

    private static ExactPoint Endpoint(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        int node)
    {
        GraphRect rect = input.NodeContent[node];
        GraphPoint position = positions[node];
        float left = rect.X + position.X;
        float top = rect.Y + position.Y;
        float x = left + (rect.Width / 2f);
        float y = top + (rect.Height / 2f);
        if (!float.IsFinite(x) || !float.IsFinite(y))
            throw InputRefusal(input, $"Node {node} has a non-finite translated content centre.");
        return ExactPoint.From(new GraphPoint(x, y));
    }

    private static ExactPoint Endpoint(
        OrganicClusterPlacementInput input,
        CandidateAccessor positions,
        int node) => Endpoint(input, (IReadOnlyDictionary<int, GraphPoint>)positions, node);

    private static DeterministicAabbIndex<PlanarEdge> EdgeIndex(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges) => new(EdgeEntries(input, positions, edges));

    private static IEnumerable<DeterministicAabbIndex<PlanarEdge>.Entry> EdgeEntries(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges) => edges.OrderBy(edge => edge.Id).Select(edge =>
            new DeterministicAabbIndex<PlanarEdge>.Entry(
                edge.Id, edge, EdgeBounds(
                    Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B))));

    private static DeterministicAabbIndex<int>.Bounds SegmentBounds(ExactPoint a, ExactPoint b) => new(
        Math.Min(a.X.ToDouble(), b.X.ToDouble()), Math.Min(a.Y.ToDouble(), b.Y.ToDouble()),
        Math.Max(a.X.ToDouble(), b.X.ToDouble()), Math.Max(a.Y.ToDouble(), b.Y.ToDouble()));

    private static DeterministicAabbIndex<PlanarEdge>.Bounds EdgeBounds(ExactPoint a, ExactPoint b) => new(
        Math.Min(a.X.ToDouble(), b.X.ToDouble()), Math.Min(a.Y.ToDouble(), b.Y.ToDouble()),
        Math.Max(a.X.ToDouble(), b.X.ToDouble()), Math.Max(a.Y.ToDouble(), b.Y.ToDouble()));

    private static DeterministicAabbIndex<PlanarEdge>.Bounds EdgeBounds(
        DeterministicAabbIndex<int>.Bounds bounds) => new(
            bounds.MinX, bounds.MinY, bounds.MaxX, bounds.MaxY);

    private static bool AcceptedPairIsValid(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        PlanarEdge first,
        PlanarEdge second)
    {
        ContactKind contact = SegmentContact(
            Endpoint(input, positions, first.A), Endpoint(input, positions, first.B),
            Endpoint(input, positions, second.A), Endpoint(input, positions, second.B));
        bool shared = first.A == second.A || first.A == second.B || first.B == second.A || first.B == second.B;
        return shared ? contact is ContactKind.None or ContactKind.Point : contact == ContactKind.None;
    }

    private static bool AcceptedPairIsValid(
        OrganicClusterPlacementInput input,
        CandidateAccessor positions,
        PlanarEdge first,
        PlanarEdge second) => AcceptedPairIsValid(
            input, (IReadOnlyDictionary<int, GraphPoint>)positions, first, second);

    private static int AreaSign(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> face)
    {
        ExactNumber area = ExactNumber.Zero;
        for (int index = 0; index < face.Count; index++)
        {
            ExactPoint a = Endpoint(input, positions, face[index]);
            ExactPoint b = Endpoint(input, positions, face[(index + 1) % face.Count]);
            area += (a.X * b.Y) - (a.Y * b.X);
        }
        return area.Sign;
    }

    private static int AreaSign(
        OrganicClusterPlacementInput input,
        CandidateAccessor positions,
        IReadOnlyList<int> face) => AreaSign(input, (IReadOnlyDictionary<int, GraphPoint>)positions, face);

    private static bool Precedes(ExactPoint before, ExactPoint after) =>
        before.Y < after.Y || (before.Y == after.Y && before.X < after.X);

    private static bool SamePoint(ExactPoint first, ExactPoint second) =>
        first.X.CompareTo(second.X) == 0 && first.Y.CompareTo(second.Y) == 0;

    private static ExactPoint Translation(
        IReadOnlyDictionary<int, GraphPoint> seed,
        IReadOnlyDictionary<int, GraphPoint> positions,
        int node) => new(
            ExactNumber.FromSingle(positions[node].X) - ExactNumber.FromSingle(seed[node].X),
            ExactNumber.FromSingle(positions[node].Y) - ExactNumber.FromSingle(seed[node].Y));

    private static bool CyclicEqual(IReadOnlyList<int> expected, IReadOnlyList<int> actual)
    {
        if (expected.Count != actual.Count)
            return false;
        for (int start = 0; start < actual.Count; start++)
        {
            bool equal = true;
            for (int index = 0; index < expected.Count; index++)
                equal &= expected[index] == actual[(start + index) % actual.Count];
            if (equal)
                return true;
        }
        return expected.Count == 0;
    }

    private static int[] CanonicalCycle(IReadOnlyList<int> cycle)
    {
        if (cycle.Count == 0)
            return [];
        int start = 0;
        for (int index = 1; index < cycle.Count; index++)
            if (cycle[index] < cycle[start])
                start = index;
        return Enumerable.Range(0, cycle.Count)
            .Select(offset => cycle[(start + offset) % cycle.Count]).ToArray();
    }

    private static PlanarEdge[] PhysicalEdges(OrganicClusterPlacementInput input) =>
        input.AcceptedEdges.Concat(input.ResidualEdges).OrderBy(edge => edge.Id).ToArray();

    private static Dictionary<int, PlanarEdge[]> IncidentByNode(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges)
    {
        var lists = Enumerable.Range(0, nodeCount).Select(_ => new List<PlanarEdge>()).ToArray();
        foreach (PlanarEdge edge in edges.OrderBy(edge => edge.Id))
        {
            lists[edge.A].Add(edge);
            lists[edge.B].Add(edge);
        }
        return Enumerable.Range(0, nodeCount).ToDictionary(node => node, node => lists[node].ToArray());
    }

    internal static bool TryMovedPositions(
        IReadOnlyDictionary<int, GraphPoint> current,
        int[] nodes,
        float dx,
        float dy,
        out Dictionary<int, GraphPoint> moved)
    {
        moved = new(nodes.Length);
        ExactPoint? realizedTranslation = null;
        foreach (int node in nodes)
        {
            GraphPoint point = current[node];
            var next = new GraphPoint(point.X + dx, point.Y + dy);
            if (!float.IsFinite(next.X) || !float.IsFinite(next.Y))
            {
                moved.Clear();
                return false;
            }
            var realized = new ExactPoint(
                ExactNumber.FromSingle(next.X) - ExactNumber.FromSingle(point.X),
                ExactNumber.FromSingle(next.Y) - ExactNumber.FromSingle(point.Y));
            if (realizedTranslation is not null && !SamePoint(realizedTranslation.Value, realized))
            {
                moved.Clear();
                return false;
            }
            realizedTranslation = realized;
            moved[node] = next;
        }
        if (moved.Any(pair => pair.Value != current[pair.Key]))
            return true;
        moved.Clear();
        return false;
    }

    private static bool CandidateGeometryIsFinite(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> moved)
    {
        foreach ((int node, GraphPoint position) in moved.OrderBy(pair => pair.Key))
        {
            if (!PlacedGeometryIsFinite(input.NodeContent[node], position, requireCentre: true)
                || !PlacedGeometryIsFinite(input.NodeClearance[node], position, requireCentre: false))
                return false;
        }
        return true;
    }

    private static bool PlacedGeometryIsFinite(GraphRect rect, GraphPoint position, bool requireCentre)
    {
        float left = rect.X + position.X;
        float top = rect.Y + position.Y;
        float right = left + rect.Width;
        float bottom = top + rect.Height;
        if (!float.IsFinite(left) || !float.IsFinite(top)
            || !float.IsFinite(right) || !float.IsFinite(bottom))
            return false;
        if (!requireCentre)
            return true;
        float centreX = left + (rect.Width / 2f);
        float centreY = top + (rect.Height / 2f);
        return float.IsFinite(centreX) && float.IsFinite(centreY);
    }

    private static double EdgeLength(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        PlanarEdge edge)
    {
        ExactPoint a = Endpoint(input, positions, edge.A);
        ExactPoint b = Endpoint(input, positions, edge.B);
        double dx = b.X.ToDouble() - a.X.ToDouble();
        double dy = b.Y.ToDouble() - a.Y.ToDouble();
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double EdgeLength(
        OrganicClusterPlacementInput input,
        CandidateAccessor positions,
        PlanarEdge edge) => EdgeLength(input, (IReadOnlyDictionary<int, GraphPoint>)positions, edge);

    private static string Invariant(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private readonly record struct MoveUnit(int StableId, int[] Bodies, int[] Nodes)
    {
        internal HashSet<int> NodeSet { get; } = Nodes.ToHashSet();
    }

    private readonly record struct Objective(ExactNumber Area, double AcceptedLength, double TotalLength)
        : IComparable<Objective>
    {
        public int CompareTo(Objective other)
        {
            int compare = Area.CompareTo(other.Area);
            if (compare != 0) return compare;
            compare = AcceptedLength.CompareTo(other.AcceptedLength);
            return compare != 0 ? compare : TotalLength.CompareTo(other.TotalLength);
        }
    }

    private readonly record struct Candidate(
        MoveUnit Unit,
        int Direction,
        Dictionary<int, GraphPoint> Moved,
        Objective Objective)
    {
        internal int CompareTo(Candidate other)
        {
            int compare = Objective.Area.CompareTo(other.Objective.Area);
            if (compare != 0) return compare;
            compare = Objective.AcceptedLength.CompareTo(other.Objective.AcceptedLength);
            if (compare != 0) return compare;
            compare = Objective.TotalLength.CompareTo(other.Objective.TotalLength);
            if (compare != 0) return compare;
            compare = Unit.StableId.CompareTo(other.Unit.StableId);
            return compare != 0 ? compare : Direction.CompareTo(other.Direction);
        }
    }

    private readonly record struct Proposal(MoveUnit Unit, int Direction, Objective? SnapshotObjective)
        : IComparable<Proposal>
    {
        public int CompareTo(Proposal other)
        {
            if (SnapshotObjective is null || other.SnapshotObjective is null)
            {
                int availability = (SnapshotObjective is null).CompareTo(other.SnapshotObjective is null);
                if (availability != 0)
                    return availability;
            }
            else
            {
                int objective = SnapshotObjective.Value.CompareTo(other.SnapshotObjective.Value);
                if (objective != 0)
                    return objective;
            }
            int component = Unit.StableId.CompareTo(other.Unit.StableId);
            return component != 0 ? component : Direction.CompareTo(other.Direction);
        }
    }

    private struct Work
    {
        internal int Scales;
        internal int CandidateMoves;
        internal int ExactProbes;
        internal int SpatialCandidates;

        internal void AddValidation(Work value)
        {
            ExactProbes += value.ExactProbes;
            SpatialCandidates += value.SpatialCandidates;
        }
    }

    private readonly record struct BoundsValue(
        int Node,
        ExactNumber Left,
        ExactNumber Top,
        ExactNumber Right,
        ExactNumber Bottom)
    {
        internal static BoundsValue From(ExactRect rect, int node) => new(
            node, rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    private readonly record struct AxisValue(ExactNumber Value, int Node) : IComparable<AxisValue>
    {
        public int CompareTo(AxisValue other)
        {
            int compare = Value.CompareTo(other.Value);
            return compare != 0 ? compare : Node.CompareTo(other.Node);
        }
    }

    private sealed class CandidateAccessor(
        IReadOnlyDictionary<int, GraphPoint> baseline,
        IReadOnlyDictionary<int, GraphPoint> moved) : IReadOnlyDictionary<int, GraphPoint>
    {
        public int Count => baseline.Count;
        public IEnumerable<int> Keys => baseline.Keys;
        public IEnumerable<GraphPoint> Values => Keys.Select(key => this[key]);
        public GraphPoint this[int key] => moved.TryGetValue(key, out GraphPoint value) ? value : baseline[key];
        public bool ContainsKey(int key) => baseline.ContainsKey(key);
        public bool TryGetValue(int key, out GraphPoint value)
        {
            if (moved.TryGetValue(key, out value)) return true;
            return baseline.TryGetValue(key, out value);
        }
        public IEnumerator<KeyValuePair<int, GraphPoint>> GetEnumerator() =>
            Keys.Select(key => new KeyValuePair<int, GraphPoint>(key, this[key])).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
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
    }

    private readonly record struct ExactPoint(ExactNumber X, ExactNumber Y)
    {
        internal static ExactPoint From(GraphPoint point) => new(
            ExactNumber.FromSingle(point.X), ExactNumber.FromSingle(point.Y));
        internal GraphPoint ToGraphPoint() => new((float)X.ToDouble(), (float)Y.ToDouble());
    }

    private readonly record struct ExactRect(
        ExactNumber Left,
        ExactNumber Top,
        ExactNumber Right,
        ExactNumber Bottom)
    {
        internal DeterministicAabbIndex<int>.Bounds BroadBounds =>
            DeterministicAabbIndex<int>.Bounds.FromExactEndpoints(
                Left.ToDouble(), Top.ToDouble(), Right.ToDouble(), Bottom.ToDouble());

        internal bool Overlaps(ExactRect other) =>
            Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

        internal bool IntersectsSegment(ExactPoint a, ExactPoint b)
        {
            if (Contains(a) || Contains(b))
                return true;
            ExactPoint topLeft = new(Left, Top);
            ExactPoint topRight = new(Right, Top);
            ExactPoint bottomRight = new(Right, Bottom);
            ExactPoint bottomLeft = new(Left, Bottom);
            return SegmentContact(a, b, topLeft, topRight) != ContactKind.None
                || SegmentContact(a, b, topRight, bottomRight) != ContactKind.None
                || SegmentContact(a, b, bottomRight, bottomLeft) != ContactKind.None
                || SegmentContact(a, b, bottomLeft, topLeft) != ContactKind.None;
        }

        private bool Contains(ExactPoint point) =>
            point.X >= Left && point.X <= Right && point.Y >= Top && point.Y <= Bottom;
    }

    private enum ContactKind
    {
        None,
        Point,
        Overlap,
    }

    private static ContactKind SegmentContact(ExactPoint a, ExactPoint b, ExactPoint c, ExactPoint d)
    {
        int abc = Orientation(a, b, c);
        int abd = Orientation(a, b, d);
        int cda = Orientation(c, d, a);
        int cdb = Orientation(c, d, b);
        if (abc == 0 && abd == 0 && cda == 0 && cdb == 0)
        {
            bool useX = ExactNumber.Abs(b.X - a.X) >= ExactNumber.Abs(b.Y - a.Y);
            ExactNumber a0 = useX ? a.X : a.Y;
            ExactNumber a1 = useX ? b.X : b.Y;
            ExactNumber c0 = useX ? c.X : c.Y;
            ExactNumber c1 = useX ? d.X : d.Y;
            ExactNumber start = ExactNumber.Max(ExactNumber.Min(a0, a1), ExactNumber.Min(c0, c1));
            ExactNumber end = ExactNumber.Min(ExactNumber.Max(a0, a1), ExactNumber.Max(c0, c1));
            return end < start ? ContactKind.None : end == start ? ContactKind.Point : ContactKind.Overlap;
        }
        if ((abc == 0 && OnSegment(a, b, c))
            || (abd == 0 && OnSegment(a, b, d))
            || (cda == 0 && OnSegment(c, d, a))
            || (cdb == 0 && OnSegment(c, d, b))
            || (abc != abd && cda != cdb))
            return ContactKind.Point;
        return ContactKind.None;
    }

    private static int Orientation(ExactPoint a, ExactPoint b, ExactPoint c) =>
        (((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X))).Sign;

    private static bool OnSegment(ExactPoint a, ExactPoint b, ExactPoint point) =>
        point.X >= ExactNumber.Min(a.X, b.X) && point.X <= ExactNumber.Max(a.X, b.X)
        && point.Y >= ExactNumber.Min(a.Y, b.Y) && point.Y <= ExactNumber.Max(a.Y, b.Y);

    private readonly record struct ExactNumber(BigInteger Mantissa, int Exponent) : IComparable<ExactNumber>
    {
        internal static ExactNumber Zero => new(BigInteger.Zero, 0);
        internal int Sign => Mantissa.Sign;

        internal static ExactNumber FromSingle(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int sign = (bits & int.MinValue) == 0 ? 1 : -1;
            int encodedExponent = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            return encodedExponent == 0
                ? new(sign * new BigInteger(fraction), -149)
                : new(sign * new BigInteger((1 << 23) | fraction), encodedExponent - 127 - 23);
        }

        internal ExactNumber Scale(int exponent) => new(Mantissa, Exponent + exponent);

        internal double ToDouble() => Math.ScaleB((double)Mantissa, Exponent);

        public int CompareTo(ExactNumber other)
        {
            int exponent = Math.Min(Exponent, other.Exponent);
            BigInteger left = Mantissa << (Exponent - exponent);
            BigInteger right = other.Mantissa << (other.Exponent - exponent);
            return left.CompareTo(right);
        }

        internal static ExactNumber Abs(ExactNumber value) =>
            value.Sign < 0 ? new(-value.Mantissa, value.Exponent) : value;
        internal static ExactNumber Min(ExactNumber left, ExactNumber right) => left <= right ? left : right;
        internal static ExactNumber Max(ExactNumber left, ExactNumber right) => left >= right ? left : right;

        public static ExactNumber operator +(ExactNumber left, ExactNumber right)
        {
            int exponent = Math.Min(left.Exponent, right.Exponent);
            return new(
                (left.Mantissa << (left.Exponent - exponent))
                    + (right.Mantissa << (right.Exponent - exponent)),
                exponent);
        }
        public static ExactNumber operator -(ExactNumber left, ExactNumber right)
        {
            int exponent = Math.Min(left.Exponent, right.Exponent);
            return new(
                (left.Mantissa << (left.Exponent - exponent))
                    - (right.Mantissa << (right.Exponent - exponent)),
                exponent);
        }
        public static ExactNumber operator *(ExactNumber left, ExactNumber right) =>
            new(left.Mantissa * right.Mantissa, left.Exponent + right.Exponent);
        public static bool operator <(ExactNumber left, ExactNumber right) => left.CompareTo(right) < 0;
        public static bool operator >(ExactNumber left, ExactNumber right) => left.CompareTo(right) > 0;
        public static bool operator <=(ExactNumber left, ExactNumber right) => left.CompareTo(right) <= 0;
        public static bool operator >=(ExactNumber left, ExactNumber right) => left.CompareTo(right) >= 0;
    }
}
