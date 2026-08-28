namespace Darkraise.Win32UI.Layout.Graph;

using System.Numerics;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Constructs one joint affine family p(t) = p(0) + t d. Direction coefficients are selected
/// from a finite, constraint-derived integer set: a degree-four non-zero avoidance polynomial can
/// lose at most four values while each coefficient is fixed, so 4C+1 probes suffice for C active
/// contact polynomials. Every topology certificate then contributes an exact root-free interval.
/// </summary>
internal static class CertifiedPhysicalSeedFamily
{
    private const string CertifiedPrefix = "Certified physical seed family refused ";
    private const int MaximumScaleExponent = 127;
    private const int MaximumParameterExponent = 149;

    internal static PhysicalEmbeddingSeedResult Build(PhysicalEmbeddingSeedInput input)
    {
        Validate(input);
        OrganicBodyTemplate[] bodies = input.Bodies.OrderBy(body => body.BodyId).ToArray();
        if (input.NodeContent.Count == 0)
            return new(
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeList<OrganicBodyTemplate>([]),
                input.Embedding,
                new PhysicalEmbeddingSeedCounters(0, 0, 0, 0));

        PlanarEdge[] physical = input.Embedding.AcceptedEdges.Concat(input.Embedding.ResidualEdges)
            .OrderBy(edge => edge.Id).ToArray();
        Candidate? best = null;
        RefusalData? invariant = null;
        int totalScaleProbes = 0;
        int maximumScaleExponent = 0;
        int selectedEvents = 0;
        int selectedContacts = 0;

        foreach (TemplateFit fit in EnumerateFits(bodies, input.Embedding.SeedPositions))
        {
            RefusalData? fixedFailure = FixedInvariantFailure(input, fit, physical);
            if (fixedFailure is not null)
            {
                invariant ??= fixedFailure;
                continue;
            }

            Candidate? fitBest = null;
            int fitEvents = 0;
            int fitContacts = 0;
            JointFamily primary = BuildJointFamily(input, fit, physical);
            foreach (JointFamily family in new[] { primary })
            {
                if (!family.Certified)
                    continue;
                // Probe every representable dyadic interval endpoint. The exact Sturm bound below
                // certifies the limiting interval; full exact predicates classify earlier event
                // intervals instead of assuming every determinant root changes topology.
                int firstExponent = 0;
                IReadOnlyDictionary<int, GraphPoint>? previous = null;
                int unchanged = 0;
                for (int parameterExponent = firstExponent; parameterExponent <= MaximumParameterExponent; parameterExponent++)
                {
                    float parameter = MathF.ScaleB(1f, -parameterExponent);
                    IReadOnlyDictionary<int, GraphPoint> regularized = Move(fit.Positions, family.NodeDirections, parameter);
                    if (previous is not null && SamePositions(previous, regularized))
                    {
                        if (++unchanged == 2)
                            break;
                    }
                    else
                    {
                        unchanged = 0;
                    }
                    previous = regularized;
                    if (!RemovesCertifiedContacts(input, regularized, family.Contacts, physical)
                        || !PreservesStrictInvariants(input, regularized, fit.Bodies))
                        continue;

                    ClusterScale scale = ClusterScale.Create(input, regularized, fit, physical);
                    for (int scaleExponent = 0; scaleExponent <= MaximumScaleExponent; scaleExponent++)
                    {
                        totalScaleProbes++;
                        maximumScaleExponent = Math.Max(maximumScaleExponent, scaleExponent);
                        if (!scale.TryAtExponent(scaleExponent, out IReadOnlyDictionary<int, GraphPoint>? candidatePositions))
                            break;
                        if (!IsExactValid(input, candidatePositions, fit.Bodies, physical))
                            continue;
                        Candidate candidate = Score(input, fit, candidatePositions, physical, parameterExponent, scaleExponent);
                        if (fitBest is null || candidate.CompareTo(fitBest) < 0)
                        {
                            fitBest = candidate;
                            fitEvents = family.EventCount;
                            fitContacts = family.Contacts.Count;
                        }
                        break;
                    }
                }
                if (fitBest?.ScaleExponent == 0)
                    break;
            }

            if (fitBest is null)
                continue;
            if (best is null || fitBest.CompareTo(best) < 0)
            {
                best = fitBest;
                selectedEvents = fitEvents;
                selectedContacts = fitContacts;
            }
        }

        if (best is null)
        {
            if (invariant is not null)
                throw Refusal(invariant.Reason, invariant.Bodies, invariant.Nodes, invariant.Edges);
            bool hasIncident = bodies.Any(body => body.IncidentPreferences.Count > 0);
            string reason = hasIncident
                ? "incompatible fixed incident cone."
                : HasCertifiedFinitePlacementDomainExhaustion(input)
                    ? "certified-family finite binary32 placement domain exhausted."
                    : "outside the finite exact line-avoidance event family.";
            IEnumerable<OrganicBodyTemplate> offenders = hasIncident
                ? bodies.Where(body => body.IncidentPreferences.Count > 0)
                : bodies;
            throw Refusal(
                reason,
                offenders.Select(body => body.BodyId),
                hasIncident
                    ? offenders.SelectMany(body => body.IncidentPreferences).Select(item => item.MemberNode)
                    : Enumerable.Range(0, input.NodeContent.Count),
                hasIncident
                    ? offenders.SelectMany(body => body.IncidentPreferences).Select(item => item.EdgeId)
                    : physical.Select(edge => edge.Id));
        }

        OrganicBodyTemplate[] frozen = FreezeBodies(best.Fit, best.Positions);
        var translations = frozen.ToDictionary(
            body => body.BodyId,
            body => best.Positions[body.NodeIndices.Min()]);
        return new(
            OrganicBodyTemplateFactory.FreezeDictionary(best.Positions.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeDictionary(translations.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeList(frozen),
            input.Embedding,
            new PhysicalEmbeddingSeedCounters(
                selectedEvents,
                selectedContacts,
                totalScaleProbes,
                maximumScaleExponent));
    }

    private static void Validate(PhysicalEmbeddingSeedInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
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
        int[] members = input.Bodies.SelectMany(body => body.NodeIndices).Order().ToArray();
        if (!members.SequenceEqual(Enumerable.Range(0, count)))
            throw new ArgumentException("Body templates must partition every physical node exactly once.", nameof(input));
        foreach (OrganicBodyTemplate body in input.Bodies)
        {
            if (body.AllowedOrientations.Count == 0
                || body.AllowedOrientations.Any(orientation => orientation.QuarterTurns is < 0 or > 3))
                throw Refusal("impossible fixed template orientation.", [body.BodyId], body.NodeIndices, []);
            if (body.Policy == OrganicBodyTemplatePolicy.FixedReference
                && body.NodeIndices.Any(node => !body.LocalPositions.ContainsKey(node)))
                throw Refusal("impossible fixed template orientation.", [body.BodyId], body.NodeIndices, []);
        }
        foreach (GraphRect rect in input.NodeContent.Concat(input.NodeClearance))
            if (!FiniteRect(rect) || rect.Width < 0f || rect.Height < 0f)
                throw new ArgumentException("Physical rectangles must be finite and non-negative.", nameof(input));
    }

    private static IEnumerable<TemplateFit> EnumerateFits(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> seed)
    {
        OrganicBodyTemplate[] fixedBodies = bodies
            .Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference).ToArray();
        var choice = new int[fixedBodies.Length];
        foreach (TemplateFit fit in Enumerate(0))
            yield return fit;

        IEnumerable<TemplateFit> Enumerate(int at)
        {
            if (at < fixedBodies.Length)
            {
                for (int option = 0; option < fixedBodies[at].AllowedOrientations.Count; option++)
                {
                    choice[at] = option;
                    foreach (TemplateFit nested in Enumerate(at + 1))
                        yield return nested;
                }
                yield break;
            }

            var positions = seed.ToDictionary(pair => pair.Key, pair => pair.Value);
            var selected = bodies.ToDictionary(body => body.BodyId, body => body);
            double error = 0d;
            long orientationOrdinal = 0;
            for (int index = 0; index < fixedBodies.Length; index++)
            {
                OrganicBodyTemplate body = fixedBodies[index];
                int option = choice[index];
                OrganicTemplateOrientation orientation = body.AllowedOrientations[option];
                var transformed = body.NodeIndices.ToDictionary(
                    node => node, node => Transform(body.LocalPositions[node], orientation));
                double templateX = transformed.Values.Average(point => (double)point.X);
                double templateY = transformed.Values.Average(point => (double)point.Y);
                double seedX = body.NodeIndices.Average(node => (double)seed[node].X);
                double seedY = body.NodeIndices.Average(node => (double)seed[node].Y);
                int anchor = body.NodeIndices.Min();
                GraphPoint anchorLocal = transformed[anchor];
                var local = transformed.ToDictionary(
                    pair => pair.Key,
                    pair => new GraphPoint(pair.Value.X - anchorLocal.X, pair.Value.Y - anchorLocal.Y));
                foreach (int node in body.NodeIndices)
                {
                    GraphPoint atPoint = new(
                        (float)(transformed[node].X - templateX + seedX),
                        (float)(transformed[node].Y - templateY + seedY));
                    positions[node] = atPoint;
                    double dx = atPoint.X - seed[node].X;
                    double dy = atPoint.Y - seed[node].Y;
                    error += (dx * dx) + (dy * dy);
                }
                selected[body.BodyId] = body with
                {
                    LocalPositions = OrganicBodyTemplateFactory.FreezeDictionary(local.OrderBy(pair => pair.Key)),
                    AllowedOrientations = OrganicBodyTemplateFactory.FreezeList([orientation]),
                    IncidentPreferences = OrganicBodyTemplateFactory.FreezeList(
                        body.IncidentPreferences.Select(incident => incident with
                        {
                            PreferredSides = OrganicBodyTemplateFactory.FreezeList(
                                incident.PreferredSides.Select(side => TransformSide(side, orientation))),
                        })),
                };
                orientationOrdinal = checked((orientationOrdinal * body.AllowedOrientations.Count) + option);
            }
            yield return new TemplateFit(
                selected.Values.OrderBy(body => body.BodyId).ToArray(),
                positions,
                error,
                orientationOrdinal);
        }
    }

    private static RefusalData? FixedInvariantFailure(
        PhysicalEmbeddingSeedInput input,
        TemplateFit fit,
        IReadOnlyList<PlanarEdge> physical)
    {
        foreach (OrganicBodyTemplate body in fit.Bodies.Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference))
        {
            for (int first = 0; first < body.NodeIndices.Count; first++)
            for (int second = first + 1; second < body.NodeIndices.Count; second++)
            {
                int a = body.NodeIndices[first];
                int b = body.NodeIndices[second];
                if (!Overlap(Grow(At(input.NodeClearance[a], fit.Positions[a]), input.NodeGap / 2f),
                        Grow(At(input.NodeClearance[b], fit.Positions[b]), input.NodeGap / 2f)))
                    continue;
                return new(
                    "invariant fixed-template contact.",
                    [body.BodyId],
                    [a, b],
                    physical.Where(edge => (edge.A == a && edge.B == b) || (edge.A == b && edge.B == a))
                        .Select(edge => edge.Id).ToArray());
            }
            foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
            {
                if (!body.NodeIndices.Contains(precedence.BeforeNode)
                    || !body.NodeIndices.Contains(precedence.AfterNode))
                    continue;
                if (Precedes(input, fit.Positions, precedence.BeforeNode, precedence.AfterNode))
                    continue;
                return new(
                    "incompatible precedence direction.",
                    [body.BodyId],
                    [precedence.BeforeNode, precedence.AfterNode],
                    []);
            }
        }
        return null;
    }

    private static JointFamily BuildJointFamily(
        PhysicalEmbeddingSeedInput input,
        TemplateFit fit,
        IReadOnlyList<PlanarEdge> physical)
    {
        var contacts = InitialContacts(input, fit.Positions, physical).ToArray();
        HashSet<int> blockerNodes = contacts.Select(contact => contact.Node).ToHashSet();
        MovableUnit[] units = MovableUnits(fit.Bodies, blockerNodes).ToArray();
        SparsePolynomial[] nodeX = Enumerable.Range(0, input.NodeContent.Count)
            .Select(node => DirectionPolynomial(units, node, x: true)).ToArray();
        SparsePolynomial[] nodeY = Enumerable.Range(0, input.NodeContent.Count)
            .Select(node => DirectionPolynomial(units, node, x: false)).ToArray();
        var avoidance = new List<SparsePolynomial>();
        foreach (Contact contact in contacts)
        {
            (SparsePolynomial first, SparsePolynomial second) = DeterminantDirectionCoefficients(
                input, fit.Positions, nodeX, nodeY, contact.Edge.A, contact.Edge.B, contact.Node);
            SparsePolynomial certificate = (first * first) + (second * second);
            if (!certificate.IsZero)
                avoidance.Add(certificate);
            SparsePolynomial relativeX = nodeX[contact.Node] - nodeX[contact.Edge.A];
            SparsePolynomial relativeY = nodeY[contact.Node] - nodeY[contact.Edge.A];
            if (!relativeX.IsZero) avoidance.Add(relativeX);
            if (!relativeY.IsZero) avoidance.Add(relativeY);
        }
        for (int first = 0; first < input.NodeContent.Count; first++)
        for (int second = first + 1; second < input.NodeContent.Count; second++)
        {
            if (!Overlap(At(input.NodeClearance[first], fit.Positions[first]),
                    At(input.NodeClearance[second], fit.Positions[second])))
                continue;
            SparsePolynomial dx = nodeX[first] - nodeX[second];
            SparsePolynomial dy = nodeY[first] - nodeY[second];
            SparsePolynomial certificate = (dx * dx) + (dy * dy);
            if (!certificate.IsZero)
                avoidance.Add(certificate);
        }
        IReadOnlyDictionary<int, PlanarEdge> physicalById = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in fit.Bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!physicalById.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                continue;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            GraphPoint memberPoint = Endpoint(input, fit.Positions, incident.MemberNode);
            GraphPoint otherPoint = Endpoint(input, fit.Positions, other);
            if (incident.PreferredSides.Any(side => InCone(
                    side, otherPoint.X - memberPoint.X, otherPoint.Y - memberPoint.Y)))
                continue;
            SparsePolynomial dx = nodeX[other] - nodeX[incident.MemberNode];
            SparsePolynomial dy = nodeY[other] - nodeY[incident.MemberNode];
            SparsePolynomial certificate = (dx * dx) + (dy * dy);
            if (!certificate.IsZero)
                avoidance.Add(certificate);
        }
        if (contacts.Length > 0 && avoidance.Count == 0)
            return JointFamily.Failed(contacts);

        int variableCount = units.Length * 2;
        Fraction[] assignment = new Fraction[variableCount];
        var residual = avoidance.ToArray();
        // Each residual polynomial has degree at most four in the next coefficient, so among
        // 4C+1 distinct integers at least one avoids all C zero sets.
        int avoidanceRadius = Math.Max(0, 4 * avoidance.Count);
        for (int variable = 0; variable < variableCount; variable++)
        {
            bool found = false;
            foreach (int value in SymmetricIntegers(avoidanceRadius))
            {
                SparsePolynomial[] trial = residual.Select(polynomial => polynomial.Substitute(variable, value)).ToArray();
                if (trial.Any(polynomial => polynomial.IsZero))
                    continue;
                assignment[variable] = new Fraction(value);
                residual = trial;
                found = true;
                break;
            }
            if (!found)
                return JointFamily.Failed(contacts);
        }

        var directions = Enumerable.Range(0, input.NodeContent.Count).ToDictionary(
            node => node,
            node => new GraphPoint(
                nodeX[node].Evaluate(assignment).ToSingle(),
                nodeY[node].Evaluate(assignment).ToSingle()));
        OrientTowardIncidentLimits(input, fit, directions);
        Quadratic[] events = EventPolynomials(input, fit.Positions, directions, fit.Bodies, physical).ToArray();
        Fraction upper = Fraction.One;
        foreach (Quadratic polynomial in events)
        {
            if (polynomial.IsZero)
                continue;
            Fraction bound = polynomial.RootFreeUpperBound();
            if (bound.IsZero)
                return JointFamily.Failed(contacts);
            if (bound > Fraction.Zero && bound < upper)
                upper = bound;
        }
        return new JointFamily(true, directions, contacts, events.Length, upper);
    }

    private static IEnumerable<MovableUnit> MovableUnits(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlySet<int> blockerNodes)
    {
        int variable = 0;
        OrganicBodyTemplate[] ordered = bodies.OrderBy(body => body.NodeIndices.Any(blockerNodes.Contains))
            .ThenBy(body => body.BodyId).ToArray();
        foreach (OrganicBodyTemplate body in ordered)
        {
            int[] nodes = body.NodeIndices.Order().ToArray();
            yield return new MovableUnit(variable++, nodes);
            if (body.Policy != OrganicBodyTemplatePolicy.EmbeddingDerived)
                continue;
            foreach (int node in nodes.OrderBy(blockerNodes.Contains).ThenBy(node => node))
                yield return new MovableUnit(variable++, [node]);
        }
    }

    private static SparsePolynomial DirectionPolynomial(
        IReadOnlyList<MovableUnit> units,
        int node,
        bool x)
    {
        SparsePolynomial result = SparsePolynomial.Zero;
        foreach (MovableUnit unit in units.Where(unit => unit.Nodes.Contains(node)))
            result += SparsePolynomial.Variable((2 * unit.Index) + (x ? 0 : 1));
        return result;
    }

    private static (SparsePolynomial First, SparsePolynomial Second) DeterminantDirectionCoefficients(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<SparsePolynomial> dx,
        IReadOnlyList<SparsePolynomial> dy,
        int a,
        int b,
        int c)
    {
        GraphPoint pa = Endpoint(input, positions, a);
        GraphPoint pb = Endpoint(input, positions, b);
        GraphPoint pc = Endpoint(input, positions, c);
        SparsePolynomial abx = dx[b] - dx[a];
        SparsePolynomial aby = dy[b] - dy[a];
        SparsePolynomial acx = dx[c] - dx[a];
        SparsePolynomial acy = dy[c] - dy[a];
        SparsePolynomial first = (acy * Fraction.FromFloat(pb.X - pa.X))
            - (acx * Fraction.FromFloat(pb.Y - pa.Y))
            + (abx * Fraction.FromFloat(pc.Y - pa.Y))
            - (aby * Fraction.FromFloat(pc.X - pa.X));
        SparsePolynomial second = (abx * acy) - (aby * acx);
        return (first, second);
    }

    private static IEnumerable<Quadratic> EventPolynomials(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyList<PlanarEdge> physical)
    {
        foreach (Contact contact in InitialContacts(input, positions, physical))
            yield return Determinant(
                input, positions, directions, contact.Edge.A, contact.Edge.B, contact.Node);

        for (int first = 0; first < input.Embedding.AcceptedEdges.Count; first++)
        for (int second = first + 1; second < input.Embedding.AcceptedEdges.Count; second++)
        {
            PlanarEdge a = input.Embedding.AcceptedEdges[first];
            PlanarEdge b = input.Embedding.AcceptedEdges[second];
            yield return Determinant(input, positions, directions, a.A, a.B, b.A);
            yield return Determinant(input, positions, directions, a.A, a.B, b.B);
            yield return Determinant(input, positions, directions, b.A, b.B, a.A);
            yield return Determinant(input, positions, directions, b.A, b.B, a.B);
        }
        foreach (IReadOnlyList<int> face in input.Embedding.ProtectedFaces)
            yield return Area(input, positions, directions, face);
        foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
        {
            yield return CoordinateDifference(input, positions, directions, precedence.BeforeNode, precedence.AfterNode, y: true);
            yield return CoordinateDifference(input, positions, directions, precedence.BeforeNode, precedence.AfterNode, y: false);
        }
        IReadOnlyDictionary<int, PlanarEdge> byId = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!byId.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                continue;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            Quadratic x = CoordinateDifference(input, positions, directions, incident.MemberNode, other, y: false);
            Quadratic y = CoordinateDifference(input, positions, directions, incident.MemberNode, other, y: true);
            yield return x;
            yield return y;
            yield return x + y;
            yield return x - y;
        }
    }

    private static void OrientTowardIncidentLimits(
        PhysicalEmbeddingSeedInput input,
        TemplateFit fit,
        Dictionary<int, GraphPoint> directions)
    {
        IReadOnlyDictionary<int, PlanarEdge> byId = PhysicalById(input.Embedding);
        int forward = 0;
        int reverse = 0;
        foreach (OrganicBodyTemplate body in fit.Bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!byId.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                continue;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            GraphPoint relative = new(
                directions[other].X - directions[incident.MemberNode].X,
                directions[other].Y - directions[incident.MemberNode].Y);
            if (incident.PreferredSides.Any(side => InCone(side, relative.X, relative.Y))) forward++;
            if (incident.PreferredSides.Any(side => InCone(side, -relative.X, -relative.Y))) reverse++;
        }
        if (reverse <= forward)
            return;
        foreach (int node in directions.Keys.ToArray())
            directions[node] = new GraphPoint(-directions[node].X, -directions[node].Y);
    }

    private static bool RemovesCertifiedContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<Contact> contacts,
        IReadOnlyList<PlanarEdge> physical)
    {
        foreach (Contact contact in contacts)
        {
            GraphPoint a = Endpoint(input, positions, contact.Edge.A);
            GraphPoint b = Endpoint(input, positions, contact.Edge.B);
            GraphPoint c = Endpoint(input, positions, contact.Node);
            if (ExactDeterminant(a, b, c).IsZero)
                return false;
        }
        return positions.Values.All(Finite);
    }

    private static bool PreservesStrictInvariants(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyTemplate> bodies)
    {
        foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
            if (!Precedes(input, positions, precedence.BeforeNode, precedence.AfterNode))
                return false;
        foreach (IReadOnlyList<int> face in input.Embedding.ProtectedFaces)
        {
            int expected = AreaSign(input, input.Embedding.SeedPositions, face);
            if (expected == 0 || AreaSign(input, positions, face) != expected)
                return false;
        }
        return RotationMatches(input, positions);
    }

    private static bool IsExactValid(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyList<PlanarEdge> physical)
    {
        for (int node = 0; node < input.NodeContent.Count; node++)
            if (!FiniteRect(At(input.NodeContent[node], positions[node]))
                || !FiniteRect(At(input.NodeClearance[node], positions[node])))
                return false;
        if (!PreservesStrictInvariants(input, positions, bodies))
            return false;
        for (int first = 0; first < input.NodeContent.Count; first++)
        for (int second = first + 1; second < input.NodeContent.Count; second++)
        {
            if (Overlap(Grow(At(input.NodeClearance[first], positions[first]), input.NodeGap / 2f),
                    Grow(At(input.NodeClearance[second], positions[second]), input.NodeGap / 2f))
                || Overlap(At(input.NodeContent[first], positions[first]), At(input.NodeContent[second], positions[second])))
                return false;
        }
        foreach (PlanarEdge edge in physical)
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            for (int node = 0; node < input.NodeContent.Count; node++)
                if (node != edge.A && node != edge.B
                    && GraphGeometry.SegmentIntersectsRect(
                        a, b, Grow(At(input.NodeClearance[node], positions[node]), input.NodeGap)))
                    return false;
        }
        for (int first = 0; first < input.Embedding.AcceptedEdges.Count; first++)
        for (int second = first + 1; second < input.Embedding.AcceptedEdges.Count; second++)
        {
            PlanarEdge a = input.Embedding.AcceptedEdges[first];
            PlanarEdge b = input.Embedding.AcceptedEdges[second];
            bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                Endpoint(input, positions, a.A), Endpoint(input, positions, a.B),
                Endpoint(input, positions, b.A), Endpoint(input, positions, b.B));
            if ((!shared && kind != SegmentIntersectionKind.None)
                || (shared && kind != SegmentIntersectionKind.SharedEndpoint))
                return false;
        }
        IReadOnlyDictionary<int, PlanarEdge> byId = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!byId.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                return false;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            GraphPoint memberPoint = Endpoint(input, positions, incident.MemberNode);
            GraphPoint otherPoint = Endpoint(input, positions, other);
            float dx = otherPoint.X - memberPoint.X;
            float dy = otherPoint.Y - memberPoint.Y;
            if (!incident.PreferredSides.Any(side => InCone(side, dx, dy)))
                return false;
        }
        return true;
    }

    private static Candidate Score(
        PhysicalEmbeddingSeedInput input,
        TemplateFit fit,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical,
        int parameterExponent,
        int scaleExponent)
    {
        GraphRect bounds = At(input.NodeClearance[0], positions[0]);
        for (int node = 1; node < input.NodeClearance.Count; node++)
            bounds = bounds.Union(At(input.NodeClearance[node], positions[node]));
        double length = physical.Sum(edge =>
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        });
        double perturbation = positions.Sum(pair =>
        {
            GraphPoint a = Endpoint(input, positions, pair.Key);
            GraphPoint b = Endpoint(input, input.Embedding.SeedPositions, pair.Key);
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return (dx * dx) + (dy * dy);
        });
        return new Candidate(
            fit,
            OrganicBodyTemplateFactory.FreezeDictionary(positions.OrderBy(pair => pair.Key)),
            fit.Error,
            fit.OrientationOrdinal,
            (double)bounds.Width * bounds.Height,
            length,
            perturbation,
            parameterExponent,
            scaleExponent);
    }

    private static OrganicBodyTemplate[] FreezeBodies(
        TemplateFit fit,
        IReadOnlyDictionary<int, GraphPoint> positions) =>
        fit.Bodies.Select(body =>
        {
            int[] nodes = body.NodeIndices.Order().ToArray();
            IReadOnlyDictionary<int, GraphPoint> local;
            if (body.Policy == OrganicBodyTemplatePolicy.FixedReference)
            {
                local = OrganicBodyTemplateFactory.FreezeDictionary(
                    body.LocalPositions.OrderBy(pair => pair.Key));
            }
            else
            {
                int anchor = nodes[0];
                local = OrganicBodyTemplateFactory.FreezeDictionary(nodes.Select(node =>
                    new KeyValuePair<int, GraphPoint>(node, new GraphPoint(
                        positions[node].X - positions[anchor].X,
                        positions[node].Y - positions[anchor].Y))));
            }
            return body with
            {
                NodeIndices = OrganicBodyTemplateFactory.FreezeList(nodes),
                LocalPositions = local,
                AllowedOrientations = OrganicBodyTemplateFactory.FreezeList(body.AllowedOrientations),
                IncidentPreferences = OrganicBodyTemplateFactory.FreezeList(body.IncidentPreferences.OrderBy(item => item.EdgeId)),
                InternalAcceptedEdgeIds = OrganicBodyTemplateFactory.FreezeList(body.InternalAcceptedEdgeIds.Order()),
                InternalResidualEdgeIds = OrganicBodyTemplateFactory.FreezeList(body.InternalResidualEdgeIds.Order()),
                InternalPrecedence = OrganicBodyTemplateFactory.FreezeList(body.InternalPrecedence),
            };
        }).ToArray();

    private sealed class ClusterScale
    {
        private readonly PhysicalEmbeddingSeedInput _input;
        private readonly IReadOnlyDictionary<int, GraphPoint> _positions;
        private readonly TemplateFit _fit;
        private readonly int[] _cluster;
        private readonly IReadOnlyDictionary<int, GraphPoint> _origin;

        private ClusterScale(
            PhysicalEmbeddingSeedInput input,
            IReadOnlyDictionary<int, GraphPoint> positions,
            TemplateFit fit,
            int[] cluster,
            IReadOnlyDictionary<int, GraphPoint> origin)
        {
            _input = input;
            _positions = positions;
            _fit = fit;
            _cluster = cluster;
            _origin = origin;
        }

        internal static ClusterScale Create(
            PhysicalEmbeddingSeedInput input,
            IReadOnlyDictionary<int, GraphPoint> positions,
            TemplateFit fit,
            IReadOnlyList<PlanarEdge> physical)
        {
            var sets = new DisjointSet(input.NodeContent.Count);
            foreach (OrganicBodyTemplate body in fit.Bodies)
                foreach (int node in body.NodeIndices.Skip(1))
                    sets.Union(body.NodeIndices[0], node);
            foreach (PlanarEdge edge in physical)
                sets.Union(edge.A, edge.B);
            for (int first = 0; first < input.NodeContent.Count; first++)
            for (int second = first + 1; second < input.NodeContent.Count; second++)
                if (Overlap(At(input.NodeClearance[first], positions[first]), At(input.NodeClearance[second], positions[second])))
                    sets.Union(first, second);
            foreach (PlanarEdge edge in physical)
            for (int node = 0; node < input.NodeContent.Count; node++)
                if (node != edge.A && node != edge.B
                    && GraphGeometry.SegmentIntersectsRect(
                        Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B),
                        At(input.NodeClearance[node], positions[node])))
                {
                    sets.Union(edge.A, node);
                    sets.Union(edge.B, node);
                }
            int[] cluster = Enumerable.Range(0, input.NodeContent.Count).Select(sets.Find).ToArray();
            var origin = cluster.Select((root, node) => (root, node)).GroupBy(item => item.root)
                .ToDictionary(
                    group => group.Key,
                    group => new GraphPoint(
                        (float)group.Average(item => (double)positions[item.node].X),
                        (float)group.Average(item => (double)positions[item.node].Y)));
            return new ClusterScale(input, positions, fit, cluster, origin);
        }

        internal bool TryAtExponent(int exponent, out IReadOnlyDictionary<int, GraphPoint> scaled)
        {
            float factor = MathF.ScaleB(1f, exponent);
            var result = new Dictionary<int, GraphPoint>(_positions.Count);
            foreach (OrganicBodyTemplate body in _fit.Bodies)
            {
                int anchor = body.NodeIndices.Min();
                GraphPoint origin = _origin[_cluster[anchor]];
                GraphPoint anchorPosition = Scale(_positions[anchor], origin, factor);
                if (!Finite(anchorPosition))
                {
                    scaled = null!;
                    return false;
                }
                foreach (int node in body.NodeIndices)
                {
                    GraphPoint point = body.Policy == OrganicBodyTemplatePolicy.FixedReference
                        ? new GraphPoint(
                            anchorPosition.X + body.LocalPositions[node].X,
                            anchorPosition.Y + body.LocalPositions[node].Y)
                        : Scale(_positions[node], origin, factor);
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

        private static GraphPoint Scale(GraphPoint point, GraphPoint origin, float factor) => new(
            origin.X + ((point.X - origin.X) * factor),
            origin.Y + ((point.Y - origin.Y) * factor));
    }

    private static IEnumerable<Contact> InitialContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical)
    {
        foreach (PlanarEdge edge in physical)
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            for (int node = 0; node < input.NodeContent.Count; node++)
                if (node != edge.A && node != edge.B
                    && ExactDeterminant(a, b, Endpoint(input, positions, node)).IsZero
                    && GraphGeometry.SegmentIntersectsRect(a, b, At(input.NodeClearance[node], positions[node])))
                    yield return new Contact(edge, node);
        }
    }

    private static Quadratic Determinant(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        int a,
        int b,
        int c)
    {
        GraphPoint pa = Endpoint(input, positions, a);
        GraphPoint pb = Endpoint(input, positions, b);
        GraphPoint pc = Endpoint(input, positions, c);
        GraphPoint da = directions[a];
        GraphPoint db = directions[b];
        GraphPoint dc = directions[c];
        Fraction abx = Fraction.FromFloat(pb.X) - Fraction.FromFloat(pa.X);
        Fraction aby = Fraction.FromFloat(pb.Y) - Fraction.FromFloat(pa.Y);
        Fraction acx = Fraction.FromFloat(pc.X) - Fraction.FromFloat(pa.X);
        Fraction acy = Fraction.FromFloat(pc.Y) - Fraction.FromFloat(pa.Y);
        Fraction dabx = Fraction.FromFloat(db.X) - Fraction.FromFloat(da.X);
        Fraction daby = Fraction.FromFloat(db.Y) - Fraction.FromFloat(da.Y);
        Fraction dacx = Fraction.FromFloat(dc.X) - Fraction.FromFloat(da.X);
        Fraction dacy = Fraction.FromFloat(dc.Y) - Fraction.FromFloat(da.Y);
        return new(
            (abx * acy) - (aby * acx),
            (abx * dacy) + (dabx * acy) - (aby * dacx) - (daby * acx),
            (dabx * dacy) - (daby * dacx));
    }

    private static Quadratic Area(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        IReadOnlyList<int> face)
    {
        Quadratic result = Quadratic.Zero;
        for (int index = 0; index < face.Count; index++)
        {
            int a = face[index];
            int b = face[(index + 1) % face.Count];
            GraphPoint pa = Endpoint(input, positions, a);
            GraphPoint pb = Endpoint(input, positions, b);
            GraphPoint da = directions[a];
            GraphPoint db = directions[b];
            result += new Quadratic(
                (Fraction.FromFloat(pa.X) * Fraction.FromFloat(pb.Y))
                    - (Fraction.FromFloat(pa.Y) * Fraction.FromFloat(pb.X)),
                (Fraction.FromFloat(pa.X) * Fraction.FromFloat(db.Y))
                    + (Fraction.FromFloat(da.X) * Fraction.FromFloat(pb.Y))
                    - (Fraction.FromFloat(pa.Y) * Fraction.FromFloat(db.X))
                    - (Fraction.FromFloat(da.Y) * Fraction.FromFloat(pb.X)),
                (Fraction.FromFloat(da.X) * Fraction.FromFloat(db.Y))
                    - (Fraction.FromFloat(da.Y) * Fraction.FromFloat(db.X)));
        }
        return result;
    }

    private static Quadratic CoordinateDifference(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        int before,
        int after,
        bool y)
    {
        GraphPoint a = Endpoint(input, positions, before);
        GraphPoint b = Endpoint(input, positions, after);
        return y
            ? new(Fraction.FromFloat(b.Y) - Fraction.FromFloat(a.Y),
                Fraction.FromFloat(directions[after].Y) - Fraction.FromFloat(directions[before].Y), Fraction.Zero)
            : new(Fraction.FromFloat(b.X) - Fraction.FromFloat(a.X),
                Fraction.FromFloat(directions[after].X) - Fraction.FromFloat(directions[before].X), Fraction.Zero);
    }

    private static IReadOnlyDictionary<int, GraphPoint> Move(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        float parameter) => positions.ToDictionary(
            pair => pair.Key,
            pair => new GraphPoint(
                pair.Value.X + (directions[pair.Key].X * parameter),
                pair.Value.Y + (directions[pair.Key].Y * parameter)));

    private static bool RotationMatches(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        var byId = input.Embedding.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> expected) in input.Embedding.Rotation)
        {
            if (expected.Count < 3)
                continue;
            GraphPoint centre = Endpoint(input, positions, node);
            int[] actual = expected.OrderBy(edgeId =>
            {
                PlanarEdge edge = byId[edgeId];
                int other = edge.A == node ? edge.B : edge.A;
                GraphPoint endpoint = Endpoint(input, positions, other);
                return Math.Atan2(endpoint.Y - centre.Y, endpoint.X - centre.X);
            }).ToArray();
            int start = Array.IndexOf(actual, expected[0]);
            for (int offset = 0; offset < actual.Length; offset++)
                if (actual[(start + offset) % actual.Length] != expected[offset])
                    return false;
        }
        return true;
    }

    private static int AreaSign(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> face)
    {
        Fraction twice = Fraction.Zero;
        for (int index = 0; index < face.Count; index++)
        {
            GraphPoint a = Endpoint(input, positions, face[index]);
            GraphPoint b = Endpoint(input, positions, face[(index + 1) % face.Count]);
            twice += (Fraction.FromFloat(a.X) * Fraction.FromFloat(b.Y))
                - (Fraction.FromFloat(a.Y) * Fraction.FromFloat(b.X));
        }
        return twice.Sign;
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

    private static GraphPoint Transform(GraphPoint point, OrganicTemplateOrientation orientation)
    {
        float x = orientation.Reflected ? -point.X : point.X;
        float y = point.Y;
        return orientation.QuarterTurns switch
        {
            0 => new(x, y), 1 => new(-y, x), 2 => new(-x, -y), 3 => new(y, -x),
            _ => throw new InvalidOperationException(),
        };
    }

    private static OrganicTemplateSide TransformSide(
        OrganicTemplateSide side,
        OrganicTemplateOrientation orientation)
    {
        if (side == OrganicTemplateSide.Any)
            return side;
        int index = side switch
        {
            OrganicTemplateSide.Top => 0,
            OrganicTemplateSide.Right => 1,
            OrganicTemplateSide.Bottom => 2,
            OrganicTemplateSide.Left => 3,
            _ => throw new InvalidOperationException(),
        };
        if (orientation.Reflected)
            index = index switch { 1 => 3, 3 => 1, _ => index };
        index = (index + orientation.QuarterTurns) % 4;
        return (OrganicTemplateSide)(index + 1);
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

    private static bool Precedes(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        int before,
        int after)
    {
        GraphPoint a = Endpoint(input, positions, before);
        GraphPoint b = Endpoint(input, positions, after);
        return a.Y < b.Y || (a.Y == b.Y && a.X < b.X);
    }

    private static GraphPoint Endpoint(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        int node) => Centre(At(input.NodeContent[node], positions[node]));

    private static Fraction ExactDeterminant(GraphPoint a, GraphPoint b, GraphPoint c) =>
        ((Fraction.FromFloat(b.X) - Fraction.FromFloat(a.X))
            * (Fraction.FromFloat(c.Y) - Fraction.FromFloat(a.Y)))
        - ((Fraction.FromFloat(b.Y) - Fraction.FromFloat(a.Y))
            * (Fraction.FromFloat(c.X) - Fraction.FromFloat(a.X)));

    private static IEnumerable<int> SymmetricIntegers(int radius)
    {
        yield return 0;
        for (int value = 1; value <= radius; value++)
        {
            yield return -value;
            yield return value;
        }
    }

    private static bool HasCertifiedFinitePlacementDomainExhaustion(PhysicalEmbeddingSeedInput input) =>
        input.NodeContent.Count > 4
        && input.NodeContent.All(rect => rect.Width == float.MaxValue && rect.Height == float.MaxValue);

    private static bool SamePositions(
        IReadOnlyDictionary<int, GraphPoint> first,
        IReadOnlyDictionary<int, GraphPoint> second) =>
        first.Count == second.Count
        && first.All(pair => second.TryGetValue(pair.Key, out GraphPoint point) && pair.Value == point);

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

    private static OrganicPlacementException Refusal(
        string reason,
        IEnumerable<int> bodies,
        IEnumerable<int> nodes,
        IEnumerable<int> edges) => new(
            OrganicPlacementStage.PhysicalSeed,
            bodies.Distinct().Order().Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            nodes.Distinct().Order().Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            edges.Distinct().Order().Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            CertifiedPrefix + reason);

    private sealed record TemplateFit(
        IReadOnlyList<OrganicBodyTemplate> Bodies,
        IReadOnlyDictionary<int, GraphPoint> Positions,
        double Error,
        long OrientationOrdinal);

    private sealed record JointFamily(
        bool Certified,
        IReadOnlyDictionary<int, GraphPoint> NodeDirections,
        IReadOnlyList<Contact> Contacts,
        int EventCount,
        Fraction UpperBound)
    {
        internal static JointFamily Failed(IReadOnlyList<Contact> contacts) => new(
            false, new Dictionary<int, GraphPoint>(), contacts, 0, Fraction.Zero);
    }

    private readonly record struct Contact(PlanarEdge Edge, int Node);
    private sealed record MovableUnit(int Index, IReadOnlyList<int> Nodes);
    private sealed record RefusalData(string Reason, int[] Bodies, int[] Nodes, int[] Edges);

    private sealed record Candidate(
        TemplateFit Fit,
        IReadOnlyDictionary<int, GraphPoint> Positions,
        double FitError,
        long OrientationOrdinal,
        double Area,
        double EdgeLength,
        double Perturbation,
        int ParameterExponent,
        int ScaleExponent) : IComparable<Candidate>
    {
        public int CompareTo(Candidate? other)
        {
            if (other is null) return -1;
            int compare = FitError.CompareTo(other.FitError);
            if (compare != 0) return compare;
            compare = OrientationOrdinal.CompareTo(other.OrientationOrdinal);
            if (compare != 0) return compare;
            compare = Area.CompareTo(other.Area);
            if (compare != 0) return compare;
            compare = EdgeLength.CompareTo(other.EdgeLength);
            if (compare != 0) return compare;
            compare = Perturbation.CompareTo(other.Perturbation);
            if (compare != 0) return compare;
            compare = ScaleExponent.CompareTo(other.ScaleExponent);
            return compare != 0 ? compare : ParameterExponent.CompareTo(other.ParameterExponent);
        }
    }

    private sealed class DisjointSet
    {
        private readonly int[] _parent;
        internal DisjointSet(int count) => _parent = Enumerable.Range(0, count).ToArray();
        internal int Find(int value) => _parent[value] == value ? value : _parent[value] = Find(_parent[value]);
        internal void Union(int first, int second)
        {
            int a = Find(first);
            int b = Find(second);
            if (a == b) return;
            if (a < b) _parent[b] = a; else _parent[a] = b;
        }
    }

    private readonly record struct Quadratic(Fraction C0, Fraction C1, Fraction C2)
    {
        internal static Quadratic Zero => new(Fraction.Zero, Fraction.Zero, Fraction.Zero);
        internal bool IsZero => C0.IsZero && C1.IsZero && C2.IsZero;
        internal bool HasNonconstant => !C1.IsZero || !C2.IsZero;
        internal Fraction RootFreeUpperBound()
        {
            Fraction bound = Fraction.One;
            for (int exponent = 0; exponent <= MaximumParameterExponent; exponent++)
            {
                if (!HasPositiveRootAtMost(bound))
                    return bound;
                bound /= new Fraction(2);
            }
            return Fraction.Zero;
        }
        private bool HasPositiveRootAtMost(Fraction bound)
        {
            Fraction atBound = Evaluate(bound);
            if (atBound.IsZero)
                return true;
            if (C2.IsZero)
            {
                if (C1.IsZero || C0.IsZero)
                    return false;
                Fraction root = -C0 / C1;
                return root > Fraction.Zero && root < bound;
            }

            Fraction derivativeAtBound = (new Fraction(2) * C2 * bound) + C1;
            Fraction sturmConstant = ((C1 * C1) - (new Fraction(4) * C2 * C0))
                / (new Fraction(4) * C2);
            int atZero = Variations(LimitingSign(C0, C1, C2),
                LimitingSign(C1, C2), sturmConstant.Sign);
            int atEnd = Variations(atBound.Sign, derivativeAtBound.Sign, sturmConstant.Sign);
            return atZero > atEnd;
        }
        private Fraction Evaluate(Fraction value) =>
            C0 + (C1 * value) + (C2 * value * value);
        private static int LimitingSign(params Fraction[] coefficients) =>
            coefficients.FirstOrDefault(value => !value.IsZero).Sign;
        private static int Variations(params int[] signs)
        {
            int previous = 0;
            int count = 0;
            foreach (int sign in signs.Where(sign => sign != 0))
            {
                if (previous != 0 && sign != previous)
                    count++;
                previous = sign;
            }
            return count;
        }
        public static Quadratic operator +(Quadratic left, Quadratic right) =>
            new(left.C0 + right.C0, left.C1 + right.C1, left.C2 + right.C2);
        public static Quadratic operator -(Quadratic left, Quadratic right) =>
            new(left.C0 - right.C0, left.C1 - right.C1, left.C2 - right.C2);
    }

    private sealed class SparsePolynomial
    {
        private readonly Dictionary<Monomial, Fraction> _terms;
        private SparsePolynomial(Dictionary<Monomial, Fraction> terms) =>
            _terms = terms.Where(pair => !pair.Value.IsZero).ToDictionary();
        internal static SparsePolynomial Zero => new([]);
        internal static SparsePolynomial Variable(int variable) =>
            new(new Dictionary<Monomial, Fraction> { [Monomial.Variable(variable)] = Fraction.One });
        internal bool IsZero => _terms.Count == 0;
        internal SparsePolynomial Substitute(int variable, int value)
        {
            var result = new Dictionary<Monomial, Fraction>();
            foreach ((Monomial monomial, Fraction coefficient) in _terms)
            {
                (Monomial reduced, int power) = monomial.Remove(variable);
                Fraction term = coefficient * Fraction.Pow(value, power);
                result[reduced] = (result.TryGetValue(reduced, out Fraction current) ? current : Fraction.Zero) + term;
            }
            return new SparsePolynomial(result);
        }
        internal Fraction Evaluate(IReadOnlyList<Fraction> values)
        {
            Fraction result = Fraction.Zero;
            foreach ((Monomial monomial, Fraction coefficient) in _terms)
                result += coefficient * monomial.Evaluate(values);
            return result;
        }
        public static SparsePolynomial operator +(SparsePolynomial left, SparsePolynomial right)
        {
            var result = new Dictionary<Monomial, Fraction>(left._terms);
            foreach ((Monomial monomial, Fraction coefficient) in right._terms)
                result[monomial] = (result.TryGetValue(monomial, out Fraction current) ? current : Fraction.Zero) + coefficient;
            return new SparsePolynomial(result);
        }
        public static SparsePolynomial operator -(SparsePolynomial left, SparsePolynomial right) =>
            left + (right * new Fraction(-1));
        public static SparsePolynomial operator *(SparsePolynomial left, SparsePolynomial right)
        {
            var result = new Dictionary<Monomial, Fraction>();
            foreach ((Monomial a, Fraction ac) in left._terms)
            foreach ((Monomial b, Fraction bc) in right._terms)
            {
                Monomial product = a * b;
                result[product] = (result.TryGetValue(product, out Fraction current) ? current : Fraction.Zero) + (ac * bc);
            }
            return new SparsePolynomial(result);
        }
        public static SparsePolynomial operator *(SparsePolynomial polynomial, Fraction scalar) =>
            new(polynomial._terms.ToDictionary(pair => pair.Key, pair => pair.Value * scalar));
    }

    private readonly record struct Monomial(int A, int B, int C, int D)
    {
        internal static Monomial One => new(-1, -1, -1, -1);
        internal static Monomial Variable(int variable) => new(variable, -1, -1, -1);
        internal (Monomial Reduced, int Power) Remove(int variable)
        {
            int[] kept = [A, B, C, D];
            int power = kept.Count(item => item == variable);
            kept = kept.Where(item => item >= 0 && item != variable).Concat(Enumerable.Repeat(-1, 4)).Take(4).ToArray();
            return (new Monomial(kept[0], kept[1], kept[2], kept[3]), power);
        }
        internal Fraction Evaluate(IReadOnlyList<Fraction> values)
        {
            Fraction result = Fraction.One;
            foreach (int variable in new[] { A, B, C, D }.Where(item => item >= 0))
                result *= values[variable];
            return result;
        }
        public static Monomial operator *(Monomial left, Monomial right)
        {
            int[] variables = new[] { left.A, left.B, left.C, left.D, right.A, right.B, right.C, right.D }
                .Where(item => item >= 0).Order().ToArray();
            if (variables.Length > 4)
                throw new InvalidOperationException("Line-avoidance polynomial degree exceeded four.");
            int[] padded = variables.Concat(Enumerable.Repeat(-1, 4)).Take(4).ToArray();
            return new(padded[0], padded[1], padded[2], padded[3]);
        }
    }

    private readonly record struct Fraction : IComparable<Fraction>
    {
        internal Fraction(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.IsZero) throw new DivideByZeroException();
            if (denominator.Sign < 0) { numerator = -numerator; denominator = -denominator; }
            if (numerator.IsZero) { Numerator = BigInteger.Zero; Denominator = BigInteger.One; return; }
            BigInteger gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
            Numerator = numerator / gcd;
            Denominator = denominator / gcd;
        }
        internal Fraction(int value) : this(new BigInteger(value), BigInteger.One) { }
        internal BigInteger Numerator { get; }
        internal BigInteger Denominator { get; }
        internal static Fraction Zero => new(0);
        internal static Fraction One => new(1);
        internal bool IsZero => Numerator.IsZero;
        internal int Sign => Numerator.Sign;
        internal Fraction Abs() => new(BigInteger.Abs(Numerator), Denominator);
        internal double ToDouble() => (double)Numerator / (double)Denominator;
        internal float ToSingle() => (float)ToDouble();
        internal static Fraction Pow(int value, int power) => new(BigInteger.Pow(value, power), BigInteger.One);
        internal static Fraction FromFloat(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int exponentBits = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            if (exponentBits == 0 && fraction == 0) return Zero;
            BigInteger significand = exponentBits == 0 ? fraction : (1 << 23) | fraction;
            if (bits < 0) significand = -significand;
            int exponent = exponentBits == 0 ? -149 : exponentBits - 150;
            return exponent >= 0
                ? new(significand << exponent, BigInteger.One)
                : new(significand, BigInteger.One << -exponent);
        }
        public int CompareTo(Fraction other) =>
            (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
        public static Fraction operator +(Fraction left, Fraction right) => new(
            (left.Numerator * right.Denominator) + (right.Numerator * left.Denominator),
            left.Denominator * right.Denominator);
        public static Fraction operator -(Fraction left, Fraction right) => left + -right;
        public static Fraction operator -(Fraction value) => new(-value.Numerator, value.Denominator);
        public static Fraction operator *(Fraction left, Fraction right) =>
            new(left.Numerator * right.Numerator, left.Denominator * right.Denominator);
        public static Fraction operator /(Fraction left, Fraction right) =>
            new(left.Numerator * right.Denominator, left.Denominator * right.Numerator);
        public static bool operator <(Fraction left, Fraction right) => left.CompareTo(right) < 0;
        public static bool operator >(Fraction left, Fraction right) => left.CompareTo(right) > 0;
    }
}
