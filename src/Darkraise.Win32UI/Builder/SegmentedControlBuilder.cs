namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="SegmentedControl"/>.</summary>
public class SegmentedControlBuilder : ViewBuilder<SegmentedControl, SegmentedControlBuilder>
{
    public SegmentedControlBuilder()
        : base(new SegmentedControl()) { }

    /// <summary>Adds text-only segments.</summary>
    public SegmentedControlBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.AddItem(item);
        return this;
    }

    /// <summary>Adds a single segment with an optional icon.</summary>
    public SegmentedControlBuilder Item(string text, IconKind? icon = null)
    {
        Control.AddItem(text, icon);
        return this;
    }

    /// <summary>Sets the initially selected segment index.</summary>
    public SegmentedControlBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    /// <summary>Uses the filled variant for the selected segment.</summary>
    public SegmentedControlBuilder Filled()
    {
        Control.Variant = SegmentedVariant.Filled;
        return this;
    }

    /// <summary>Uses the outlined variant for the selected segment.</summary>
    public SegmentedControlBuilder Outlined()
    {
        Control.Variant = SegmentedVariant.Outlined;
        return this;
    }

    /// <summary>Uses the elevated variant: a dark track with an accent-filled selected chip and muted labels.</summary>
    public SegmentedControlBuilder Elevated()
    {
        Control.Variant = SegmentedVariant.Elevated;
        return this;
    }

    /// <summary>Uses the elevated-outline variant: Elevated's floating chip, but Surface2-filled with a Primary.Base stroke.</summary>
    public SegmentedControlBuilder ElevatedOutline()
    {
        Control.Variant = SegmentedVariant.ElevatedOutline;
        return this;
    }

    /// <summary>Sets the size preset.</summary>
    public SegmentedControlBuilder Size(FontSize size)
    {
        Control.SizeVariant = size;
        return this;
    }

    /// <summary>Lays segments out in a row.</summary>
    public SegmentedControlBuilder Horizontal()
    {
        Control.Orientation = Orientation.Horizontal;
        return this;
    }

    /// <summary>Lays segments out in a column.</summary>
    public SegmentedControlBuilder Vertical()
    {
        Control.Orientation = Orientation.Vertical;
        return this;
    }

    /// <summary>Invokes the handler with the new segment index when the selection changes.</summary>
    public SegmentedControlBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
