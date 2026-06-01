namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// "No data" placeholder. Mirrors the web template's <c>&lt;EmptyState&gt;</c>
/// — centered Title + Description + optional action area, intended to fill
/// the empty content slot of a list, table, or panel.
/// </summary>
public class EmptyState : Panel
{
    public EmptyState()
    {
        Padding = new Padding(32);
        Layout = new StackLayout(Orientation.Vertical, 8) { Align = StackAlign.Center, Justify = StackJustify.Center };
    }

    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        return new Layout.Size(
            HasExplicitWidth ? Width : available.Width,
            HasExplicitHeight ? Height : System.Math.Min(available.Height, 240)
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // EmptyState's children (if any) get arranged via the StackLayout; if
        // the caller used Title/Description as quick-set props instead, paint
        // them centered inside the content area.
        if (Children.Count > 0)
            return;

        float midY = contentArea.Y + contentArea.Height / 2f;
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeLg,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X,
                midY - 24,
                contentArea.Width,
                24,
                hAlign: 1,
                vAlign: 1
            );
        }
        if (!string.IsNullOrEmpty(Description))
        {
            ctx.DrawText(
                Description,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.ForegroundMuted,
                contentArea.X,
                midY + 4,
                contentArea.Width,
                40,
                hAlign: 1,
                wordWrap: true
            );
        }
    }
}
