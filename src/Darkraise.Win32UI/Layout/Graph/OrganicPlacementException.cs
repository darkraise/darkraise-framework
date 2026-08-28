namespace Darkraise.Win32UI.Layout.Graph;

internal enum OrganicPlacementStage
{
    PhysicalBackbone,
    PhysicalSeed,
    ClusteredCompaction,
    StoredBlockCorrection,
    UnifiedRouting,
    RenderedValidation,
}

internal sealed class OrganicPlacementException : InvalidOperationException
{
    internal OrganicPlacementException(
        OrganicPlacementStage stage,
        IEnumerable<string>? bodyIds,
        IEnumerable<string>? nodeIds,
        IEnumerable<string>? edgeIds,
        string message
    )
        : base(message)
    {
        Stage = stage;
        BodyIds = (bodyIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        NodeIds = (nodeIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        EdgeIds = (edgeIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    internal OrganicPlacementStage Stage { get; }
    internal IReadOnlyList<string> BodyIds { get; }
    internal IReadOnlyList<string> NodeIds { get; }
    internal IReadOnlyList<string> EdgeIds { get; }
}
