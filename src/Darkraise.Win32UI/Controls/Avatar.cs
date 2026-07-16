namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Round user-avatar — mirrors the web template's <c>&lt;Avatar&gt;</c>.
/// Renders a circular surface containing either an image (TODO) or the
/// caller's initials, neutral by default (never a solid accent fill — that
/// reads as clickable, §1.3) with an opt-in per-identity color
/// (<see cref="UseIdentityColor"/>). Three sizes (Sm/Md/Lg).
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

    private string _initials = "";
    private AvatarSize _size = AvatarSize.Md;
    private Color? _customBackground;
    private string? _identityKey;
    private bool _useIdentityColor;

    public string Initials
    {
        get => _initials;
        set
        {
            if (_initials == value)
                return;
            _initials = value;
            // The identity hash falls back to Initials when IdentityKey is unset (see IdentityKey), so
            // this can move the resolved fill, not just the painted text.
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>
    /// Stable hash source for <see cref="UseIdentityColor"/>'s identity fill. When unset, the identity
    /// hash falls back to <see cref="Initials"/> — set this to a real, durable identity (a user id) so
    /// two people who happen to share initials still resolve to different colors.
    /// </summary>
    public string? IdentityKey
    {
        get => _identityKey;
        set
        {
            if (_identityKey == value)
                return;
            _identityKey = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>
    /// status.md's Avatar recipe: when true, the disc drops the neutral default fill
    /// (<see cref="ThemeTokens.Surface3"/> + <see cref="ThemeTokens.Border"/>) for a deterministic hash of
    /// <see cref="IdentityKey"/> (falling back to <see cref="Initials"/>) into <see cref="ThemeTokens.ChartColors"/>,
    /// painted with the §3.4 subtle recipe (14%-alpha fill, chart-color initials, no border). Chart hues
    /// here encode identity, not UI state — the one sanctioned reuse of that ramp. <see cref="CustomBackground"/>
    /// still wins over this when set.
    /// </summary>
    public bool UseIdentityColor
    {
        get => _useIdentityColor;
        set
        {
            if (_useIdentityColor == value)
                return;
            _useIdentityColor = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public AvatarSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Escape hatch for a caller-supplied background, overriding both the neutral default and
    /// <see cref="UseIdentityColor"/>. Unset by default — the disc is neutral (<see cref="ThemeTokens.Surface3"/>).
    /// </summary>
    public Color? CustomBackground
    {
        get => _customBackground;
        set
        {
            if (_customBackground == value)
                return;
            _customBackground = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border) = ResolveFill();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            // Full circle.
            Radius = new CornerRadius(Tokens.RadiusPill),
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
            ResolveForeground(),
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    // §1.3/status.md Avatar recipe: Neutral default (Surface3 fill + Foreground initials + 1px Border,
    // for unknown users and overflow discs — never a solid Primary fill, which reads as clickable) vs.
    // Identity color (chart-color @14% fill + chart-color initials, no border — the one sanctioned reuse
    // of the chart ramp for non-UI-state meaning). CustomBackground is the escape hatch and wins over both.
    private (Color Background, Color? Border) ResolveFill()
    {
        if (CustomBackground is { } custom)
            return (custom, null);
        if (_useIdentityColor)
            return (IdentityColor().WithAlpha(36), null);
        return (Tokens.Surface3, Tokens.Border);
    }

    private Color ResolveForeground() => _useIdentityColor && CustomBackground is null ? IdentityColor() : Tokens.Foreground;

    private Color IdentityColor()
    {
        string key = string.IsNullOrEmpty(IdentityKey) ? Initials : IdentityKey;
        var colors = Tokens.ChartColors;
        return colors[(int)(IdentityHash(key) % (uint)colors.Length)];
    }

    /// <summary>
    /// FNV-1a 32-bit — deterministic across runs and processes, unlike <see cref="string.GetHashCode()"/>,
    /// which is randomized per process (.NET string hash randomization) and would reshuffle every
    /// identity's color on every app launch. Internal (not private) so tests can independently recompute
    /// the expected chart-color bucket for a given key without duplicating the algorithm.
    /// </summary>
    internal static uint IdentityHash(string key)
    {
        uint hash = 2166136261;
        foreach (char c in key)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash;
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

    private int PixelSize(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => Tokens.CellSm,
            AvatarSize.Md => Tokens.Cell,
            AvatarSize.Lg => Tokens.CellLg,
            _ => Tokens.Cell,
        };

    private float FontSizeFor(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => Tokens.FontSizeCaption,
            AvatarSize.Md => Tokens.FontSizeSmall,
            AvatarSize.Lg => Tokens.FontSizeEmphasis,
            _ => Tokens.FontSizeSmall,
        };
}
