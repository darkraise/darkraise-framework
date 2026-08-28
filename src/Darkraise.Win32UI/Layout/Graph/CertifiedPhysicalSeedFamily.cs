namespace Darkraise.Win32UI.Layout.Graph;

using System.Numerics;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Constructs one joint affine family p(t) = p(0) + t d. Exact event certificates select the
/// first reciprocal power whose closed positive interval is root-free, then probe it and every
/// smaller representable reciprocal power in the limiting sign cell adjacent to t=0.
/// </summary>
internal static class CertifiedPhysicalSeedFamily
{
    private const string CertifiedPrefix = "Certified physical seed family refused ";
    private const int MaximumScaleExponent = 127;
    private const int MaximumParameterExponent = 149;

    internal static IEqualityComparer<IReadOnlyDictionary<int, GraphPoint>> PositionMapBitComparer =>
        PositionMapEqualityComparer.Instance;

    internal static PhysicalEmbeddingSeedResult Build(PhysicalEmbeddingSeedInput input)
    {
        Validate(input);
        OrganicBodyTemplate[] bodies = NormalizeBodies(input.Bodies, input.Embedding.SeedPositions);
        if (input.NodeContent.Count == 0)
            return new(
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeDictionary<int, GraphPoint>([]),
                OrganicBodyTemplateFactory.FreezeList<OrganicBodyTemplate>([]),
                input.Embedding,
                new PhysicalEmbeddingSeedCounters(0, 0, 0, 0, 0, 0, 0));

        PlanarEdge[] physical = input.Embedding.AcceptedEdges.Concat(input.Embedding.ResidualEdges)
            .OrderBy(edge => edge.Id).ToArray();
        Candidate? best = null;
        var failures = new List<RefusalData>();
        var work = new WorkCounters();

        foreach (TemplateFit fit in EnumerateFits(bodies, input.Embedding.SeedPositions))
        {
            work.OrientationCombinations++;
            if (!AllPlacedRectanglesFinite(input, fit.Positions))
                continue;
            RefusalData? fixedFailure = FixedInvariantFailure(input, fit, physical);
            if (fixedFailure is not null)
            {
                failures.Add(fixedFailure);
                continue;
            }

            Candidate? fitBest = null;
            var incidentFailures = new IncidentFailureTracker();
            var exactFailures = new RefusalTracker();
            var distinctCandidateMaps = new HashSet<IReadOnlyDictionary<int, GraphPoint>>(
                PositionMapEqualityComparer.Instance);
            JointFamily primary = BuildJointFamily(input, fit, physical, work);
            foreach (JointFamily family in new[] { primary })
            {
                work.EventConstraints += family.EventCount;
                work.RegularizedContacts += family.Contacts.Count;
                if (!family.Certified)
                {
                    if (family.Failure is not null)
                        failures.Add(family.Failure);
                    continue;
                }
                foreach (int parameterExponent in ReciprocalPowerExponents(family.StartingParameterExponent))
                {
                    float parameter = MathF.ScaleB(1f, -parameterExponent);
                    IReadOnlyDictionary<int, GraphPoint> regularized = Move(fit.Positions, family.NodeDirections, parameter);
                    bool enteredZeroRoundingCell = PositionMapsHaveSameBits(regularized, fit.Positions);
                    if (!RemovesCertifiedContacts(input, regularized, family.Contacts)
                        || !PreservesStrictInvariants(input, regularized, fit.Bodies)
                        || !AllPlacedRectanglesFinite(input, regularized))
                    {
                        if (enteredZeroRoundingCell)
                            break;
                        continue;
                    }

                    ClusterScale scale = ClusterScale.Create(input, regularized, fit, physical, work);
                    for (int scaleExponent = 0; scaleExponent <= MaximumScaleExponent; scaleExponent++)
                    {
                        work.ScaleProbes++;
                        work.MaximumScaleExponent = Math.Max(work.MaximumScaleExponent, scaleExponent);
                        ScaleAttempt scaleAttempt = scale.TryAtExponent(
                            scaleExponent, out IReadOnlyDictionary<int, GraphPoint>? candidatePositions);
                        if (scaleAttempt == ScaleAttempt.FutureExponentsImpossible)
                            break;
                        if (scaleAttempt == ScaleAttempt.CandidateInvalid)
                            continue;
                        if (!distinctCandidateMaps.Add(candidatePositions))
                            continue;
                        ExactValidityResult exact = ExactValidityExceptIncident(
                            input, candidatePositions, fit.Bodies, physical, work);
                        if (!exact.IsValid)
                        {
                            if (exact.Failure is not null)
                                exactFailures.Record(exact.Failure);
                            continue;
                        }
                        IncidentConeFailure[] actualIncidentFailures = IncidentFailures(
                            input, candidatePositions, fit.Bodies).ToArray();
                        if (actualIncidentFailures.Length > 0)
                        {
                            incidentFailures.RecordBlockedCandidate(actualIncidentFailures);
                            continue;
                        }
                        Candidate candidate = Score(input, fit, candidatePositions, physical, parameterExponent, scaleExponent);
                        if (fitBest is null || candidate.CompareTo(fitBest) < 0)
                        {
                            fitBest = candidate;
                        }
                    }
                    if (enteredZeroRoundingCell)
                        break;
                }
            }

            if (fitBest is null)
            {
                var fitFailures = new List<RefusalData>();
                if (exactFailures.Count > 0)
                    fitFailures.Add(exactFailures.Summary("outside the finite exact line-avoidance event family."));
                if (incidentFailures.BlockedCandidates > 0)
                {
                    IncidentFailureSummary summary = incidentFailures.Summary;
                    fitFailures.Add(new RefusalData(
                        "incompatible fixed incident cone.",
                        summary.BodyIds,
                        summary.NodeIds,
                        summary.EdgeIds));
                }
                if (fitFailures.Count > 0)
                    failures.Add(AggregateFailures(
                        fitFailures, "outside the finite exact line-avoidance event family."));
                continue;
            }
            if (best is null || fitBest.CompareTo(best) < 0)
            {
                best = fitBest;
            }
        }

        if (best is null)
        {
            if (HasCertifiedFinitePlacementDomainExhaustion(input))
                throw Refusal(
                    "certified-family finite binary32 placement domain exhausted.",
                    bodies.Select(body => body.BodyId), Enumerable.Range(0, input.NodeContent.Count), physical.Select(edge => edge.Id));
            string[] reasons = failures.Select(failure => failure.Reason).Distinct(StringComparer.Ordinal).ToArray();
            if (reasons.Length == 1 && failures.Count == work.OrientationCombinations)
            {
                throw Refusal(
                    reasons[0],
                    failures.SelectMany(failure => failure.Bodies),
                    failures.SelectMany(failure => failure.Nodes),
                    failures.SelectMany(failure => failure.Edges));
            }
            if (failures.Count > 0)
            {
                RefusalData actual = AggregateFailures(
                    failures, "outside the finite exact line-avoidance event family.");
                string reason = failures.Count == work.OrientationCombinations
                    ? actual.Reason
                    : "outside the finite exact line-avoidance event family.";
                throw Refusal(reason, actual.Bodies, actual.Nodes, actual.Edges);
            }
            throw Refusal(
                "outside the finite exact line-avoidance event family.",
                bodies.Select(body => body.BodyId),
                Enumerable.Range(0, input.NodeContent.Count),
                physical.Select(edge => edge.Id));
        }

        OrganicBodyTemplate[] frozen = FreezeBodies(best.Fit, best.Positions);
        var translations = frozen.ToDictionary(
            body => body.BodyId,
            body => best.Positions[body.NodeIndices[0]]);
        return new(
            OrganicBodyTemplateFactory.FreezeDictionary(best.Positions.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeDictionary(translations.OrderBy(pair => pair.Key)),
            OrganicBodyTemplateFactory.FreezeList(frozen),
            input.Embedding,
            new PhysicalEmbeddingSeedCounters(
                work.OrientationCombinations,
                work.EventConstraints,
                work.RegularizedContacts,
                work.IndexedCandidates,
                work.ExactProbes,
                work.ScaleProbes,
                work.MaximumScaleExponent));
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
            if (!float.IsFinite(rect.X) || !float.IsFinite(rect.Y)
                || !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height)
                || rect.Width < 0f || rect.Height < 0f)
                throw new ArgumentException("Physical rectangles must be finite and non-negative.", nameof(input));
    }

    private static OrganicBodyTemplate[] NormalizeBodies(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> seed) => bodies
        .OrderBy(body => body.BodyId)
        .Select(body => body.Policy == OrganicBodyTemplatePolicy.EmbeddingDerived
            ? body with
            {
                NodeIndices = OrganicBodyTemplateFactory.FreezeList(body.NodeIndices
                    .OrderBy(node => seed[node].Y)
                    .ThenBy(node => seed[node].X)
                    .ThenBy(node => node)),
            }
            : body)
        .ToArray();

    private static IEnumerable<TemplateFit> EnumerateFits(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyDictionary<int, GraphPoint> seed)
    {
        OrganicBodyTemplate[] fixedBodies = bodies
            .Where(body => body.Policy == OrganicBodyTemplatePolicy.FixedReference).ToArray();
        int[][] optionOrder = fixedBodies.Select(body => Enumerable.Range(0, body.AllowedOrientations.Count)
            .Select(option => (Option: option, Error: OrientationFitError(
                body, body.AllowedOrientations[option], seed)))
            .OrderBy(item => item.Error)
            .ThenBy(item => item.Option)
            .Select(item => item.Option)
            .ToArray()).ToArray();
        var choice = new int[fixedBodies.Length];
        foreach (TemplateFit fit in Enumerate(0))
            yield return fit;

        IEnumerable<TemplateFit> Enumerate(int at)
        {
            if (at < fixedBodies.Length)
            {
                foreach (int option in optionOrder[at])
                {
                    choice[at] = option;
                    foreach (TemplateFit nested in Enumerate(at + 1))
                        yield return nested;
                }
                yield break;
            }

            var positions = seed.ToDictionary(pair => pair.Key, pair => pair.Value);
            var selected = bodies.ToDictionary(body => body.BodyId, body => body);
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
                int anchor = body.NodeIndices[0];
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
            }
            yield return new TemplateFit(
                selected.Values.OrderBy(body => body.BodyId).ToArray(),
                positions,
                OrganicBodyTemplateFactory.FreezeList(choice.ToArray()));
        }
    }

    private static double OrientationFitError(
        OrganicBodyTemplate body,
        OrganicTemplateOrientation orientation,
        IReadOnlyDictionary<int, GraphPoint> seed)
    {
        GraphPoint[] transformed = body.NodeIndices
            .Select(node => Transform(body.LocalPositions[node], orientation)).ToArray();
        double templateX = transformed.Average(point => (double)point.X);
        double templateY = transformed.Average(point => (double)point.Y);
        double seedX = body.NodeIndices.Average(node => (double)seed[node].X);
        double seedY = body.NodeIndices.Average(node => (double)seed[node].Y);
        double result = 0d;
        for (int index = 0; index < body.NodeIndices.Count; index++)
        {
            int node = body.NodeIndices[index];
            double dx = transformed[index].X - templateX + seedX - seed[node].X;
            double dy = transformed[index].Y - templateY + seedY - seed[node].Y;
            result += (dx * dx) + (dy * dy);
        }
        return result;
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
                ExactRect firstRect = Place(input.NodeClearance[a], fit.Positions[a], HalfGap(input));
                ExactRect secondRect = Place(input.NodeClearance[b], fit.Positions[b], HalfGap(input));
                if (!firstRect.Overlaps(secondRect))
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
        IReadOnlyList<PlanarEdge> physical,
        WorkCounters work)
    {
        var contacts = InitialContacts(input, fit.Positions, physical, work).ToArray();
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
        foreach ((int first, int second) in NodePairCandidates(input, fit.Positions, HalfGap(input)))
        {
            work.IndexedCandidates++;
            work.ExactProbes++;
            if (!Place(input.NodeClearance[first], fit.Positions[first], Fraction.Zero).Overlaps(
                    Place(input.NodeClearance[second], fit.Positions[second], Fraction.Zero)))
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
            if (incident.PreferredSides.Any(side => IsInCone(side, memberPoint, otherPoint)))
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
        if (avoidance.Count > int.MaxValue / 2)
            return JointFamily.Failed(contacts);
        int avoidanceRadius = 2 * avoidance.Count;
        for (int variable = 0; variable < variableCount; variable++)
        {
            bool found = false;
            int? preferred = PreferredContactNormalCoefficient(
                input, fit.Positions, contacts, units[variable / 2], x: variable % 2 == 0);
            IEnumerable<int> candidates = preferred.HasValue
                ? new[] { preferred.Value }.Concat(SymmetricIntegers(avoidanceRadius)).Distinct()
                : SymmetricIntegers(avoidanceRadius);
            foreach (int value in candidates)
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
        EventConstraint[] events = EventPolynomials(input, fit.Positions, directions, fit.Bodies).ToArray();
        int zeroEvent = Array.FindIndex(events, item => item.Polynomial.IsZero);
        if (zeroEvent >= 0)
            return JointFamily.Failed(
                contacts, events.Length, events[zeroEvent].ToFailure(fit.Bodies));
        int startingParameterExponent = FirstRootFreeReciprocalExponent(
            events.Select(item => item.Polynomial));
        return startingParameterExponent < 0
            ? JointFamily.Failed(contacts, events.Length)
            : new JointFamily(true, directions, contacts, events.Length, startingParameterExponent, null);
    }

    private static int? PreferredContactNormalCoefficient(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<Contact> contacts,
        MovableUnit unit,
        bool x)
    {
        Contact? selected = contacts
            .Where(contact => unit.Nodes.Contains(contact.Node)
                && !unit.Nodes.Contains(contact.Edge.A)
                && !unit.Nodes.Contains(contact.Edge.B))
            .OrderBy(contact => contact.Edge.Id)
            .ThenBy(contact => contact.Node)
            .Select(contact => (Contact?)contact)
            .FirstOrDefault();
        if (!selected.HasValue)
            return null;
        GraphPoint a = Endpoint(input, positions, selected.Value.Edge.A);
        GraphPoint b = Endpoint(input, positions, selected.Value.Edge.B);
        Fraction edgeX = Fraction.FromFloat(b.X) - Fraction.FromFloat(a.X);
        Fraction edgeY = Fraction.FromFloat(b.Y) - Fraction.FromFloat(a.Y);
        Fraction normalX = -edgeY;
        Fraction normalY = edgeX;
        if (normalX.Sign > 0 || (normalX.Sign == 0 && normalY.Sign > 0))
        {
            normalX = -normalX;
            normalY = -normalY;
        }
        BigInteger denominator = LeastCommonMultiple(normalX.Denominator, normalY.Denominator);
        BigInteger integerX = normalX.Numerator * (denominator / normalX.Denominator);
        BigInteger integerY = normalY.Numerator * (denominator / normalY.Denominator);
        BigInteger divisor = BigInteger.GreatestCommonDivisor(BigInteger.Abs(integerX), BigInteger.Abs(integerY));
        if (!divisor.IsZero)
        {
            integerX /= divisor;
            integerY /= divisor;
        }
        BigInteger value = x ? integerX : integerY;
        return value >= int.MinValue && value <= int.MaxValue ? (int)value : null;
    }

    private static BigInteger LeastCommonMultiple(BigInteger first, BigInteger second) =>
        BigInteger.Abs((first / BigInteger.GreatestCommonDivisor(first, second)) * second);

    private static IEnumerable<MovableUnit> MovableUnits(
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlySet<int> blockerNodes)
    {
        int variable = 0;
        OrganicBodyTemplate[] ordered = bodies.OrderBy(body => body.NodeIndices.Any(blockerNodes.Contains))
            .ThenBy(body => body.BodyId).ToArray();
        foreach (OrganicBodyTemplate body in ordered)
        {
            int[] nodes = body.NodeIndices.ToArray();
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
        Fraction pbx = Fraction.FromFloat(pb.X) - Fraction.FromFloat(pa.X);
        Fraction pby = Fraction.FromFloat(pb.Y) - Fraction.FromFloat(pa.Y);
        Fraction pcx = Fraction.FromFloat(pc.X) - Fraction.FromFloat(pa.X);
        Fraction pcy = Fraction.FromFloat(pc.Y) - Fraction.FromFloat(pa.Y);
        SparsePolynomial first = (acy * pbx)
            - (acx * pby)
            + (abx * pcy)
            - (aby * pcx);
        SparsePolynomial second = (abx * acy) - (aby * acx);
        return (first, second);
    }

    private static IEnumerable<EventConstraint> EventPolynomials(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        IReadOnlyList<OrganicBodyTemplate> bodies)
    {
        foreach (PlanarEdge edge in input.Embedding.AcceptedEdges.OrderBy(edge => edge.Id))
        {
            yield return new EventConstraint(
                SquaredDistance(input, positions, directions, edge.A, edge.B),
                EventInvariant.AcceptedEdgeNondegeneracy,
                NodeA: edge.A, NodeB: edge.B, EdgeA: edge.Id);
            for (int node = 0; node < input.NodeContent.Count; node++)
            {
                if (node == edge.A || node == edge.B)
                    continue;
                yield return new EventConstraint(
                    Determinant(input, positions, directions, edge.A, edge.B, node),
                    EventInvariant.AcceptedEdgeForeignVertex,
                    NodeA: edge.A, NodeB: edge.B, NodeC: node, EdgeA: edge.Id);
            }
        }

        IReadOnlyDictionary<int, PlanarEdge> acceptedById = input.Embedding.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> rotation) in input.Embedding.Rotation.OrderBy(pair => pair.Key))
        for (int first = 0; first < rotation.Count; first++)
        for (int second = first + 1; second < rotation.Count; second++)
        {
            PlanarEdge a = acceptedById[rotation[first]];
            PlanarEdge b = acceptedById[rotation[second]];
            int otherA = a.A == node ? a.B : a.A;
            int otherB = b.A == node ? b.B : b.A;
            yield return new EventConstraint(
                Determinant(input, positions, directions, node, otherA, otherB),
                EventInvariant.AcceptedRotation,
                NodeA: node, NodeB: otherA, NodeC: otherB, EdgeA: a.Id, EdgeB: b.Id);
        }
        foreach (IReadOnlyList<int> face in input.Embedding.ProtectedFaces)
            yield return new EventConstraint(
                Area(input, positions, directions, face),
                EventInvariant.ProtectedFace,
                Face: face);
        foreach (OrganicPhysicalPrecedence precedence in input.Precedence)
        {
            Quadratic y = CoordinateDifference(
                input, positions, directions, precedence.BeforeNode, precedence.AfterNode, y: true);
            Quadratic controlling = y.IsZero
                ? CoordinateDifference(
                    input, positions, directions, precedence.BeforeNode, precedence.AfterNode, y: false)
                : y;
            yield return new EventConstraint(
                controlling,
                EventInvariant.PhysicalPrecedence,
                NodeA: precedence.BeforeNode, NodeB: precedence.AfterNode);
        }
        foreach (OrganicBodyTemplate body in bodies.Where(
            body => body.Policy == OrganicBodyTemplatePolicy.EmbeddingDerived))
        for (int index = 1; index < body.NodeIndices.Count; index++)
        {
            int before = body.NodeIndices[index - 1];
            int after = body.NodeIndices[index];
            Quadratic y = RawCoordinateDifference(positions, directions, before, after, y: true);
            Quadratic controlling = y.IsZero
                ? RawCoordinateDifference(positions, directions, before, after, y: false)
                : y;
            yield return new EventConstraint(
                controlling,
                EventInvariant.EmbeddingDerivedMemberOrder,
                BodyId: body.BodyId, NodeA: before, NodeB: after);
        }
        IReadOnlyDictionary<int, PlanarEdge> byId = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (incident.PreferredSides.Contains(OrganicTemplateSide.Any))
                continue;
            if (!byId.TryGetValue(incident.EdgeId, out PlanarEdge edge))
                continue;
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            Quadratic x = CoordinateDifference(input, positions, directions, incident.MemberNode, other, y: false);
            Quadratic y = CoordinateDifference(input, positions, directions, incident.MemberNode, other, y: true);
            yield return new EventConstraint(
                x + y, EventInvariant.IncidentConeBoundary,
                BodyId: body.BodyId, NodeA: incident.MemberNode, NodeB: other,
                EdgeA: incident.EdgeId);
            yield return new EventConstraint(
                x - y, EventInvariant.IncidentConeBoundary,
                BodyId: body.BodyId, NodeA: incident.MemberNode, NodeB: other,
                EdgeA: incident.EdgeId);
        }
    }

    private static RefusalData EventFailure(
        string reason,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IEnumerable<int> nodes,
        IEnumerable<int> edges)
    {
        int[] actualNodes = nodes.Distinct().Order().ToArray();
        HashSet<int> nodeSet = actualNodes.ToHashSet();
        return new RefusalData(
            reason,
            bodies.Where(body => body.NodeIndices.Any(nodeSet.Contains))
                .Select(body => body.BodyId).Distinct().Order().ToArray(),
            actualNodes,
            edges.Distinct().Order().ToArray());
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
            if (incident.PreferredSides.Any(side => IsInCone(side, default, relative))) forward++;
            if (incident.PreferredSides.Any(side => IsInCone(side, relative, default))) reverse++;
        }
        if (reverse <= forward)
            return;
        foreach (int node in directions.Keys.ToArray())
            directions[node] = new GraphPoint(-directions[node].X, -directions[node].Y);
    }

    private static bool RemovesCertifiedContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<Contact> contacts)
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
        foreach (OrganicBodyTemplate body in bodies.Where(
            body => body.Policy == OrganicBodyTemplatePolicy.EmbeddingDerived))
        for (int index = 1; index < body.NodeIndices.Count; index++)
            if (!RawPrecedes(positions, body.NodeIndices[index - 1], body.NodeIndices[index]))
                return false;
        foreach (IReadOnlyList<int> face in input.Embedding.ProtectedFaces)
        {
            int expected = AreaSign(input, input.Embedding.SeedPositions, face);
            if (expected == 0 || AreaSign(input, positions, face) != expected)
                return false;
        }
        return RotationMatches(input, positions);
    }

    private static ExactValidityResult ExactValidityExceptIncident(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyTemplate> bodies,
        IReadOnlyList<PlanarEdge> physical,
        WorkCounters work)
    {
        if (!AllPlacedRectanglesFinite(input, positions))
            return ExactValidityResult.Invalid;
        if (!PreservesStrictInvariants(input, positions, bodies))
            return ExactValidityResult.Invalid;
        foreach ((int first, int second) in NodePairCandidates(input, positions, HalfGap(input)))
        {
            work.IndexedCandidates++;
            work.ExactProbes++;
            if (Place(input.NodeClearance[first], positions[first], HalfGap(input)).Overlaps(
                    Place(input.NodeClearance[second], positions[second], HalfGap(input))))
                return ExactValidityResult.Invalid;
            work.ExactProbes++;
            if (Place(input.NodeContent[first], positions[first], Fraction.Zero).Overlaps(
                    Place(input.NodeContent[second], positions[second], Fraction.Zero)))
                return ExactValidityResult.Invalid;
        }
        Fraction edgeGrow = Fraction.FromFloat(input.NodeGap);
        foreach ((PlanarEdge edge, int node) in SegmentNodeCandidates(input, positions, physical, edgeGrow))
        {
            work.IndexedCandidates++;
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            work.ExactProbes++;
            if (Place(input.NodeClearance[node], positions[node], edgeGrow).IntersectsSegment(a, b))
                return ExactValidityResult.Invalid;
        }
        foreach ((PlanarEdge a, PlanarEdge b) in SegmentPairCandidates(input, positions, input.Embedding.AcceptedEdges))
        {
            work.IndexedCandidates++;
            bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
            work.ExactProbes++;
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                Endpoint(input, positions, a.A), Endpoint(input, positions, a.B),
                Endpoint(input, positions, b.A), Endpoint(input, positions, b.B));
            if ((!shared && kind != SegmentIntersectionKind.None)
                || (shared && kind != SegmentIntersectionKind.SharedEndpoint))
                return ExactValidityResult.Invalid;
        }
        foreach (PlanarEdge edge in input.Embedding.AcceptedEdges.OrderBy(edge => edge.Id))
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            if (a.X == b.X && a.Y == b.Y)
            {
                return new ExactValidityResult(
                    false,
                    EventFailure(
                        "accepted edge collapsed after certified scale probe.", bodies,
                        [edge.A, edge.B], [edge.Id]));
            }
        }
        return ExactValidityResult.Valid;
    }

    private static IEnumerable<IncidentConeFailure> IncidentFailures(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyTemplate> bodies)
    {
        IReadOnlyDictionary<int, PlanarEdge> byId = PhysicalById(input.Embedding);
        foreach (OrganicBodyTemplate body in bodies)
        foreach (OrganicIncidentPreference incident in body.IncidentPreferences)
        {
            if (!byId.TryGetValue(incident.EdgeId, out PlanarEdge edge))
            {
                yield return new IncidentConeFailure(body.BodyId, incident.MemberNode, incident.EdgeId);
                continue;
            }
            int other = edge.A == incident.MemberNode ? edge.B : edge.A;
            GraphPoint memberPoint = Endpoint(input, positions, incident.MemberNode);
            GraphPoint otherPoint = Endpoint(input, positions, other);
            if (!incident.PreferredSides.Any(side => IsInCone(side, memberPoint, otherPoint)))
                yield return new IncidentConeFailure(body.BodyId, incident.MemberNode, incident.EdgeId);
        }
    }

    private static Candidate Score(
        PhysicalEmbeddingSeedInput input,
        TemplateFit fit,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical,
        int parameterExponent,
        int scaleExponent)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        for (int node = 0; node < input.NodeClearance.Count; node++)
        {
            ExactRect rect = Place(input.NodeClearance[node], positions[node], Fraction.Zero);
            minX = Math.Min(minX, rect.Left.ToDouble());
            minY = Math.Min(minY, rect.Top.ToDouble());
            maxX = Math.Max(maxX, rect.Right.ToDouble());
            maxY = Math.Max(maxY, rect.Bottom.ToDouble());
        }
        double length = physical.Sum(edge =>
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            double dx = (double)a.X - b.X;
            double dy = (double)a.Y - b.Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        });
        double perturbation = positions.Sum(pair =>
        {
            GraphPoint a = Endpoint(input, positions, pair.Key);
            GraphPoint b = Endpoint(input, input.Embedding.SeedPositions, pair.Key);
            double dx = (double)a.X - b.X;
            double dy = (double)a.Y - b.Y;
            return (dx * dx) + (dy * dy);
        });
        return new Candidate(
            fit,
            OrganicBodyTemplateFactory.FreezeDictionary(positions.OrderBy(pair => pair.Key)),
            fit.OrientationChoices,
            (maxX - minX) * (maxY - minY),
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
            int[] nodes = body.NodeIndices.ToArray();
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
        private readonly IReadOnlyDictionary<int, GraphPoint> _positions;
        private readonly TemplateFit _fit;
        private readonly int[] _cluster;
        private readonly IReadOnlyDictionary<int, GraphPoint> _origin;

        private ClusterScale(
            IReadOnlyDictionary<int, GraphPoint> positions,
            TemplateFit fit,
            int[] cluster,
            IReadOnlyDictionary<int, GraphPoint> origin)
        {
            _positions = positions;
            _fit = fit;
            _cluster = cluster;
            _origin = origin;
        }

        internal static ClusterScale Create(
            PhysicalEmbeddingSeedInput input,
            IReadOnlyDictionary<int, GraphPoint> positions,
            TemplateFit fit,
            IReadOnlyList<PlanarEdge> physical,
            WorkCounters work)
        {
            var sets = new DisjointSet(input.NodeContent.Count);
            foreach (OrganicBodyTemplate body in fit.Bodies)
                foreach (int node in body.NodeIndices.Skip(1))
                    sets.Union(body.NodeIndices[0], node);
            foreach (PlanarEdge edge in physical)
                sets.Union(edge.A, edge.B);
            foreach ((int first, int second) in NodePairCandidates(input, positions, Fraction.Zero))
            {
                work.IndexedCandidates++;
                work.ExactProbes++;
                if (Place(input.NodeClearance[first], positions[first], Fraction.Zero).Overlaps(
                        Place(input.NodeClearance[second], positions[second], Fraction.Zero)))
                    sets.Union(first, second);
            }
            foreach ((PlanarEdge edge, int node) in SegmentNodeCandidates(
                input, positions, physical, Fraction.Zero))
            {
                work.IndexedCandidates++;
                work.ExactProbes++;
                if (Place(input.NodeClearance[node], positions[node], Fraction.Zero).IntersectsSegment(
                        Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B)))
                {
                    sets.Union(edge.A, node);
                    sets.Union(edge.B, node);
                }
            }
            int[] cluster = Enumerable.Range(0, input.NodeContent.Count).Select(sets.Find).ToArray();
            var origin = cluster.Select((root, node) => (root, node)).GroupBy(item => item.root)
                .ToDictionary(
                    group => group.Key,
                    group => new GraphPoint(
                        (float)group.Average(item => (double)positions[item.node].X),
                        (float)group.Average(item => (double)positions[item.node].Y)));
            return new ClusterScale(positions, fit, cluster, origin);
        }

        internal ScaleAttempt TryAtExponent(
            int exponent,
            out IReadOnlyDictionary<int, GraphPoint> scaled)
        {
            if (exponent == 0)
            {
                scaled = _positions;
                return ScaleAttempt.Success;
            }

            double factor = Math.ScaleB(1d, exponent);
            var result = new Dictionary<int, GraphPoint>(_positions.Count);
            foreach (OrganicBodyTemplate body in _fit.Bodies)
            {
                int anchor = body.NodeIndices[0];
                GraphPoint origin = _origin[_cluster[anchor]];
                if (!TryScale(_positions[anchor], origin, factor, out GraphPoint anchorPosition))
                {
                    scaled = null!;
                    return ScaleAttempt.FutureExponentsImpossible;
                }
                foreach (int node in body.NodeIndices)
                {
                    GraphPoint point;
                    if (body.Policy == OrganicBodyTemplatePolicy.FixedReference)
                    {
                        double x = (double)anchorPosition.X + body.LocalPositions[node].X;
                        double y = (double)anchorPosition.Y + body.LocalPositions[node].Y;
                        if (!TryToFinitePoint(x, y, out point))
                        {
                            scaled = null!;
                            return ScaleAttempt.CandidateInvalid;
                        }
                    }
                    else if (!TryScale(_positions[node], origin, factor, out point))
                    {
                        scaled = null!;
                        return ScaleAttempt.FutureExponentsImpossible;
                    }
                    result[node] = point;
                }
            }
            scaled = result;
            return ScaleAttempt.Success;
        }

        private static bool TryScale(
            GraphPoint point,
            GraphPoint origin,
            double factor,
            out GraphPoint scaled) => TryToFinitePoint(
                origin.X + (((double)point.X - origin.X) * factor),
                origin.Y + (((double)point.Y - origin.Y) * factor),
                out scaled);

        private static bool TryToFinitePoint(double x, double y, out GraphPoint point)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)
                || x is < -float.MaxValue or > float.MaxValue
                || y is < -float.MaxValue or > float.MaxValue)
            {
                point = default;
                return false;
            }
            point = new GraphPoint((float)x, (float)y);
            return Finite(point);
        }
    }

    private enum ScaleAttempt
    {
        Success,
        CandidateInvalid,
        FutureExponentsImpossible,
    }

    private static IEnumerable<(int First, int Second)> NodePairCandidates(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        Fraction clearanceGrow)
    {
        var entries = Enumerable.Range(0, input.NodeContent.Count).Select(node =>
        {
            var content = Place(input.NodeContent[node], positions[node], Fraction.Zero).BroadBounds;
            var clearance = Place(input.NodeClearance[node], positions[node], clearanceGrow).BroadBounds;
            return new DeterministicAabbIndex<int>.Entry(
                node, node, DeterministicAabbIndex<int>.Bounds.Enclose(content, clearance));
        }).ToArray();
        var index = new DeterministicAabbIndex<int>(entries);
        var pairs = new SortedSet<(int First, int Second)>();
        foreach (var entry in entries.OrderBy(entry => entry.StableId))
        foreach (var other in index.Query(entry.Box))
            if (entry.Value < other.Value)
                pairs.Add((entry.Value, other.Value));
        return pairs;
    }

    private static IEnumerable<(PlanarEdge Edge, int Node)> SegmentNodeCandidates(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges,
        Fraction clearanceGrow)
    {
        var nodeEntries = Enumerable.Range(0, input.NodeClearance.Count).Select(node =>
            new DeterministicAabbIndex<int>.Entry(
                node,
                node,
                Place(input.NodeClearance[node], positions[node], clearanceGrow).BroadBounds)).ToArray();
        var index = new DeterministicAabbIndex<int>(nodeEntries);
        var candidates = new SortedDictionary<(int EdgeId, int Node), PlanarEdge>();
        foreach (PlanarEdge edge in edges.OrderBy(edge => edge.Id))
        {
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            foreach (var entry in index.Query(DeterministicAabbIndex<int>.Bounds.FromSegment(a, b)))
                if (entry.Value != edge.A && entry.Value != edge.B)
                    candidates.TryAdd((edge.Id, entry.Value), edge);
        }
        return candidates.Select(pair => (pair.Value, pair.Key.Node));
    }

    private static IEnumerable<(PlanarEdge First, PlanarEdge Second)> SegmentPairCandidates(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges)
    {
        var entries = edges.OrderBy(edge => edge.Id).Select(edge =>
            new DeterministicAabbIndex<PlanarEdge>.Entry(
                edge.Id,
                edge,
                DeterministicAabbIndex<PlanarEdge>.Bounds.FromSegment(
                    Endpoint(input, positions, edge.A), Endpoint(input, positions, edge.B)))).ToArray();
        var index = new DeterministicAabbIndex<PlanarEdge>(entries);
        var pairs = new SortedDictionary<(int First, int Second), (PlanarEdge, PlanarEdge)>();
        foreach (var entry in entries)
        foreach (var other in index.Query(entry.Box))
            if (entry.Value.Id < other.Value.Id)
                pairs.TryAdd((entry.Value.Id, other.Value.Id), (entry.Value, other.Value));
        return pairs.Values;
    }

    private static IEnumerable<Contact> InitialContacts(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> physical,
        WorkCounters work)
    {
        foreach ((PlanarEdge edge, int node) in SegmentNodeCandidates(
            input, positions, physical, Fraction.Zero))
        {
            work.IndexedCandidates++;
            GraphPoint a = Endpoint(input, positions, edge.A);
            GraphPoint b = Endpoint(input, positions, edge.B);
            work.ExactProbes++;
            if (!ExactDeterminant(a, b, Endpoint(input, positions, node)).IsZero)
                continue;
            work.ExactProbes++;
            if (Place(input.NodeClearance[node], positions[node], Fraction.Zero).IntersectsSegment(a, b))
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

    private static Quadratic SquaredDistance(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        int a,
        int b)
    {
        GraphPoint pa = Endpoint(input, positions, a);
        GraphPoint pb = Endpoint(input, positions, b);
        Fraction x = Fraction.FromFloat(pb.X) - Fraction.FromFloat(pa.X);
        Fraction y = Fraction.FromFloat(pb.Y) - Fraction.FromFloat(pa.Y);
        Fraction dx = Fraction.FromFloat(directions[b].X) - Fraction.FromFloat(directions[a].X);
        Fraction dy = Fraction.FromFloat(directions[b].Y) - Fraction.FromFloat(directions[a].Y);
        return new(
            (x * x) + (y * y),
            (new Fraction(2) * x * dx) + (new Fraction(2) * y * dy),
            (dx * dx) + (dy * dy));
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

    private static Quadratic RawCoordinateDifference(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        int before,
        int after,
        bool y)
    {
        GraphPoint a = positions[before];
        GraphPoint b = positions[after];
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
            var rays = expected.Select(edgeId =>
            {
                PlanarEdge edge = byId[edgeId];
                int other = edge.A == node ? edge.B : edge.A;
                return (EdgeId: edgeId, Endpoint: Endpoint(input, positions, other));
            }).ToArray();
            int[] actual = ExactCyclicRotation.Order(centre, rays);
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

    internal static bool IsInCone(OrganicTemplateSide side, GraphPoint member, GraphPoint other)
    {
        Fraction dx = Fraction.FromFloat(other.X) - Fraction.FromFloat(member.X);
        Fraction dy = Fraction.FromFloat(other.Y) - Fraction.FromFloat(member.Y);
        Fraction absX = dx.Sign < 0 ? -dx : dx;
        Fraction absY = dy.Sign < 0 ? -dy : dy;
        return side switch
        {
            OrganicTemplateSide.Any => true,
            OrganicTemplateSide.Top => dy.Sign < 0 && -dy > absX,
            OrganicTemplateSide.Right => dx.Sign > 0 && dx > absY,
            OrganicTemplateSide.Bottom => dy.Sign > 0 && dy > absX,
            OrganicTemplateSide.Left => dx.Sign < 0 && -dx > absY,
            _ => false,
        };
    }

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

    private static bool RawPrecedes(
        IReadOnlyDictionary<int, GraphPoint> positions,
        int before,
        int after)
    {
        GraphPoint a = positions[before];
        GraphPoint b = positions[after];
        return a.Y < b.Y || (a.Y == b.Y && a.X < b.X);
    }

    private static GraphPoint Endpoint(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        int node)
    {
        GraphRect rect = input.NodeContent[node];
        float left = rect.X + positions[node].X;
        float top = rect.Y + positions[node].Y;
        return new(left + (rect.Width / 2f), top + (rect.Height / 2f));
    }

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

    internal static int FirstRootFreeReciprocalExponent(
        IReadOnlyList<(float C0, float C1, float C2)> coefficients) =>
        FirstRootFreeReciprocalExponent(coefficients.Select(value => new Quadratic(
            Fraction.FromFloat(value.C0), Fraction.FromFloat(value.C1), Fraction.FromFloat(value.C2))));

    internal static int FirstRootFreeReciprocalExponentForEvents(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> directions,
        IReadOnlyList<OrganicBodyTemplate> bodies) =>
        FirstRootFreeReciprocalExponent(
            EventPolynomials(input, positions, directions, bodies).Select(item => item.Polynomial));

    private static int FirstRootFreeReciprocalExponent(IEnumerable<Quadratic> polynomials)
    {
        Quadratic[] relevant = polynomials.ToArray();
        if (relevant.Any(polynomial => polynomial.IsZero))
            return -1;
        for (int exponent = 0; exponent <= MaximumParameterExponent; exponent++)
        {
            Fraction parameter = Fraction.FromFloat(MathF.ScaleB(1f, -exponent));
            if (relevant.All(polynomial => !polynomial.HasPositiveRootAtMost(parameter)))
                return exponent;
        }
        return -1;
    }

    private static IEnumerable<int> ReciprocalPowerExponents(int startingExponent) =>
        Enumerable.Range(startingExponent, MaximumParameterExponent - startingExponent + 1);

    private static bool HasCertifiedFinitePlacementDomainExhaustion(PhysicalEmbeddingSeedInput input) =>
        input.NodeContent.Count > 4
        && input.NodeContent.All(rect => rect.Width == float.MaxValue && rect.Height == float.MaxValue);

    internal static bool PositionMapsHaveSameBits(
        IReadOnlyDictionary<int, GraphPoint> first,
        IReadOnlyDictionary<int, GraphPoint> second) =>
        first.Count == second.Count
        && first.All(pair => second.TryGetValue(pair.Key, out GraphPoint point)
            && BitConverter.SingleToInt32Bits(pair.Value.X) == BitConverter.SingleToInt32Bits(point.X)
            && BitConverter.SingleToInt32Bits(pair.Value.Y) == BitConverter.SingleToInt32Bits(point.Y));

    private static bool Finite(GraphPoint point) => float.IsFinite(point.X) && float.IsFinite(point.Y);

    private static Fraction HalfGap(PhysicalEmbeddingSeedInput input) =>
        Fraction.FromFloat(input.NodeGap) / new Fraction(2);

    private static bool AllPlacedRectanglesFinite(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        for (int node = 0; node < input.NodeContent.Count; node++)
            if (!ExactRect.TryPlace(input.NodeContent[node], positions[node], Fraction.Zero, out _)
                || !ExactRect.TryPlace(input.NodeClearance[node], positions[node], Fraction.Zero, out _))
                return false;
        return true;
    }

    private static ExactRect Place(GraphRect rect, GraphPoint position, Fraction grow)
    {
        if (!ExactRect.TryPlace(rect, position, grow, out ExactRect placed))
            throw new InvalidOperationException("Non-finite binary32 rectangle placement reached exact validation.");
        return placed;
    }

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

    private static RefusalData AggregateFailures(
        IEnumerable<RefusalData> failures,
        string mixedReason)
    {
        RefusalData[] actual = failures.ToArray();
        string[] reasons = actual.Select(failure => failure.Reason)
            .Distinct(StringComparer.Ordinal).ToArray();
        return new RefusalData(
            reasons.Length == 1 ? reasons[0] : mixedReason,
            actual.SelectMany(failure => failure.Bodies).Distinct().Order().ToArray(),
            actual.SelectMany(failure => failure.Nodes).Distinct().Order().ToArray(),
            actual.SelectMany(failure => failure.Edges).Distinct().Order().ToArray());
    }

    private sealed record TemplateFit(
        IReadOnlyList<OrganicBodyTemplate> Bodies,
        IReadOnlyDictionary<int, GraphPoint> Positions,
        IReadOnlyList<int> OrientationChoices);

    private sealed record JointFamily(
        bool Certified,
        IReadOnlyDictionary<int, GraphPoint> NodeDirections,
        IReadOnlyList<Contact> Contacts,
        int EventCount,
        int StartingParameterExponent,
        RefusalData? Failure)
    {
        internal static JointFamily Failed(
            IReadOnlyList<Contact> contacts,
            int eventCount = 0,
            RefusalData? failure = null) => new(
                false, new Dictionary<int, GraphPoint>(), contacts, eventCount, -1, failure);
    }

    private enum EventInvariant
    {
        AcceptedEdgeNondegeneracy,
        AcceptedEdgeForeignVertex,
        AcceptedRotation,
        ProtectedFace,
        PhysicalPrecedence,
        EmbeddingDerivedMemberOrder,
        IncidentConeBoundary,
    }

    private readonly record struct EventConstraint(
        Quadratic Polynomial,
        EventInvariant Invariant,
        int BodyId = int.MinValue,
        int NodeA = int.MinValue,
        int NodeB = int.MinValue,
        int NodeC = int.MinValue,
        int EdgeA = int.MinValue,
        int EdgeB = int.MinValue,
        IReadOnlyList<int>? Face = null)
    {
        internal RefusalData ToFailure(IReadOnlyList<OrganicBodyTemplate> bodies)
        {
            IEnumerable<int> nodes = Face is not null
                ? Face
                : new[] { NodeA, NodeB, NodeC }.Where(node => node != int.MinValue);
            IEnumerable<int> edges = new[] { EdgeA, EdgeB }
                .Where(edge => edge != int.MinValue);
            string reason = Invariant switch
            {
                EventInvariant.AcceptedEdgeNondegeneracy =>
                    "accepted-edge nondegeneracy event is identically zero.",
                EventInvariant.AcceptedEdgeForeignVertex =>
                    "accepted-edge foreign-vertex orientation event is identically zero.",
                EventInvariant.AcceptedRotation =>
                    "accepted rotation event is identically zero.",
                EventInvariant.ProtectedFace =>
                    "protected-face orientation event is identically zero.",
                EventInvariant.PhysicalPrecedence =>
                    "physical precedence event is identically zero.",
                EventInvariant.EmbeddingDerivedMemberOrder =>
                    "embedding-derived member-order event is identically zero.",
                EventInvariant.IncidentConeBoundary =>
                    "incident-cone boundary event is identically zero.",
                _ => throw new InvalidOperationException("Unknown physical seed event invariant."),
            };
            if (BodyId == int.MinValue)
                return EventFailure(reason, bodies, nodes, edges);
            return new RefusalData(
                reason, [BodyId], nodes.Distinct().Order().ToArray(),
                edges.Distinct().Order().ToArray());
        }
    }
    private readonly record struct Contact(PlanarEdge Edge, int Node);
    private sealed record MovableUnit(int Index, IReadOnlyList<int> Nodes);
    private sealed record RefusalData(
        string Reason,
        int[] Bodies,
        int[] Nodes,
        int[] Edges);

    private readonly record struct ExactValidityResult(bool IsValid, RefusalData? Failure)
    {
        internal static ExactValidityResult Valid => new(true, null);
        internal static ExactValidityResult Invalid => new(false, null);
    }

    private sealed class RefusalTracker
    {
        private readonly SortedSet<string> _reasons = new(StringComparer.Ordinal);
        private readonly SortedSet<int> _bodies = [];
        private readonly SortedSet<int> _nodes = [];
        private readonly SortedSet<int> _edges = [];

        internal int Count { get; private set; }

        internal void Record(RefusalData failure)
        {
            Count++;
            _reasons.Add(failure.Reason);
            _bodies.UnionWith(failure.Bodies);
            _nodes.UnionWith(failure.Nodes);
            _edges.UnionWith(failure.Edges);
        }

        internal RefusalData Summary(string mixedReason) => new(
            _reasons.Count == 1 ? _reasons.Min! : mixedReason,
            _bodies.ToArray(), _nodes.ToArray(), _edges.ToArray());
    }

    private readonly record struct ExactRect(Fraction Left, Fraction Top, Fraction Right, Fraction Bottom)
    {
        internal DeterministicAabbIndex<int>.Bounds BroadBounds =>
            DeterministicAabbIndex<int>.Bounds.FromExactEndpoints(
                Left.ToDouble(), Top.ToDouble(), Right.ToDouble(), Bottom.ToDouble());

        internal static bool TryPlace(
            GraphRect rect,
            GraphPoint position,
            Fraction grow,
            out ExactRect placed)
        {
            float left = rect.X + position.X;
            float top = rect.Y + position.Y;
            float right = left + rect.Width;
            float bottom = top + rect.Height;
            if (!float.IsFinite(left) || !float.IsFinite(top)
                || !float.IsFinite(right) || !float.IsFinite(bottom))
            {
                placed = default;
                return false;
            }
            placed = new(
                Fraction.FromFloat(left) - grow,
                Fraction.FromFloat(top) - grow,
                Fraction.FromFloat(right) + grow,
                Fraction.FromFloat(bottom) + grow);
            return true;
        }

        internal bool Overlaps(ExactRect other) =>
            Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

        internal bool IntersectsSegment(GraphPoint a, GraphPoint b)
        {
            Fraction low = Fraction.Zero;
            Fraction high = Fraction.One;
            return Clip(Fraction.FromFloat(a.X), Fraction.FromFloat(b.X), Left, Right, ref low, ref high)
                && Clip(Fraction.FromFloat(a.Y), Fraction.FromFloat(b.Y), Top, Bottom, ref low, ref high);
        }

        private static bool Clip(
            Fraction origin,
            Fraction endpoint,
            Fraction minimum,
            Fraction maximum,
            ref Fraction low,
            ref Fraction high)
        {
            Fraction delta = endpoint - origin;
            if (delta.IsZero)
                return origin >= minimum && origin <= maximum;
            Fraction first = (minimum - origin) / delta;
            Fraction second = (maximum - origin) / delta;
            if (first > second)
                (first, second) = (second, first);
            if (first > low) low = first;
            if (second < high) high = second;
            return low <= high;
        }
    }

    private sealed record Candidate(
        TemplateFit Fit,
        IReadOnlyDictionary<int, GraphPoint> Positions,
        IReadOnlyList<int> OrientationChoices,
        double Area,
        double EdgeLength,
        double Perturbation,
        int ParameterExponent,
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
            compare = LexicographicOrientationChoices.Compare(OrientationChoices, other.OrientationChoices);
            if (compare != 0) return compare;
            compare = ParameterExponent.CompareTo(other.ParameterExponent);
            return compare != 0 ? compare : ScaleExponent.CompareTo(other.ScaleExponent);
        }
    }

    private sealed class WorkCounters
    {
        internal long OrientationCombinations;
        internal long EventConstraints;
        internal long RegularizedContacts;
        internal long IndexedCandidates;
        internal long ExactProbes;
        internal long ScaleProbes;
        internal int MaximumScaleExponent;
    }

    private sealed class PositionMapEqualityComparer
        : IEqualityComparer<IReadOnlyDictionary<int, GraphPoint>>
    {
        internal static PositionMapEqualityComparer Instance { get; } = new();

        public bool Equals(
            IReadOnlyDictionary<int, GraphPoint>? first,
            IReadOnlyDictionary<int, GraphPoint>? second) =>
            ReferenceEquals(first, second)
            || (first is not null && second is not null && PositionMapsHaveSameBits(first, second));

        public int GetHashCode(IReadOnlyDictionary<int, GraphPoint> positions)
        {
            var hash = new HashCode();
            foreach ((int node, GraphPoint point) in positions.OrderBy(pair => pair.Key))
            {
                hash.Add(node);
                hash.Add(BitConverter.SingleToInt32Bits(point.X));
                hash.Add(BitConverter.SingleToInt32Bits(point.Y));
            }
            return hash.ToHashCode();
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
        internal bool HasPositiveRootAtMost(Fraction bound)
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
        public static bool operator <=(Fraction left, Fraction right) => left.CompareTo(right) <= 0;
        public static bool operator >=(Fraction left, Fraction right) => left.CompareTo(right) >= 0;
    }
}
