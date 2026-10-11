namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Gap scale shared by <see cref="StackPanel"/> and <see cref="Inline"/>. Matches
/// the web template's gap enum: a static spacing ladder plus a special
/// <see cref="Density"/> value that defers to the framework default spacing
/// token <c>Tokens.StackGap</c>.
/// </summary>
public enum StackGap
{
    None,
    Xs,
    Sm,
    Md,
    Lg,
    Xl,
    Density,
}

/// <summary>
/// Vertical layout primitive. Wraps a <see cref="StackLayout"/> in
/// <see cref="Orientation.Vertical"/> mode and exposes the same Gap / Align
/// / Justify / Wrap props as the web template's <c>&lt;Stack&gt;</c>.
/// </summary>
public class StackPanel : Panel
{
    private StackGap _gap = StackGap.Density;
    private StackAlign _align = StackAlign.Stretch;
    private StackJustify _justify = StackJustify.Start;

    public StackPanel()
    {
        Layout = BuildLayout();
    }

    public StackGap Gap
    {
        get => _gap;
        set
        {
            if (_gap == value)
                return;
            _gap = value;
            RebuildLayout();
        }
    }

    public StackAlign Align
    {
        get => _align;
        set
        {
            if (_align == value)
                return;
            _align = value;
            RebuildLayout();
        }
    }

    public StackJustify Justify
    {
        get => _justify;
        set
        {
            if (_justify == value)
                return;
            _justify = value;
            RebuildLayout();
        }
    }

    /// <summary>
    /// Web parity only: <c>Wrap</c> exists on the web type but flex-wrap doesn't
    /// translate cleanly to a single-axis <see cref="StackLayout"/> in retained
    /// mode. The property is accepted so builder/serialized call sites compile
    /// but is a permanent no-op — it never wraps. Use <c>WrapPanel</c> /
    /// <see cref="FlowLayout"/> when wrapping is actually needed (§13.5).
    /// </summary>
    [Obsolete("No-op — wrapping is WrapPanel/FlowLayout's job (§13.5).")]
    public bool Wrap { get; set; }

    private protected virtual Orientation StackOrientation => Orientation.Vertical;

    private StackLayout BuildLayout() => new(StackOrientation, ResolveGap(_gap)) { Align = _align, Justify = _justify };

    private void RebuildLayout()
    {
        Layout = BuildLayout();
        RequestHostLayout();
        Invalidate();
    }

    [ThemeExempt("StackGap.None is definitionally zero — a semantic no-gap sentinel; every other arm resolves a token")]
    private static int ResolveGap(StackGap g) =>
        g switch
        {
            StackGap.None => 0,
            StackGap.Xs => Tokens.SpacingXs,
            StackGap.Sm => Tokens.SpacingSm,
            StackGap.Md => Tokens.SpacingMd,
            StackGap.Lg => Tokens.SpacingLg,
            StackGap.Xl => Tokens.SpacingXl,
            // Framework default gap — the fixed StackGap spacing token.
            StackGap.Density => Tokens.StackGap,
            _ => Tokens.SpacingMd,
        };

    /// <summary>
    /// The gap is baked into the StackLayout at construction/rebuild time (<see cref="BuildLayout"/>),
    /// so a live density switch would otherwise leave it stale — re-run BuildLayout to re-pull the
    /// now-current tokens (Collapsible/AdornedInput idiom).
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        RebuildLayout();
    }
}
