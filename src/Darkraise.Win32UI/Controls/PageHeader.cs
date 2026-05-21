namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Page-header bar — mirrors the web template's <c>&lt;PageHeader&gt;</c>.
/// Renders an optional breadcrumb trail, a large title, an optional
/// description line, and a right-aligned actions slot. Designed to sit
/// at the top of a route's main content column.
/// </summary>
public class PageHeader : Panel
{
    public PageHeader()
    {
        Padding = new Padding(0, 0, 0, 16);
        Layout = new StackLayout(Orientation.Vertical, 4);
    }

    public string[] Breadcrumbs { get; set; } = [];
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    private Control? _actions;
    public Control? Actions
    {
        get => _actions;
        set
        {
            if (_actions is not null) Remove(_actions);
            _actions = value;
            if (value is not null) Add(value);
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float y = contentArea.Y;
        if (Breadcrumbs.Length > 0)
        {
            var crumb = string.Join("  ›  ", Breadcrumbs);
            ctx.DrawText(crumb, Tokens.FontFamily, Tokens.FontSizeSm, fontStyle: 0, Tokens.ForegroundMuted,
                contentArea.X, y, contentArea.Width, 16, hAlign: 0, vAlign: 1);
            y += 20;
        }
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(Title, Tokens.FontFamily, Tokens.FontSizeXl, fontStyle: 1, Tokens.Foreground,
                contentArea.X, y, contentArea.Width - 160, 32, hAlign: 0, vAlign: 1);
            y += 36;
        }
        if (!string.IsNullOrEmpty(Description))
        {
            ctx.DrawText(Description, Tokens.FontFamily, Tokens.FontSizeMd, fontStyle: 0, Tokens.ForegroundMuted,
                contentArea.X, y, contentArea.Width - 160, 22, hAlign: 0, vAlign: 1);
        }

        // Actions arrange themselves through normal child layout — we just
        // reserve the right 160px when measuring Title/Description.
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int h = (Breadcrumbs.Length > 0 ? 20 : 0) +
                (string.IsNullOrEmpty(Title) ? 0 : 36) +
                (string.IsNullOrEmpty(Description) ? 0 : 22) + 16;
        return new Layout.Size(
            HasExplicitWidth ? Width : available.Width,
            HasExplicitHeight ? Height : h);
    }
}
