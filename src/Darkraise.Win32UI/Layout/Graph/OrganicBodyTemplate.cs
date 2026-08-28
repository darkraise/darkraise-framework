namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal enum OrganicBodyTemplatePolicy
{
    FixedReference,
    EmbeddingDerived,
}

internal readonly record struct OrganicTemplateOrientation(int QuarterTurns, bool Reflected);

internal enum OrganicTemplateSide
{
    Any,
    Top,
    Right,
    Bottom,
    Left,
}

internal sealed record OrganicIncidentPreference(
    int EdgeId,
    int MemberNode,
    IReadOnlyList<OrganicTemplateSide> PreferredSides);

internal readonly record struct OrganicPhysicalPrecedence(int BeforeNode, int AfterNode);

internal sealed record OrganicBodyTemplate(
    int BodyId,
    OrganicBodyKind Kind,
    OrganicBodyTemplatePolicy Policy,
    IReadOnlyList<int> NodeIndices,
    IReadOnlyDictionary<int, GraphPoint> LocalPositions,
    IReadOnlyList<OrganicTemplateOrientation> AllowedOrientations,
    IReadOnlyList<OrganicIncidentPreference> IncidentPreferences,
    IReadOnlyList<int> InternalAcceptedEdgeIds,
    IReadOnlyList<int> InternalResidualEdgeIds,
    IReadOnlyList<OrganicPhysicalPrecedence> InternalPrecedence);
