namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Branded app logo for sidebar/topnav slots — mirrors the web template's
/// <c>&lt;BrandLogo&gt;</c>. Renders a coloured square with the brand
/// initial inside, followed by the brand name. Compact enough to fit in
/// a collapsible sidebar's icon-only mode.
/// </summary>
public class BrandLogo : Control
{
    public BrandLogo()
    {
        UsesBoxModel = true;
    }

    public string Name { get; set; } = "Darkraise";
    public string Initial { get; set; } = "D";
    public bool ShowName { get; set; } = true;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        const int boxSize = 28;
        int y = contentArea.Y + (contentArea.Height - boxSize) / 2;

        // Square with brand initial
        ctx.FillRoundedRect(contentArea.X, y, boxSize, boxSize, Tokens.RadiusMd, Tokens.Primary.Base);
        ctx.DrawText(
            Initial.ToUpperInvariant(),
            Tokens.FontFamily,
            14f,
            fontStyle: 1,
            Tokens.Primary.Foreground,
            contentArea.X,
            y,
            boxSize,
            boxSize,
            hAlign: 1,
            vAlign: 1
        );

        if (ShowName && !string.IsNullOrEmpty(Name))
        {
            ctx.DrawText(
                Name,
                Tokens.FontFamily,
                Tokens.FontSizeMd,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X + boxSize + 12,
                y,
                contentArea.Width - boxSize - 12,
                boxSize,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        return new Layout.Size(HasExplicitWidth ? Width : (ShowName ? 180 : 36), HasExplicitHeight ? Height : 40);
    }
}
