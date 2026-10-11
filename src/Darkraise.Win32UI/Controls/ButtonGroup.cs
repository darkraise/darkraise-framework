namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// This segment's position in a fused <see cref="ButtonGroup"/> row (Task 7.1, A-17) — drives
/// <see cref="Button"/>'s per-corner radius mapping and its border-pin / z-order-bump grouped
/// behavior. <see cref="None"/> is the only value a standalone Button (outside any group) ever
/// carries.
/// </summary>
internal enum ButtonGroupPosition
{
    None,
    First,
    Middle,
    Last,

    /// <summary>The group's only segment — rounds all four corners, same visual result as <see cref="None"/>.</summary>
    Sole,
}

/// <summary>
/// Joined horizontal row of buttons — mirrors the web template's <c>&lt;ButtonGroup&gt;</c>.
/// Segments share the same baseline height and fuse into a single rounded silhouette: outer
/// corners round at <c>RadiusButton</c>, inner seams are square, and each pair of adjacent
/// segments overlaps by 1px so their borders coincide into one shared hairline divider
/// (actions.md §ButtonGroup Anatomy).
/// </summary>
/// <remarks>
/// ButtonGroup owns its own horizontal arrangement instead of delegating to the public
/// <see cref="Control.Layout"/> extension point — the -1px divider-overlap technique (chosen over
/// suppressing a leading border, which would make <see cref="Graphics.BorderThickness"/>
/// non-uniform and square the focus ring per <see cref="Graphics.BoxStyle.EffectiveRadius"/>)
/// needs to own every child's arranged X directly. Reassigning <c>Layout</c> — the pre-7.1
/// "vertical ButtonGroup" demo hack — no longer has any effect; actions.md defines no vertical
/// group.
/// </remarks>
public class ButtonGroup : Panel
{
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    public ButtonGroup() => Padding = Padding.Zero;

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        var pad = Padding;
        int innerHeightBudget = Math.Max(available.Height - pad.Vertical, 0);

        int totalWidth = 0;
        int maxHeight = 0;
        int visibleCount = 0;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            visibleCount++;
            var m = child.Margin;
            var size = child.Measure(new Size(int.MaxValue, innerHeightBudget));
            totalWidth += size.Width + m.Horizontal;
            maxHeight = Math.Max(maxHeight, size.Height + m.Vertical);
        }

        // Adjacent segments overlap by 1px so their shared borders coincide as a single hairline
        // divider (actions.md §ButtonGroup Anatomy #2) instead of a doubled 2px seam.
        if (visibleCount > 1)
            totalWidth -= visibleCount - 1;

        return new Size(
            HasExplicitWidth ? AuthoredWidth : Math.Max(totalWidth, 0) + pad.Horizontal,
            HasExplicitHeight ? AuthoredHeight : maxHeight + pad.Vertical
        );
    }

    public override void PerformLayout()
    {
        // Runs on every layout pass (Add/Remove both call PerformLayout; so does a Visible
        // toggle via RequestHostLayout), so segment positions stay correct without a separate
        // child-list-changed hook.
        AssignGroupPositions();

        Rectangle bounds;
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.GetClientRect(Handle, out var rect);
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

        var pad = Padding;
        int x = bounds.X + pad.Left;
        int y = bounds.Y + pad.Top;
        int innerHeight = Math.Max(bounds.Height - pad.Vertical, 0);

        bool isFirst = true;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            if (!isFirst)
                x -= 1; // overlap the previous segment's trailing border by 1px
            isFirst = false;

            var size = child.Measure(new Size(int.MaxValue, innerHeight));
            int w = child.HasExplicitWidth ? child.Width : size.Width;
            child.ArrangeOverride(new Rectangle(x, y, w, innerHeight));
            x += w;
        }
    }

    /// <summary>
    /// Paints the interior seam hairlines the -1px border overlap cannot produce. That overlap only
    /// yields a divider for segments that HAVE a border to collapse; the solid-fill variants carry
    /// none, so their seams have to be drawn (actions.md §ButtonGroup Anatomy #2). Runs in the
    /// foreground pass — after every segment, the hover/press z-order bump included — so a hover fill
    /// bleeding across the 1px overlap into its neighbour's first column is capped at the seam
    /// ("hover and pressed fills stop at the shared divider", §States).
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);

        Button? previous = null;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            var segment = child as Button;
            if (previous is { } left && segment is { } right)
                PaintSeam(ctx, left, right);
            previous = segment;
        }
    }

    /// <summary>
    /// Draws the shared hairline between two adjacent segments, or nothing when either side already
    /// contributes a border to that seam (§States: "the divider itself never recolors" — one seam
    /// carries one hairline, never a painted one stacked on a collapsed border).
    /// </summary>
    private static void PaintSeam(IDrawingContext ctx, Button left, Button right)
    {
        // BOTH sides must be seam-bearing (one hairline per seam), but the colour comes from the
        // RIGHT one: right.X IS the shared column, and the right segment paints second, so that
        // column shows the RIGHT fill. Taking the left neighbour's on-color would paint a hairline
        // onto a fill it was never contrast-matched against — near-white over dark-theme Warning
        // amber in a Primary|Warning pair, i.e. the invisible seam this pass exists to prevent.
        if (left.GroupSeamColor is null || right.GroupSeamColor is not { } color)
            return;

        // The seam sits inside BOTH neighbours' opacity layers but is painted outside them, so a
        // disabled segment's 45% dim has to be folded into the hairline by hand or it would pop out
        // of the dimmed pair at full strength.
        if (!left.Enabled || !right.Enabled)
            color = color.WithAlpha((byte)(color.A * ThemeTokens.DisabledOpacity));

        // +0.5 centres a 1px stroke on the shared column so the hairline lands on the pixel grid
        // instead of straddling two columns.
        float x = right.X + 0.5f;
        ctx.DrawLine(x, right.Y, x, right.Y + right.Height, color, 1f);
    }

    private void AssignGroupPositions()
    {
        var segments = new List<Button>();
        foreach (var child in Children)
        {
            if (child.Visible && child is Button button)
                segments.Add(button);
        }

        if (segments.Count == 0)
            return;

        if (segments.Count == 1)
        {
            segments[0].GroupPosition = ButtonGroupPosition.Sole;
            return;
        }

        segments[0].GroupPosition = ButtonGroupPosition.First;
        for (int i = 1; i < segments.Count - 1; i++)
            segments[i].GroupPosition = ButtonGroupPosition.Middle;
        segments[^1].GroupPosition = ButtonGroupPosition.Last;
    }

    /// <summary>
    /// actions.md: "Each segment is its own tab stop in visual order (they are independent
    /// actions, not one composite widget). Left/Right arrows additionally move focus between
    /// segments as a convenience." Segments stay individually focusable (Tab is unchanged) —
    /// arrows only move focus, never selection (no such state exists on an action group). Reached
    /// via the Task 4.1 bubble: a focused child <see cref="Button"/> doesn't consume arrow keys, so
    /// they bubble up to this group. Unlike RadioGroup/SegmentedControl (whose specs say
    /// "Wrapping is on"), actions.md is silent on wrap for ButtonGroup — no-wrap is the Windows
    /// toolbar convention this follows: arrowing past the end of a peer-command row stops rather
    /// than cycling back.
    /// </summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        int delta = keyCode switch
        {
            VkRight => 1,
            VkLeft => -1,
            _ => 0,
        };
        if (delta == 0)
            return base.OnKeyDown(keyCode);

        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        var focused = router?.FocusedControl;

        int current = -1;
        for (int i = 0; i < Children.Count; i++)
        {
            if (ReferenceEquals(Children[i], focused))
            {
                current = i;
                break;
            }
        }

        if (current < 0)
            return base.OnKeyDown(keyCode);

        int next = RovingIndex.Move(Children.Count, current, delta, wrap: false, i => Children[i].Enabled);
        if (next >= 0)
            router!.SetFocus(Children[next], focusVisible: true);
        return true;
    }
}
