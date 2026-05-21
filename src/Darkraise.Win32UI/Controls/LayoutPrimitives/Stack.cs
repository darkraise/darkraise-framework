namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Gap scale shared by <see cref="Stack"/> and <see cref="Inline"/>. Matches
/// the web template's gap enum: a static spacing ladder plus a special
/// <see cref="Density"/> value that defers to <c>Tokens.StackGap</c>.
/// </summary>
public enum StackGap { None, Xs, Sm, Md, Lg, Xl, Density }

/// <summary>
/// Vertical layout primitive. Wraps a <see cref="StackLayout"/> in
/// <see cref="Orientation.Vertical"/> mode and exposes the same Gap / Align
/// / Justify / Wrap props as the web template's <c>&lt;Stack&gt;</c>.
/// </summary>
public class Stack : Panel
{
    private StackGap _gap = StackGap.Md;
    private StackAlign _align = StackAlign.Stretch;
    private StackJustify _justify = StackJustify.Start;

    public Stack()
    {
        Layout = BuildLayout();
    }

    public StackGap Gap
    {
        get => _gap;
        set { _gap = value; RebuildLayout(); }
    }

    public StackAlign Align
    {
        get => _align;
        set { _align = value; RebuildLayout(); }
    }

    public StackJustify Justify
    {
        get => _justify;
        set { _justify = value; RebuildLayout(); }
    }

    /// <summary>
    /// Web parity: <c>Wrap</c> exists on the web type but flex-wrap doesn't
    /// translate cleanly to a single-axis StackLayout in retained mode. The
    /// property is accepted for API parity but takes effect only when
    /// <see cref="StackLayout"/> grows wrap support (Phase 5+).
    /// </summary>
    public bool Wrap { get; set; }

    private protected virtual Orientation StackOrientation => Orientation.Vertical;

    private StackLayout BuildLayout() => new(StackOrientation, ResolveGap(_gap))
    {
        Align = _align,
        Justify = _justify,
    };

    private void RebuildLayout()
    {
        Layout = BuildLayout();
        if (IsVisualNode) PerformLayout();
    }

    private int ResolveGap(StackGap g) => g switch
    {
        StackGap.None    => 0,
        StackGap.Xs      => 4,
        StackGap.Sm      => 8,
        StackGap.Md      => 16,
        StackGap.Lg      => 24,
        StackGap.Xl      => 32,
        // Density-aware gap reads from the active density tokens; matches
        // the web template's `data-gap="density"` value resolving to
        // var(--density-stack-gap).
        StackGap.Density => Tokens.StackGap,
        _                => 16,
    };

    protected internal override void OnThemeChanged()
    {
        // Token-driven gap (Density value) needs to re-resolve on theme change.
        if (_gap == StackGap.Density) RebuildLayout();
        base.OnThemeChanged();
    }
}
