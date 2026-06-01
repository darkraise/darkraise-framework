namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Image-editor stub — placeholder for the web template's
/// <c>&lt;ImageEditor&gt;</c>. Renders a placeholder surface with a
/// labelled status message.
/// </summary>
/// <remarks>
/// A full image editor (brushes, filters, layers, undo stack) is a
/// project in its own right. The stub is here so call sites can place
/// the layout without waiting on the heavy work.
/// </remarks>
public class ImageEditor : Control
{
    public ImageEditor()
    {
        UsesBoxModel = true;
    }

    public string StatusMessage { get; set; } = "Image editor — implementation pending";

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.Surface2,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.DrawText(
            StatusMessage,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 0,
            Tokens.ForegroundMuted,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : 480, HasExplicitHeight ? Height : 320);
}
