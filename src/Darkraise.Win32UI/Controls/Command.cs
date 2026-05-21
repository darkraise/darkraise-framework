namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Searchable command palette (Cmd-K) — mirrors the web template's
/// <c>&lt;Command&gt;</c>. Renders a centered dialog-style box with a
/// search input at the top and a filtered list of registered commands
/// below.
/// </summary>
/// <remarks>
/// First-cut implementation: just the visual scaffold (search box + list).
/// Global hotkey binding (Ctrl/Cmd-K to open), fuzzy filtering, and
/// keyboard navigation through the result list are pending — they need
/// keyboard event capture at the Window level that's not yet wired for
/// modal subtrees.
/// </remarks>
public class Command : Dialog
{
    public Command()
    {
        Title = "";
    }

    private readonly TextBox _searchBox = new() { Placeholder = "Type a command…" };
    public string Query
    {
        get => _searchBox.Text;
        set => _searchBox.Text = value;
    }

    public string[] Items { get; set; } = [];

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Draw the backdrop + card via base (Dialog handles the chrome).
        base.OnPaintContent(ctx, contentArea);
        // Items list is rendered below the search box. Placeholder for now —
        // real filtering + selection lands when keyboard nav is wired up.
        // (Search box itself is a child control arranged by Dialog.)
    }
}
