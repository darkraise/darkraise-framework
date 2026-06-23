namespace Darkraise.Win32UI.Builder;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class ToolBarBuilder : ViewBuilder<ToolBar, ToolBarBuilder>
{
    public ToolBarBuilder(params Control[] items)
        : base(new ToolBar())
    {
        foreach (var item in items)
            Control.Add(item);
    }

    public ToolBarBuilder Horizontal()
    {
        Control.Orientation = Orientation.Horizontal;
        return this;
    }

    public ToolBarBuilder Vertical()
    {
        Control.Orientation = Orientation.Vertical;
        return this;
    }

    public ToolBarBuilder Button(string text, IconKind? icon = null, Action? onClick = null)
    {
        Control.AddButton(text, icon, onClick);
        return this;
    }

    public ToolBarBuilder IconButton(IconKind icon, Action? onClick = null)
    {
        Control.AddIconButton(icon, onClick);
        return this;
    }

    public ToolBarBuilder Toggle(string text, bool isOn = false, Action<bool>? onToggled = null)
    {
        Control.AddToggle(text, isOn, onToggled);
        return this;
    }

    public ToolBarBuilder Toggle(IconKind icon, bool isOn = false, Action<bool>? onToggled = null)
    {
        Control.AddToggle(icon, isOn, onToggled);
        return this;
    }

    public ToolBarBuilder Separator()
    {
        Control.AddSeparator();
        return this;
    }

    public ToolBarBuilder Spacer(int size = 0)
    {
        Control.AddSpacer(size);
        return this;
    }

    public ToolBarBuilder Label(string text)
    {
        Control.AddLabel(text);
        return this;
    }

    public ToolBarBuilder ToggleGroup(params string[] options)
    {
        Control.AddToggleGroup(options);
        return this;
    }

    public ToolBarBuilder Item(Control custom)
    {
        Control.Add(custom);
        return this;
    }
}
