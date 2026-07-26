namespace Darkraise.Win32UI.Builder;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="ToolBar"/>.</summary>
public class ToolBarBuilder : ViewBuilder<ToolBar, ToolBarBuilder>
{
    public ToolBarBuilder(params Control[] items)
        : base(new ToolBar())
    {
        foreach (var item in items)
            Control.Add(item);
    }

    /// <summary>Lays items out in a row.</summary>
    public ToolBarBuilder Horizontal()
    {
        Control.Orientation = Orientation.Horizontal;
        return this;
    }

    /// <summary>Lays items out in a column.</summary>
    public ToolBarBuilder Vertical()
    {
        Control.Orientation = Orientation.Vertical;
        return this;
    }

    /// <summary>Sets the chrome recipe (background/hairlines/radius/shadow/thickness/toggle-group size).</summary>
    public ToolBarBuilder Variant(ToolBarVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    /// <summary>Adds a text button with an optional icon and click action.</summary>
    public ToolBarBuilder Button(string text, IconKind? icon = null, Action? onClick = null)
    {
        Control.AddButton(text, icon, onClick);
        return this;
    }

    /// <summary>Adds an icon-only button.</summary>
    public ToolBarBuilder IconButton(IconKind icon, Action? onClick = null)
    {
        Control.AddIconButton(icon, onClick);
        return this;
    }

    /// <summary>Adds a text toggle button.</summary>
    public ToolBarBuilder Toggle(string text, bool isOn = false, Action<bool>? onToggled = null)
    {
        Control.AddToggle(text, isOn, onToggled);
        return this;
    }

    /// <summary>Adds an icon toggle button.</summary>
    public ToolBarBuilder Toggle(IconKind icon, bool isOn = false, Action<bool>? onToggled = null)
    {
        Control.AddToggle(icon, isOn, onToggled);
        return this;
    }

    /// <summary>Adds a separator line between items.</summary>
    public ToolBarBuilder Separator()
    {
        Control.AddSeparator();
        return this;
    }

    /// <summary>Adds a spacer: a fixed gap when size &gt; 0, otherwise a flexible one pushing the rest to the end.</summary>
    public ToolBarBuilder Spacer(int size = 0)
    {
        Control.AddSpacer(size);
        return this;
    }

    /// <summary>Adds a non-interactive text label.</summary>
    public ToolBarBuilder Label(string text)
    {
        Control.AddLabel(text);
        return this;
    }

    /// <summary>Adds a group of mutually exclusive toggle buttons.</summary>
    public ToolBarBuilder ToggleGroup(params string[] options)
    {
        Control.AddToggleGroup(options);
        return this;
    }

    /// <summary>Adds an arbitrary control as a toolbar item.</summary>
    public ToolBarBuilder Item(Control custom)
    {
        Control.Add(custom);
        return this;
    }
}
