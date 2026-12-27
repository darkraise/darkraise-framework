namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Round user-avatar — mirrors the web template's <c>&lt;Avatar&gt;</c>.
/// Renders a circular surface containing, in precedence order, an <see cref="Source"/> image, the
/// caller's <see cref="Initials"/>, or a Lucide <see cref="IconKind.User"/> glyph fallback. The
/// initials/icon disc is neutral by default (never a solid accent fill — that reads as clickable,
/// §1.3) with an opt-in per-identity color (<see cref="UseIdentityColor"/>). Three sizes (Sm/Md/Lg).
/// </summary>
/// <remarks>
/// <see cref="Source"/> covers the "real photo" case; <see cref="Initials"/> covers the common "two
/// letters in a colored circle" pattern that dashboards rely on when no photo is available; the icon
/// fallback covers the case where neither is set (an unknown or anonymous identity).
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
    private AvatarShape _shape;
    private Color? _customBackground;
    private string? _identityKey;
    private bool _useIdentityColor;
    private ImageSource? _source;

    /// <summary>
    /// The photo to display, or <see langword="null"/> to fall back to <see cref="Initials"/> (and then
    /// the icon glyph) — the highest-precedence content: when set, it wins outright over both, cover-fit
    /// (<see cref="ImageSizeMode.Fill"/>) and clipped to the disc so it always fills the circle rather
    /// than letterboxing.
    ///
    /// <para><b>Pixel format.</b> Drawn through <see cref="Graphics.ImageSource.GetBitmap"/> — premultiplied
    /// BGRA8, the framework-wide contract; see <see cref="Graphics.ImageSource"/> for the full pixel-format
    /// and device-loss contract. This control never touches raw pixels.</para>
    ///
    /// <para><b>Ownership.</b> CALLER-owned, exactly like <see cref="Image.Source"/>: the avatar draws it
    /// but never disposes it, so one <see cref="Graphics.ImageSource"/> can be shared across several
    /// avatars (e.g. the same user photo reused in a header and a member-list row).</para>
    /// </summary>
    public ImageSource? Source
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value))
                return;
            _source = value;
            Invalidate();
        }
    }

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

    public AvatarShape Shape
    {
        get => _shape;
        set
        {
            if (_shape == value)
                return;
            _shape = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    private CornerRadius Corner =>
        _shape == AvatarShape.Square ? new CornerRadius(Tokens.RadiusSm) : new CornerRadius(ThemeTokens.RadiusPill);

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
            Radius = Corner,
        };
    }

    // Precedence: an image wins outright over Initials, which wins over the icon fallback — matching
    // status.md's Avatar anatomy ("Initials... Icon fallback: Lucide User glyph... same color as
    // initials would be"). A failed image paint (PaintImage returns false) falls through to Initials/icon
    // rather than leaving the disc blank.
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Source is { } source && PaintImage(ctx, contentArea, source, Corner))
            return;

        if (!string.IsNullOrEmpty(Initials))
        {
            PaintInitials(ctx, contentArea);
            return;
        }

        PaintIconFallback(ctx, contentArea);
    }

    private void PaintInitials(IDrawingContext ctx, Rectangle contentArea)
    {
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

    // Cover-fit (Fill, never Fit/letterbox — a circular crop must fill the disc) clipped to the circle.
    // Returns false when there is nothing to draw (a degenerate content box) or GetBitmap throws (a
    // non-bitmap backend, an oversized surface, or a native upload failure) so the caller can fall
    // through to Initials/the icon rather than leaving the disc blank; the throw never escapes into the
    // message loop's paint handler, mirroring Image.OnPaintContent's own guard.
    private static bool PaintImage(IDrawingContext ctx, Rectangle contentArea, ImageSource source, CornerRadius corner)
    {
        var (dest, src) = ImageFit.Compute(
            ImageSizeMode.Fill,
            source.Width,
            source.Height,
            contentArea.Width,
            contentArea.Height
        );
        if (dest.Width <= 0 || dest.Height <= 0)
            return false;

        uint state = ctx.SaveState();
        ctx.SetClipRoundedRect(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, corner);
        try
        {
            RetainedBitmap? bitmap = null;
            try
            {
                bitmap = source.GetBitmap(ctx);
            }
            catch (NotSupportedException)
            {
                // The offscreen capture contexts refuse retained bitmaps by design.
            }

            // A source already resident on a live window hands back its cached bitmap, which an offscreen
            // capture context cannot draw; both cases draw this frame from the CPU pixels.
            if (bitmap is not null && ctx.CanDrawRetainedBitmap(bitmap))
            {
                ctx.DrawRetainedBitmap(
                    bitmap,
                    dest.X + contentArea.X,
                    dest.Y + contentArea.Y,
                    dest.Width,
                    dest.Height,
                    src.X,
                    src.Y,
                    src.Width,
                    src.Height,
                    BitmapInterpolation.Linear
                );
            }
            else
            {
                source.DrawUnretained(
                    ctx,
                    dest.X + contentArea.X,
                    dest.Y + contentArea.Y,
                    dest.Width,
                    dest.Height,
                    src.X,
                    src.Y,
                    src.Width,
                    src.Height,
                    BitmapInterpolation.Linear
                );
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            // Balances the clip on every path, including the throw above.
            ctx.RestoreState(state);
        }
        return true;
    }

    private void PaintIconFallback(IDrawingContext ctx, Rectangle contentArea)
    {
        float size = IconFallbackSizeFor(Size);
        float x = contentArea.X + (contentArea.Width - size) / 2f;
        float y = contentArea.Y + (contentArea.Height - size) / 2f;
        IconPainter.Stroke(ctx, IconKind.User, x, y, size, ResolveForeground());
    }

    [ThemeExempt(
        "status.md Avatar anatomy: 'Icon fallback: Lucide User glyph at 12/16/20px for Sm/Md/Lg, same color "
            + "as initials would be'; no icon-size token exists (mirrors Badge.IconSizeFor's same exemption)"
    )]
    private static float IconFallbackSizeFor(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => 12f,
            AvatarSize.Lg => 20f,
            _ => 16f,
        };

    /// <summary>Test seam: exercises the content paint pass without a full measure/arrange/render cycle.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // §1.3/status.md Avatar recipe: Neutral default (Surface3 fill + Foreground initials + 1px Border,
    // for unknown users and overflow discs — never a solid Primary fill, which reads as clickable) vs.
    // Identity color (chart-color @14% fill + chart-color initials, no border — the one sanctioned reuse
    // of the chart ramp for non-UI-state meaning). CustomBackground is the escape hatch and wins over both.
    private (Color Background, Color? Border) ResolveFill()
    {
        if (CustomBackground is { } custom)
            return (custom, null);
        if (_useIdentityColor)
            return (IdentityTint(IdentityColor()), null);
        return (Tokens.Surface3, Tokens.Border);
    }

    private Color ResolveForeground() => _useIdentityColor && CustomBackground is null ? IdentityColor() : Tokens.Foreground;

    /// <summary>
    /// The colour an avatar with <see cref="UseIdentityColor"/> and this <see cref="IdentityKey"/> paints its initials
    /// in, for a caller that paints the same person without an <see cref="Avatar"/>.
    /// </summary>
    public static Color IdentityColorFor(ThemeTokens tokens, string key)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(key);
        var colors = tokens.ChartColors;
        return colors[(int)(IdentityHash(key) % (uint)colors.Length)];
    }

    /// <summary>The §3.4 subtle fill behind initials in <paramref name="identity"/>: that colour at 14%.</summary>
    internal static Color IdentityTint(Color identity) => identity.WithAlpha(36);

    private Color IdentityColor() => IdentityColorFor(Tokens, string.IsNullOrEmpty(IdentityKey) ? Initials : IdentityKey);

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
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : px, HasExplicitHeight ? AuthoredHeight : px);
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

    /// <summary>
    /// The disc's pixel diameter for a given size, from the shared cell ramp (Sm/Md/Lg = CellSm/Cell/CellLg).
    /// Internal and static so <see cref="AvatarGroup"/> stacks its discs on the exact same ramp rather than
    /// duplicating the numbers.
    /// </summary>
    internal static int PixelSize(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => ThemeManager.Current.CellSm,
            AvatarSize.Md => ThemeManager.Current.Cell,
            AvatarSize.Lg => ThemeManager.Current.CellLg,
            _ => ThemeManager.Current.Cell,
        };

    private static float FontSizeFor(AvatarSize s) =>
        s switch
        {
            AvatarSize.Sm => Tokens.FontSizeCaption,
            AvatarSize.Md => Tokens.FontSizeSmall,
            AvatarSize.Lg => Tokens.FontSizeEmphasis,
            _ => Tokens.FontSizeSmall,
        };
}
