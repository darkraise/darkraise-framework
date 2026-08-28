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

/// <summary>
/// Total attempted work across every orientation and certified-family probe. IndexedCandidates
/// counts stable broad-phase tuples; ExactProbes counts authoritative predicates applied to them.
/// MaximumScaleExponent is the largest scale exponent attempted, or zero when none was attempted.
/// </summary>
internal sealed record PhysicalEmbeddingSeedCounters(
    long OrientationCombinations,
    long EventConstraints,
    long RegularizedContacts,
    long IndexedCandidates,
    long ExactProbes,
    long ScaleProbes,
    int MaximumScaleExponent);

/// <summary>
/// Fits immutable body templates to the exact planar seed, then searches a certified finite
/// dyadic family. Refusal means that family was exhausted; it is intentionally not a global
/// infeasibility claim.
/// </summary>
internal static class PhysicalEmbeddingSeedBuilder
{
    internal static PhysicalEmbeddingSeedResult Build(PhysicalEmbeddingSeedInput input) =>
        CertifiedPhysicalSeedFamily.Build(input);
}
