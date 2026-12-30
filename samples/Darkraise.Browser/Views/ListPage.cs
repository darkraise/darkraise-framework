using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>A page of the browser that is one list: a title, a box to search in it, buttons, and the rows.</summary>
internal abstract class ListPage<T> : Panel
{
    private readonly EmptyState _empty = new();
    private readonly LPC.DockPanel _content = new() { LastChildFill = true, Padding = new(24, 24, 24, 0) };
    private IReadOnlyList<T> _items = [];

    protected ListPage(string title, IconKind icon, params Control[] buttons)
    {
        Surface = SurfaceLevel.Base;
        AutomationName = title;
        Search = new TextBox
        {
            Placeholder = $"Search {title.ToLowerInvariant()}",
            AutomationName = $"Search {title.ToLowerInvariant()}",
            ShowClearButton = true,
        };
        Search.TextChanged += _ => Sync();
        var heading = View.Label(title).FontSize(FontSize.Heading).VCenter().Build();
        var head = new LPC.DockPanel { LastChildFill = true, Height = 40 };
        head.Add(heading);
        head.SetDock(heading, DockPosition.Left);
        var right = new LPC.Inline { Gap = LPC.StackGap.Sm, Margin = new(16, 0, 0, 0) };
        foreach (Control button in buttons)
            right.Add(button);
        head.Add(right);
        head.SetDock(right, DockPosition.Right);
        Search.Margin = new(16, 0, 0, 0);
        head.Add(Search);
        _content.Add(head);
        _content.SetDock(head, DockPosition.Top);

        Rows = new RecordList(title, isCompact: false) { Margin = new(0, 12, 0, 0) };
        Rows.Activated += index => Open(_items[index]);
        Rows.MenuOf = index => MenuOf(_items[index]);
        _empty.Icon = icon;
        var body = new Panel();
        body.Add(Rows);
        body.Add(_empty);
        _content.Add(body);
        Add(_content);
    }

    internal TextBox Search { get; }

    internal RecordList Rows { get; }

    /// <summary>Shows the list as it is now.</summary>
    public void Sync()
    {
        string text = Search.Text.Trim();
        _items = Find(text);
        Rows.Show([.. _items.Select(RecordOf)]);
        Rows.Visible = _items.Count > 0;
        _empty.Visible = _items.Count == 0;
        (_empty.Text, _empty.Hint) = text.Length == 0 ? Nothing : ("Nothing found", "Try other words.");
        RequestHostLayout();
    }

    /// <summary>Removes the row that is selected, for the Delete key.</summary>
    /// <returns>Whether the rows have the focus.</returns>
    public bool RemoveSelected()
    {
        if (!Rows.List.IsFocused)
            return false;
        if (Rows.SelectedIndex is var index && index >= 0 && index < _items.Count)
            Remove(_items[index]);
        return true;
    }

    /// <summary>What an empty list says.</summary>
    protected abstract (string Text, string Hint) Nothing { get; }

    protected abstract IReadOnlyList<T> Find(string text);

    protected abstract Record RecordOf(T item);

    protected abstract void Open(T item);

    protected abstract void Remove(T item);

    protected abstract IReadOnlyList<MenuItem> MenuOf(T item);

    protected static bool Has(string text, params string[] parts) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => parts.Any(part => part.Contains(word, StringComparison.OrdinalIgnoreCase)));
}
