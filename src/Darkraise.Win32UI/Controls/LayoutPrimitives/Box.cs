namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using LayoutPadding = Darkraise.Win32UI.Layout.Padding;

/// <summary>
/// Padded surface block with discrete spacing/surface/radius knobs. Mirrors
/// the web template's <c>&lt;Box&gt;</c> primitive — radius values resolve
/// through theme tokens so flipping the global Radius axis reshapes every
/// Box live.
/// </summary>
public class Box : Panel
{
    public enum BoxPadding
    {
        None,
        Sm,
        Md,
        Lg,
        Xl,
        Density,
    }

    public enum BoxSurfaceVariant
    {
        None,
        Muted,

        /// <summary>
        /// The card surface color only (<see cref="SurfaceLevel.Raised"/>). For a
        /// real card — drop shadow, container padding, vertical stack, scroll-fill —
        /// use the <see cref="Controls.Card"/> control instead of dialing a Box up.
        /// </summary>
        Card,
        Accent,
    }

    public enum BoxRounded
    {
        None,
        Sm,
        Md,
        Lg,
        Full,
    }

    private BoxPadding _padding = BoxPadding.None;
    private BoxSurfaceVariant _surfaceVariant = BoxSurfaceVariant.None;
    private BoxRounded _rounded = BoxRounded.None;

    public Box()
    {
        // Panel defaults — children paint themselves, Box just wraps them.
    }

    private SemanticVariant _borderVariant = SemanticVariant.Default;
    private Color _customBorderColor; // alpha 0 = unset → falls back to the active accent

    /// <summary>
    /// Border colour variant. <see cref="SemanticVariant.Default"/> keeps the existing border
    /// (only shown when <see cref="Bordered"/>); the semantic variants paint a coloured border
    /// (even without <see cref="Bordered"/>); <see cref="SemanticVariant.Custom"/> uses
    /// <see cref="CustomBorderColor"/>. Distinct from <see cref="Variant"/>, which sets the surface.
    /// </summary>
    public SemanticVariant BorderVariant
    {
        get => _borderVariant;
        set
        {
            _borderVariant = value;
            ApplyBorderVariant();
        }
    }

    /// <summary>
    /// Border colour used when <see cref="BorderVariant"/> is <see cref="SemanticVariant.Custom"/>.
    /// Any colour is accepted — one of the 18 theme accent swatches via
    /// <see cref="Theming.AccentColor.GetBaseColor"/>, or an arbitrary <see cref="Color"/>.
    /// </summary>
    public Color CustomBorderColor
    {
        get => _customBorderColor;
        set
        {
            _customBorderColor = value;
            if (_borderVariant == SemanticVariant.Custom)
                ApplyBorderVariant();
        }
    }

    private void ApplyBorderVariant()
    {
        // Panel.BorderColor overrides the default border and shows even when Bordered is off.
        // Null (Default) restores the Bordered-driven neutral border.
        BorderColor = _borderVariant.ResolveBorder(Tokens, _customBorderColor);
        InvalidateBoxStyle();
    }

    /// <summary>
    /// Uniform interior padding scale. <see cref="BoxPadding.Density"/> reads
    /// the framework default spacing token <see cref="ThemeTokens.ContainerPadding"/>.
    /// </summary>
    public BoxPadding Spacing
    {
        get => _padding;
        set
        {
            if (_padding == value)
                return;
            _padding = value;
            Padding = new LayoutPadding(ResolveSpacing(value));
            InvalidateBoxStyle();
            RequestHostLayout();
        }
    }

    /// <summary>Convenience alias for <see cref="Panel.Surface"/> in Box terms.</summary>
    public BoxSurfaceVariant Variant
    {
        get => _surfaceVariant;
        set
        {
            _surfaceVariant = value;
            base.Surface = value switch
            {
                BoxSurfaceVariant.None => SurfaceLevel.None,
                BoxSurfaceVariant.Muted => SurfaceLevel.Sunken,
                BoxSurfaceVariant.Card => SurfaceLevel.Raised,
                // Accent can't ride a fixed SurfaceLevel — its fill tracks the live accent at a
                // fixed alpha (§3.4), so ComputeBoxStyle special-cases it below instead.
                BoxSurfaceVariant.Accent => SurfaceLevel.None,
                _ => SurfaceLevel.None,
            };
            InvalidateBoxStyle();
        }
    }

    /// <summary>Toggle a 1px theme-aware border via <see cref="Panel.ShowBorder"/>.</summary>
    public bool Bordered
    {
        get => ShowBorder;
        set
        {
            ShowBorder = value;
            InvalidateBoxStyle();
        }
    }

    /// <summary>
    /// Discrete corner-radius scale. <see cref="BoxRounded.Full"/> goes to
    /// 9999 (effectively pill / circle for square children).
    /// </summary>
    public BoxRounded Rounded
    {
        get => _rounded;
        set
        {
            _rounded = value;
            CornerRadius = ResolveRadius(value);
            InvalidateBoxStyle();
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var style = base.ComputeBoxStyle();
        if (_surfaceVariant != BoxSurfaceVariant.Accent)
            return style;

        // §3.4 subtle recipe: Primary composited at 14% over the host — the same fixed alpha as
        // SelectionFill — rather than a flat SurfaceLevel tint, so the callout tracks the live accent.
        style = style with
        {
            Background = Tokens.SelectionFill,
        };

        // Hairline rule (layout.md): any Box with a fill is bordered. Accent's hairline is Primary at
        // the §6 halo alpha (25%) rather than the neutral Muted/Card border. An explicit BorderVariant
        // still wins — ApplyBorderOverrides layers its BorderColor override on top of whatever this
        // returns, so a semantic/custom variant is untouched.
        if (ShowBorder && _borderVariant == SemanticVariant.Default)
        {
            style = style with
            {
                BorderColor = Tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)),
                BorderWidth = 1f,
            };
        }

        return style;
    }

    [ThemeExempt(
        "BoxPadding.None (and the unreachable default arm) is the defined absence of padding — zero has no "
            + "token; every other arm resolves a Spacing*/ContainerPadding token"
    )]
    private static int ResolveSpacing(BoxPadding p) =>
        p switch
        {
            BoxPadding.None => 0,
            BoxPadding.Sm => Tokens.SpacingSm,
            BoxPadding.Md => Tokens.SpacingMd,
            BoxPadding.Lg => Tokens.SpacingLg,
            BoxPadding.Xl => Tokens.SpacingXl,
            BoxPadding.Density => Tokens.ContainerPadding,
            _ => 0,
        };

    [ThemeExempt(
        "BoxRounded.None (and the unreachable default arm) is definitionally zero radius — square corners; "
            + "every other arm resolves a Radius* token"
    )]
    private static int ResolveRadius(BoxRounded r) =>
        r switch
        {
            BoxRounded.None => 0,
            BoxRounded.Sm => Tokens.RadiusSm,
            BoxRounded.Md => Tokens.RadiusMd,
            BoxRounded.Lg => Tokens.RadiusLg,
            BoxRounded.Full => ThemeTokens.RadiusPill,
            _ => 0,
        };

    protected internal override void OnThemeChanged()
    {
        // Corner radius tracks the Radius axis, and every non-None padding preset now reads a
        // density-scaled spacing token (Sm..Xl via SpacingSm..SpacingXl, Density via
        // ContainerPadding) — none of them are theme-independent any more, so all re-resolve on
        // theme change. None stays untouched since it always resolves to 0 regardless.
        if (_padding != BoxPadding.None)
            Padding = new LayoutPadding(ResolveSpacing(_padding));
        CornerRadius = ResolveRadius(_rounded);
        // The variant border colour comes from theme tokens, so re-resolve it on theme change.
        ApplyBorderVariant();
        base.OnThemeChanged();
    }
}
