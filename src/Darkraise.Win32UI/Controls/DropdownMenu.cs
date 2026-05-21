namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Click-anchored dropdown menu. Mirrors the web template's
/// <c>&lt;DropdownMenu&gt;</c>. Composed as a <see cref="Popover"/>
/// whose <see cref="Popover.Content"/> is a vertical list of menu items;
/// each item is a row-styled button that closes the popover on click.
/// </summary>
/// <remarks>
/// Differs from the existing <see cref="Menu"/> control which renders a
/// horizontal menubar. Differs from <see cref="ContextMenu"/> which opens
/// on right-click anywhere inside its host control. DropdownMenu opens
/// when its <see cref="Popover.Target"/> trigger control is clicked.
/// </remarks>
public class DropdownMenu : Popover
{
    private readonly System.Collections.Generic.List<DropdownMenuItem> _items = [];

    public DropdownMenu()
    {
        ContentPadding = 4;
    }

    /// <summary>
    /// Add a menu item with a click handler. The handler is invoked when
    /// the user clicks the item; the dropdown auto-dismisses afterwards.
    /// </summary>
    public DropdownMenu AddItem(string text, System.Action onClick)
    {
        _items.Add(new DropdownMenuItem { Text = text, OnClick = onClick });
        RebuildContent();
        return this;
    }

    /// <summary>Add a thin theme-border separator between groups of items.</summary>
    public DropdownMenu AddSeparator()
    {
        _items.Add(new DropdownMenuItem { IsSeparator = true });
        RebuildContent();
        return this;
    }

    private void RebuildContent()
    {
        var stack = new Panel { Layout = new StackLayout(Orientation.Vertical, 2) };
        foreach (var item in _items)
        {
            if (item.IsSeparator)
            {
                stack.Add(new Divider { Margin = new Margin(0, 4, 0, 4) });
                continue;
            }
            var row = new Button
            {
                Text = item.Text,
                Variant = ButtonVariant.Ghost,
                Width = 200,
                Margin = new Margin(0),
            };
            var capture = item;
            row.Click += () =>
            {
                capture.OnClick?.Invoke();
                IsOpen = false;
            };
            stack.Add(row);
        }
        Content = stack;
    }

    private sealed class DropdownMenuItem
    {
        public string Text { get; init; } = "";
        public System.Action? OnClick { get; init; }
        public bool IsSeparator { get; init; }
    }
}
