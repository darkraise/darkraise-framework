namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Round user-avatar — mirrors the web template's <c>&lt;Avatar&gt;</c>.
/// Renders a circular surface containing either an image (TODO) or the
/// caller's initials in the accent color. Three sizes (Sm/Md/Lg).
/// </summary>
/// <remarks>
/// Image-source rendering is deferred — Win32UI doesn't yet have a
/// shared bitmap-loading pipeline. <see cref="Initials"/> rendering covers
/// the common "two letters in a colored circle" pattern that dashboards
/// rely on; an image variant lands when bitmap loading does.
/// </remarks>
public class Avatar : Control
{
    public enum AvatarSize
    {
        Sm,
        Md,
        Lg,
    }

    public Avatar()
    {
        UsesBoxModel = true;
    }

    public string Initials { get; set; } = "";
    public AvatarSize Size { get; set; } = AvatarSize.Md;

    /// <summary>Background accent. Defaults to the active <see cref="ThemeTokens.Primary"/>.</summary>
    public Color? CustomBackground { get; set; }

    protected override BoxStyle ComputeBoxStyle()
    {
        int px = PixelSize(Size);
        return new BoxStyle
        {
            Background = CustomBackground ?? Tokens.Primary.Base,
            // Full circle.
            Radius = new CornerRadius(9999),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Initials))
            return;
        float fontSize = FontSizeFor(Size);
        ctx.DrawText(
            Initials.ToUpperInvariant(),
            Tokens.FontFamily,
            fontSize,
            fontStyle: 1,
            Tokens.Primary.Foreground,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int px = PixelSize(Size);
        return new Layout.Size(HasExplicitWidth ? Width : px, HasExplicitHeight ? Height : px);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The avatar paints a full-radius circle, so a stretched box turns it into a wide
        // pill. Cap to the natural (or explicit) square so it stays round.
        int px = PixelSize(Size);
        int w = HasExplicitWidth ? Width : px;
        int h = HasExplicitHeight ? Height : px;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
    }

    private static int PixelSize(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => 24,
            AvatarSize.Md => 32,
            AvatarSize.Lg => 48,
            _ => 32,
        };

    private static float FontSizeFor(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => 10f,
            AvatarSize.Md => 12f,
            AvatarSize.Lg => 18f,
            _ => 12f,
        };
}
