namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>One helper line shown while a drag or resize is snapped to another node's edge or centre. Graph units.</summary>
public readonly record struct AlignmentGuide(bool Vertical, float Position);

public partial class NodeGraph
{
    /// <summary>Show and snap to helper lines against other visible nodes during node drag and resize. Default true.</summary>
    [Obsolete("Use Options.Interaction.AlignmentGuides. This forwarder will be removed in a future release.")]
    public bool AlignmentGuides
    {
        get => Options.Interaction.AlignmentGuides;
        set => Options.Interaction.AlignmentGuides = value;
    }

    [ThemeExempt("snap distance in screen pixels - interaction geometry, not themed chrome")]
    internal const float GuideTolerance = 6f;

    [ThemeExempt("guide line weight in screen pixels")]
    private const float GuideLineWidth = 1f;

    private readonly List<AlignmentGuide> _activeGuides = [];

    internal IReadOnlyList<AlignmentGuide> ActiveGuidesForTests => _activeGuides;

    /// <summary>
    /// The nodes a snap may align against: visible, on screen, and neither being moved nor
    /// attached below something being moved. Cost is O(visible) per move, which is what Spec 3
    /// §6.2 budgets; a dense viewport is the consumer's layout problem, not this loop's.
    /// </summary>
    private IEnumerable<GraphNode> GuideCandidates(IReadOnlyList<GraphNode> exclude)
    {
        foreach (var node in Nodes)
        {
            if (!node.Visible || exclude.Contains(node) || HasAncestorIn(node, exclude))
                continue;
            if (HostFor(node) is not { IsInViewport: true })
                continue;
            yield return node;
        }
    }

    /// <summary>
    /// The nearest candidate line within tolerance to any of the three lines of the moving span
    /// (start, centre, end), as the delta that aligns them. Records the guide it chose. On an
    /// exact tie the candidate line met first wins, so the choice is deterministic.
    /// </summary>
    private float? NearestGuideDelta(float start, float extent, bool vertical, IReadOnlyList<GraphNode> exclude)
    {
        float tolerance = GuideTolerance / Viewport.Zoom;
        float best = float.MaxValue;
        float bestDelta = 0f;
        float bestLine = 0f;
        Span<float> mine = [start, start + extent / 2f, start + extent];

        foreach (var candidate in GuideCandidates(exclude))
        {
            float cStart = vertical ? candidate.X : candidate.Y;
            float cExtent = vertical ? candidate.EffectiveWidth : candidate.EffectiveHeight;
            Span<float> theirs = [cStart, cStart + cExtent / 2f, cStart + cExtent];

            foreach (float line in theirs)
            foreach (float own in mine)
            {
                float distance = MathF.Abs(line - own);
                if (distance <= tolerance && distance < best)
                {
                    best = distance;
                    bestDelta = line - own;
                    bestLine = line;
                }
            }
        }

        if (best == float.MaxValue)
            return null;

        _activeGuides.Add(new AlignmentGuide(vertical, bestLine));
        return bestDelta;
    }

    /// <summary>Snap a whole rectangle (a dragged node) on both axes. Clears and re-records the guides.</summary>
    private (float Dx, float Dy) SnapRectToGuides(
        float left,
        float top,
        float width,
        float height,
        IReadOnlyList<GraphNode> exclude
    )
    {
        _activeGuides.Clear();
        if (!Options.Interaction.AlignmentGuides)
            return (0f, 0f);

        float dx = NearestGuideDelta(left, width, vertical: true, exclude) ?? 0f;
        float dy = NearestGuideDelta(top, height, vertical: false, exclude) ?? 0f;
        return (dx, dy);
    }

    /// <summary>Snap one moving edge (a resize) against candidate lines. Appends its guide; the caller clears.</summary>
    private float? SnapValueToGuides(float value, bool vertical, IReadOnlyList<GraphNode> exclude)
    {
        if (!Options.Interaction.AlignmentGuides)
            return null;

        float? delta = NearestGuideDelta(value, 0f, vertical, exclude);
        return delta is { } d ? value + d : null;
    }

    private void ClearGuides()
    {
        if (_activeGuides.Count == 0)
            return;
        _activeGuides.Clear();
        Invalidate();
    }

    /// <summary>Screen-space full-canvas lines, painted in the foreground pass after the viewport transform is restored.</summary>
    private void PaintGuides(IDrawingContext ctx)
    {
        foreach (var guide in _activeGuides)
        {
            if (guide.Vertical)
            {
                float x = GraphToScreen(guide.Position, 0f).X;
                ctx.DrawLine(x, 0f, x, Height, Tokens.Primary.Base, GuideLineWidth);
            }
            else
            {
                float y = GraphToScreen(0f, guide.Position).Y;
                ctx.DrawLine(0f, y, Width, y, Tokens.Primary.Base, GuideLineWidth);
            }
        }
    }
}
