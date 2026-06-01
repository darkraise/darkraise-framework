namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Read-only JSON document viewer — mirrors the web template's
/// <c>&lt;JsonTreeView&gt;</c>. Renders the provided text inside a
/// monospace block; collapsible-tree behaviour is deferred.
/// </summary>
/// <remarks>
/// A full collapsible JSON tree requires parsing the document, building
/// a TreeView model, and wiring per-node click handlers — sizable work.
/// This stub displays the raw JSON text in monospace so debugging UIs
/// have a placeholder; the interactive tree lands when the existing
/// <see cref="TreeView"/> grows a binding-from-text feature.
/// </remarks>
public class JsonTreeView : Control
{
    public JsonTreeView()
    {
        UsesBoxModel = true;
    }

    public string Json { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.Surface1,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Json))
            return;
        ctx.DrawText(
            Json,
            "Consolas",
            Tokens.FontSizeSm,
            fontStyle: 0,
            Tokens.Foreground,
            contentArea.X + 8,
            contentArea.Y + 8,
            contentArea.Width - 16,
            contentArea.Height - 16,
            hAlign: 0,
            vAlign: 0,
            wordWrap: true
        );
    }
}
