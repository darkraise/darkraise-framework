namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Inline status banner with a colored border, title, and description.
/// Mirrors the web template's <c>&lt;Alert&gt;</c> with five semantic
/// variants — Default, Destructive, Success, Warning, Info — each
/// resolving its border / icon-tint color from <see cref="ThemeTokens"/>.
/// </summary>
public class Alert : Panel
{
    public enum AlertVariant
    {
        Default,
        Destructive,
        Success,
        Warning,
        Info,
    }

    private AlertVariant _variant = AlertVariant.Default;

    public Alert()
    {
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(16, 12);
        Layout = new StackLayout(Orientation.Vertical, 4);
    }

    public AlertVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            InvalidateBoxStyle();
        }
    }

    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border) = VariantColors();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var (_, border) = VariantColors();
        float y = contentArea.Y;
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeMd,
                fontStyle: 1,
                border,
                contentArea.X,
                y,
                contentArea.Width,
                20,
                hAlign: 0,
                vAlign: 1
            );
            y += 22;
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
                y,
                contentArea.Width,
                contentArea.Height - (y - contentArea.Y),
                hAlign: 0,
                wordWrap: true
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);
        int h = (string.IsNullOrEmpty(Title) ? 0 : 22) + (string.IsNullOrEmpty(Description) ? 0 : 18) + 24;
        return new Layout.Size(HasExplicitWidth ? Width : System.Math.Max(available.Width, 240), HasExplicitHeight ? Height : h);
    }

    private (Color Background, Color Border) VariantColors() =>
        _variant switch
        {
            AlertVariant.Destructive => (Tokens.Surface1, Tokens.Destructive.Base),
            AlertVariant.Success => (Tokens.Surface1, Tokens.Success.Base),
            AlertVariant.Warning => (Tokens.Surface1, Tokens.Warning.Base),
            AlertVariant.Info => (Tokens.Surface1, Tokens.Info.Base),
            // Default tracks the active accent (Tokens.Primary is the accent-derived set).
            _ => (Tokens.Surface1, Tokens.Primary.Base),
        };
}
