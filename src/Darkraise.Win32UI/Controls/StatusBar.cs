namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The persistent strip at the bottom edge of a main window (window-shell.md §StatusBar): a
/// <c>CellSm</c>-high bar on <see cref="SurfaceLevel.Header"/> with a 1px <c>BorderSubtle</c> top hairline,
/// a flexible leading <see cref="Message"/> zone, and a right-aligned row of intrinsic-width
/// <see cref="Cells"/>. Ambient, glanceable state only — actions belong in a <see cref="ToolBar"/>,
/// messages needing acknowledgment in a <see cref="Banner"/> or dialog.
/// </summary>
public class StatusBar : Panel
{
    /// <summary>The bar is never blank: an empty <see cref="Message"/> falls back to this.</summary>
    public const string RestingMessage = "Ready";

    private readonly Inline _cells = new() { Gap = StackGap.Sm };

    // A vertical stack stretches its one occupant to the zone's width and centres it, so a long message is cut
    // with "…" where the cells begin; a horizontal stack arranged the label at its whole text width, under the cells.
    private readonly Panel _messageZone = new()
    {
        Layout = new StackLayout(Orientation.Vertical) { Justify = StackJustify.Center },
    };
    private readonly Label _message = MutedLabel(RestingMessage);
    private Control? _leading;
    private StatusBarTone _tone;

    public StatusBar()
    {
        ApplyTokenMetrics();
        Surface = SurfaceLevel.Header;
        BorderThickness = new BorderThickness(0, 1, 0, 0);

        var dock = new DockLayout();
        Layout = dock;
        dock.SetDockPosition(_cells, DockPosition.Right);
        Add(_cells);
        _messageZone.Add(_message);
        // Added LAST so DockLayout's LastChildFill flexes it into whatever the cells leave over.
        Add(_messageZone);
    }

    /// <summary>The leading status message. Blank input resets to <see cref="RestingMessage"/>.</summary>
    public string Message
    {
        get => _message.Text;
        set => _message.Text = string.IsNullOrWhiteSpace(value) ? RestingMessage : value;
    }

    /// <summary>
    /// Optional content for the flexible leading zone in place of the plain <see cref="Message"/> label —
    /// a cell row, a status dot, a breadcrumb. Setting null restores the label, which still carries
    /// whatever <see cref="Message"/> was last written. The previous occupant is detached, not disposed —
    /// the caller keeps ownership of it, unlike <see cref="AppBar.Leading"/>, which disposes on swap.
    /// </summary>
    public Control? Leading
    {
        get => _leading;
        set
        {
            if (ReferenceEquals(_leading, value))
                return;
            // Detach, never Remove: Remove disposes, which would destroy the caller's control on a swap
            // and the bar's own message label on a restore.
            foreach (var occupant in _messageZone.Children.ToArray())
                _messageZone.Detach(occupant);
            _leading = value;
            _messageZone.Add(value ?? _message);
            RefreshItemsIn(value ?? _message);
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The bar's fill; <see cref="StatusBarTone.Neutral"/> is the header recipe every bar had before.</summary>
    public StatusBarTone Tone
    {
        get => _tone;
        set
        {
            if (_tone == value)
                return;
            _tone = value;
            // The accent band is its own edge; a hairline across its top would read as a seam.
            BorderThickness = value == StatusBarTone.Accent ? new BorderThickness(0, 0, 0, 0) : new BorderThickness(0, 1, 0, 0);
            InvalidateBoxStyle(animate: false);
            RefreshItemStyles();
            Invalidate();
        }
    }

    /// <summary>The trailing cells, in the order they were added. Live view of the trailing zone.</summary>
    public IReadOnlyList<Control> Cells => _cells.Children;

    /// <summary>Appends a right-aligned trailing cell and re-flows the bar.</summary>
    public void AddCell(Control cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        _cells.Add(cell);
        RefreshItemsIn(cell);
        RequestHostLayout();
        Invalidate();
    }

    /// <summary>
    /// Re-resolve every <see cref="StatusBarItem"/> in the bar. Items build their colours from the bar's
    /// <see cref="Tone"/>, so one that was detached while the tone changed keeps the old colours; a caller
    /// that swaps content inside its own container calls this after the swap.
    /// </summary>
    public void RefreshItemStyles() => RefreshItemsIn(this);

    private static void RefreshItemsIn(Control control)
    {
        if (control is StatusBarItem item)
            item.OnBarToneChanged();
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                RefreshItemsIn(child);
    }

    /// <summary>Plain text cell — Small/12 in <c>ForegroundMuted</c>.</summary>
    public static Label TextCell(string text) => MutedLabel(text);

    /// <summary>Numeric cell in the mono face, so a changing value does not jitter the row's width.</summary>
    public static Label MonoCell(string text)
    {
        var label = MutedLabel(text);
        label.Mono = true;
        return label;
    }

    private static Label MutedLabel(string text) =>
        new()
        {
            Text = text,
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
        };

    // Setting Control.BorderColor would store a concrete Color and re-apply it verbatim forever, leaving
    // a live theme flip with the previous theme's hairline; leaving it unset resolves to Tokens.Border,
    // one step stronger than the bar's spec. Reading the token here keeps both correct.
    protected override BoxStyle ComputeBoxStyle()
    {
        var style = base.ComputeBoxStyle() with { BorderColor = Tokens.BorderSubtle };
        return _tone == StatusBarTone.Accent ? style with { Background = Tokens.Primary.Base } : style;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged(); // base FIRST — stamps the theme generation before any dependent refresh
        ApplyTokenMetrics();
    }

    // Window-destroy disposal (ContainerControl.DisposeChildren) only walks in-tree children, and a
    // non-null Leading detaches _message from the tree — so without this it never gets disposed and
    // leaks an armed NativeWindow finalizer per bar.
    protected override void OnDisposing()
    {
        if (_leading is not null)
            _message.Dispose();
        base.OnDisposing();
    }

    // CellSm and SpacingSm are density-scaled, and both are EXPLICIT sizes this control owns: a runtime
    // density switch moves the tokens and nothing else would ever rewrite them.
    private void ApplyTokenMetrics()
    {
        Height = Tokens.CellSm;
        // Padding.Zero as the base rather than a literal 0 vertical inset: DRUI020 rejects raw numeric
        // arguments to Padding outright, including zero.
        Padding = Padding.Zero with
        {
            Left = Tokens.SpacingSm,
            Right = Tokens.SpacingSm,
        };
        // The leading zone flexes right up to the trailing row, so the minimum zone separation has to be
        // an inset on the row itself — a Margin would be dropped, DockLayout does not read it.
        _cells.Padding = Padding.Zero with
        {
            Left = Tokens.SpacingLg,
        };
    }
}
