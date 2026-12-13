namespace Darkraise.Win32UI.Layout;

using System.Buffers;

/// <summary>Cross-axis alignment for stacked children.</summary>
public enum StackAlign
{
    Start,
    Center,
    End,
    Stretch,
}

/// <summary>Main-axis distribution of stacked children.</summary>
public enum StackJustify
{
    Start,
    Center,
    End,
    Between,
    Around,
}

public class StackLayout(Orientation orientation, int spacing = 0) : ILayoutManager
{
    public Orientation Orientation { get; } = orientation;
    public int Spacing { get; } = spacing;

    /// <summary>Cross-axis alignment. Default <see cref="StackAlign.Stretch"/> matches the original behavior.</summary>
    public StackAlign Align { get; set; } = StackAlign.Stretch;

    /// <summary>Main-axis distribution. Default <see cref="StackJustify.Start"/> matches the original behavior.</summary>
    public StackJustify Justify { get; set; } = StackJustify.Start;

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int totalMain = 0;
        int maxCross = 0;
        int visibleCount = 0;

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
                continue;

            visibleCount++;
            var m = child.Margin;
            // Per-child, so a margined child's cross budget matches what Arrange will actually grant it
            // (Arrange already subtracts the child's own cross-axis margin) — Measure and Arrange must
            // agree on the same budget for a stretch child's cross size to be honest.
            var childAvailable =
                Orientation == Orientation.Vertical
                    ? new Size(Math.Max(available.Width - padding.Horizontal - m.Horizontal, 0), int.MaxValue)
                    : new Size(int.MaxValue, Math.Max(available.Height - padding.Vertical - m.Vertical, 0));
            var childSize = child.Measure(childAvailable);

            // CL-7 tripwire: a fill-type Measure that skips the unbounded-guard idiom reports back
            // ~int.MaxValue here, which wraps totalMain negative below and flings every later sibling
            // offscreen — catch the offending child in debug builds instead of shipping the blank page.
            System.Diagnostics.Debug.Assert(
                (Orientation == Orientation.Vertical ? childSize.Height : childSize.Width) < int.MaxValue / 2,
                "a child reported an unbounded main-axis size back to StackLayout (CL-7) — its Measure must guard against int.MaxValue"
            );

            if (Orientation == Orientation.Vertical)
            {
                totalMain += childSize.Height + m.Vertical;
                maxCross = Math.Max(maxCross, childSize.Width + m.Horizontal);
            }
            else
            {
                totalMain += childSize.Width + m.Horizontal;
                maxCross = Math.Max(maxCross, childSize.Height + m.Vertical);
            }
        }

        if (visibleCount > 1)
            totalMain += Spacing * (visibleCount - 1);

        totalMain += Orientation == Orientation.Vertical ? padding.Vertical : padding.Horizontal;
        maxCross += Orientation == Orientation.Vertical ? padding.Horizontal : padding.Vertical;

        return Orientation == Orientation.Vertical ? new Size(maxCross, totalMain) : new Size(totalMain, maxCross);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        // Nested layout calls need independent storage. Keep the stack cost
        // small for deeply nested rows and return large buffers even on failure.
        int count = children.Count;
        if (count <= 16)
        {
            ArrangeCore(children, bounds, padding, stackalloc Size[count]);
            return;
        }
        var buffer = ArrayPool<Size>.Shared.Rent(count);
        try
        {
            ArrangeCore(children, bounds, padding, buffer.AsSpan(0, count));
        }
        finally
        {
            ArrayPool<Size>.Shared.Return(buffer);
        }
    }

    private void ArrangeCore(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding, Span<Size> measured)
    {
        int crossStart = Orientation == Orientation.Vertical ? bounds.X + padding.Left : bounds.Y + padding.Top;
        int crossSize =
            Orientation == Orientation.Vertical ? bounds.Width - padding.Horizontal : bounds.Height - padding.Vertical;
        int mainStart = Orientation == Orientation.Vertical ? bounds.Y + padding.Top : bounds.X + padding.Left;
        int mainTotal =
            Orientation == Orientation.Vertical ? bounds.Height - padding.Vertical : bounds.Width - padding.Horizontal;

        // First pass: measure every visible child so we can compute the total
        // main-axis content size and apply Justify distribution.
        int visibleCount = 0;
        int desiredMain = 0;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
            {
                measured[i] = default;
                continue;
            }
            visibleCount++;
            var m = child.Margin;
            // When Align=Stretch the child is offered the full cross extent; for
            // other alignments we still offer the full cross so the measurement
            // is honest about wanted size, then we place into a smaller box.
            var avail =
                Orientation == Orientation.Vertical
                    ? new Size(System.Math.Max(crossSize - m.Horizontal, 0), int.MaxValue)
                    : new Size(int.MaxValue, System.Math.Max(crossSize - m.Vertical, 0));
            measured[i] = child.Measure(avail);
            desiredMain +=
                Orientation == Orientation.Vertical ? measured[i].Height + m.Vertical : measured[i].Width + m.Horizontal;
        }
        if (visibleCount > 1)
            desiredMain += Spacing * (visibleCount - 1);

        // Resolve Justify into a leading offset and inter-child gap delta.
        int leadOffset = 0;
        int extraGap = 0;
        int free = System.Math.Max(mainTotal - desiredMain, 0);
        switch (Justify)
        {
            case StackJustify.Start:
                break;
            case StackJustify.Center:
                leadOffset = free / 2;
                break;
            case StackJustify.End:
                leadOffset = free;
                break;
            case StackJustify.Between:
                if (visibleCount > 1)
                    extraGap = free / (visibleCount - 1);
                break;
            case StackJustify.Around:
                if (visibleCount > 0)
                {
                    extraGap = free / visibleCount;
                    leadOffset = extraGap / 2;
                }
                break;
        }

        int offset = mainStart + leadOffset;

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
                continue;
            var m = child.Margin;
            var desired = measured[i];

            // Resolve the cross-axis position + size from the Align setting.
            int crossExtent =
                Orientation == Orientation.Vertical
                    ? System.Math.Max(crossSize - m.Horizontal, 0)
                    : System.Math.Max(crossSize - m.Vertical, 0);
            int desiredCross = Orientation == Orientation.Vertical ? desired.Width : desired.Height;
            // CSS align-items:stretch only stretches children whose cross-size is auto.
            // A child given an explicit cross-size (Width in a column, Height in a row)
            // keeps it and is pinned to the alignment start instead of being stretched.
            bool hasExplicitCross = Orientation == Orientation.Vertical ? child.HasExplicitWidth : child.HasExplicitHeight;
            int crossMax = Orientation == Orientation.Vertical ? child.MaxWidth : child.MaxHeight;
            int stretchSize = crossMax > 0 ? System.Math.Min(crossExtent, crossMax) : crossExtent;
            // A child that opts out of cross-axis stretch (Control.StretchesCrossAxis == false, e.g.
            // Button.FullWidth = false) keeps its own desiredCross even under Stretch — the same
            // start-aligned outcome as an explicit cross-size child.
            int childCrossSize =
                Align == StackAlign.Stretch && !hasExplicitCross && child.StretchesCrossAxis ? stretchSize : desiredCross;
            int crossStartOffset = crossStart + (Orientation == Orientation.Vertical ? m.Left : m.Top);
            // CL-8 safe alignment (§13.6): a child larger than its cross slot must not push Center/End
            // negative — fall back to Start so only the trailing edge is lost, not the leading one.
            int childCrossOffset = Align switch
            {
                StackAlign.Center => System.Math.Max(crossStartOffset, crossStartOffset + (crossExtent - childCrossSize) / 2),
                StackAlign.End => System.Math.Max(crossStartOffset, crossStartOffset + (crossExtent - childCrossSize)),
                _ => crossStartOffset,
            };

            if (Orientation == Orientation.Vertical)
            {
                offset += m.Top;
                child.ArrangeOverride(new Rectangle(childCrossOffset, offset, childCrossSize, desired.Height));
                offset += desired.Height + m.Bottom + Spacing + extraGap;
            }
            else
            {
                offset += m.Left;
                child.ArrangeOverride(new Rectangle(offset, childCrossOffset, desired.Width, childCrossSize));
                offset += desired.Width + m.Right + Spacing + extraGap;
            }
        }
    }
}
