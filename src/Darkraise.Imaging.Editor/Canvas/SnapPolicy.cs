using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>Everything a snap decision depends on, gathered at the moment it is made.</summary>
public readonly record struct SnapContext(
    bool Enabled,
    double Scale,
    SizeI CanvasSize,
    ImmutableArray<Guide> Guides,
    bool GuidesVisible,
    int GridSpacingDocumentPx,
    bool GridVisible
);

/// <summary>
/// Where snapping is applied and how hard it pulls (FR-UI-09).
///
/// <para><b>Snapping is a decision of the GESTURE, not of the engine.</b> <c>SnapSolver.Snap</c> is a
/// pure function taking a point and returning a point; it has no opinion about which drags should be
/// put through it. That opinion belongs where a gesture is interpreted, which is why this lives in the
/// app and why exactly two callers use it.</para>
///
/// <para><b>The two callers are the shape create drag and the Move tool.</b> A brush stroke does NOT
/// snap, and that is the rule rather than an omission: a stroke is a continuous path of dabs, and
/// snapping each dab would drag the line onto the nearest guide and fight the hand holding it. The test
/// for it is in the brush's own suite, so a later tool's author finds the rule stated where they would
/// look for it. If a future gesture wants snapping, the question to ask is whether it has ONE point
/// that means something — a corner, a translation — or a stream of points that only mean something
/// together.</para>
/// </summary>
public static class SnapPolicy
{
    /// <summary>
    /// How near a target a point has to come before it is pulled onto it, measured on the GLASS in
    /// physical pixels. Converted to document units per call, because a tolerance fixed in document
    /// pixels would grab from ten screen pixels at 100% and from eighty at 12% — the same drag would
    /// feel loose or sticky depending only on the zoom.
    /// </summary>
    public const double ToleranceScreenPx = 8.0;

    public static PointD Snap(PointD documentPoint, in SnapContext context)
    {
        if (!context.Enabled || context.Scale <= 0)
            return documentPoint;

        // Guides and the grid are offered as targets only while they are SHOWN. Snapping to something a
        // person cannot see is indistinguishable from the pointer being wrong, and the two visibility
        // toggles are the only control they have over it. Canvas edges are always offered: the edge of
        // the picture is visible by definition.
        var targets = new SnapTargets(
            context.GuidesVisible,
            context.GridVisible,
            CanvasEdges: true
        );
        return SnapSolver
            .Snap(
                documentPoint,
                ToleranceScreenPx / context.Scale,
                context.CanvasSize,
                context.Guides,
                context.GridSpacingDocumentPx,
                targets
            )
            .Point;
    }
}
