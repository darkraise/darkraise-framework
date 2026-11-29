namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Form-field scaffold — mirrors the web template's <c>&lt;Field&gt;</c>.
/// Pairs an optional Label, the bound Input control, an optional Hint,
/// and an Error message. Error renders in the destructive accent and
/// replaces Hint when set. In the default <see cref="Orientation.Vertical"/>
/// orientation the label sits in a top strip; in <see cref="Orientation.Horizontal"/>
/// it moves into a left column beside the input while the hint/error footer
/// stays under the input column.
/// </summary>
public class Field : Panel
{
    public Field()
    {
        Padding = Padding.Zero;
        Layout = new StackLayout(Orientation.Vertical, ThemeTokens.FormLabelGap);
    }

    private string _label = "";
    public string Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private string _hint = "";
    public string Hint
    {
        get => _hint;
        set
        {
            if (_hint == value)
                return;
            _hint = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private string _error = "";
    public string Error
    {
        get => _error;
        set
        {
            if (_error == value)
                return;
            _error = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private bool _required;
    public bool Required
    {
        get => _required;
        set
        {
            if (_required == value)
                return;
            _required = value;
            // The asterisk widens the label, so an auto-measured horizontal column must re-resolve.
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private Orientation _orientation = Orientation.Vertical;

    /// <summary>
    /// Where the label sits relative to the input. <see cref="Orientation.Vertical"/> (default)
    /// stacks the label above the input; <see cref="Orientation.Horizontal"/> moves it into a
    /// left column beside the input, while the hint/error footer stays under the input column.
    /// </summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            // A horizontal field labels a single-line input far more often than a multi-line one, so
            // Center is the better default there; Start stays the Vertical default and stays available.
            if (!_labelAlignExplicit)
                _labelAlign = value == Orientation.Horizontal ? LabelAlign.Center : LabelAlign.Start;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private int _labelWidth;

    /// <summary>
    /// Width of the left label column in <see cref="Orientation.Horizontal"/> mode. <c>0</c> (default)
    /// auto-measures the label and adds one <c>FormLabelGap</c>; a fixed value lets stacked fields share
    /// one aligned column. Ignored in <see cref="Orientation.Vertical"/> mode.
    /// </summary>
    public int LabelWidth
    {
        get => _labelWidth;
        set
        {
            if (_labelWidth == value)
                return;
            _labelWidth = value;
            UpdateReservedStrips();
            Invalidate();
        }
    }

    private LabelAlign _labelAlign = LabelAlign.Start;
    private bool _labelAlignExplicit;

    /// <summary>
    /// Vertical placement of the label within the left column in <see cref="Orientation.Horizontal"/>
    /// mode. Defaults to <see cref="LabelAlign.Center"/> in <see cref="Orientation.Horizontal"/> mode
    /// and <see cref="LabelAlign.Start"/> in <see cref="Orientation.Vertical"/> mode — set it explicitly
    /// to pin a choice across an <see cref="Orientation"/> change. <see cref="LabelAlign.Start"/>
    /// top-aligns the label with the input's first line — the right choice for a multi-line input;
    /// <see cref="LabelAlign.Center"/> centres it against the input's own arranged height. Ignored in
    /// <see cref="Orientation.Vertical"/> mode.
    /// </summary>
    public LabelAlign LabelAlign
    {
        get => _labelAlign;
        set
        {
            _labelAlignExplicit = true;
            if (_labelAlign == value)
                return;
            _labelAlign = value;
            Invalidate();
        }
    }

    private LabelTextAlign _labelTextAlign = LabelTextAlign.Left;

    /// <summary>
    /// Horizontal alignment of the label text. Applies in BOTH orientations — deliberately, not just
    /// Horizontal. In <see cref="Orientation.Horizontal"/> mode the label lives in the left column
    /// (<c>[0, contentArea.X)</c>) and aligns within it directly.
    ///
    /// <para>In <see cref="Orientation.Vertical"/> mode, <see cref="LabelTextAlign.Left"/> (default)
    /// paints across Field's own full content-box width (<c>contentArea.Width</c>) exactly as before
    /// this property existed — unconditionally, regardless of the Input.
    /// <see cref="LabelTextAlign.Center"/> and <see cref="LabelTextAlign.Right"/> instead align against
    /// the INPUT's own arranged width, NOT Field's: Field has no explicit width of its own, so a
    /// Stretch-aligned outer container (the framework default — every control stretches to fill its
    /// parent's cross axis unless it opts out) stretches Field to fill that container, while an Input
    /// given an explicit <c>Width</c> keeps that width and does not stretch with it (a stack layout only
    /// stretches children that have no explicit cross-size of their own). So Field's content box can end
    /// up wider than the Input actually painted below the label — aligning Center/Right against Field's
    /// box in that case would visually detach the label from the input it labels, which defeats the
    /// point of the property, so they track the Input's width instead. Left is unaffected by any of this
    /// because it always paints from the near edge regardless of the box width, which is exactly why it
    /// can stay unconditional.</para>
    /// </summary>
    public LabelTextAlign LabelTextAlign
    {
        get => _labelTextAlign;
        set
        {
            if (_labelTextAlign == value)
                return;
            _labelTextAlign = value;
            Invalidate();
        }
    }

    private bool _trimLabel;

    /// <summary>
    /// When true, a label wider than its <see cref="Orientation.Horizontal"/> column ends in an ellipsis instead of
    /// being clipped. Default false. Ignored in <see cref="Orientation.Vertical"/> mode.
    /// </summary>
    public bool TrimLabel
    {
        get => _trimLabel;
        set
        {
            if (_trimLabel == value)
                return;
            _trimLabel = value;
            Invalidate();
        }
    }

    private Tooltip? _tooltip;

    /// <summary>Text shown in a tooltip over the field. Null (the default) or empty shows none.</summary>
    public string? ToolTip
    {
        get => _tooltip?.Text;
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                if (_tooltip is null)
                    return;
                _tooltip.Target = null;
                _tooltip.Dispose();
                _tooltip = null;
                return;
            }
            if (_tooltip is null)
                _tooltip = new Tooltip { Target = this, Text = value };
            else
                _tooltip.Text = value;
        }
    }

    protected override void OnDisposing()
    {
        _tooltip?.Dispose();
        _tooltip = null;
        base.OnDisposing();
    }

    // Height of the painted label strip reserved above the input in Vertical mode.
    private const int LabelStrip = 22;

    // Height of the painted hint/error strip reserved below the input (both orientations).
    private const int FooterStrip = 20;

    private Control? _input;
    private Control? _trailing;
    private Panel? _row;

    public Control? Input
    {
        get => _input;
        set
        {
            if (ReferenceEquals(_input, value))
                return;

            // Label and Hint/Error render via OnPaintContent, not as child
            // controls — so the only child is the bound Input. Reserve the label
            // and footer strips via padding (top+bottom in Vertical, left+bottom
            // in Horizontal), then paint into those strips in OnPaintContent
            // (which sits OUTSIDE the padded content-box where the input lives).
            //
            // Field OWNS its input: replacing one disposes the outgoing control and everything under
            // it. Dispose() alone is flat, and a composite input's descendants keep native EDIT
            // handles and scheduler registrations that only the recursive walk frees.
            if (_input is not null)
            {
                DetachFromParent(_input);
                ContainerControl.DisposeTree(_input);
            }
            _input = value;
            RebuildRow();
            UpdateReservedStrips();
        }
    }

    /// <summary>
    /// A small control pinned to the right of the input on the same line — a help glyph, a unit
    /// badge, a generate button. Null (the default) leaves the field exactly as it was: the input is
    /// its only child and the vertical stack arranges it alone. The label column and the hint/error
    /// strip are untouched either way, because both are painted into padding rather than laid out.
    /// </summary>
    public Control? Trailing
    {
        get => _trailing;
        set
        {
            if (ReferenceEquals(_trailing, value))
                return;

            // Field OWNS its trailing control, exactly as it owns its input. RebuildRow only ever
            // detaches whatever _trailing points at, so without this the outgoing control would keep
            // its docked band in the row and stay interactive behind its replacement.
            if (_trailing is not null)
            {
                DetachFromParent(_trailing);
                ContainerControl.DisposeTree(_trailing);
            }

            _trailing = value;
            RebuildRow();
        }
    }

    /// <summary>
    /// <see cref="ContainerControl.Detach"/>, unlike <see cref="ContainerControl.Remove"/>, does not
    /// tell the layout to drop its per-child state — so a control moved out of the row would stay in
    /// <see cref="DockLayout"/>'s position map, which is what pins it after it is disposed.
    /// </summary>
    private static void DetachFromParent(Control child)
    {
        if (child.Parent is not ContainerControl parent)
            return;
        parent.Detach(child);
        parent.Layout?.OnChildRemoved(child);
    }

    /// <summary>
    /// Re-seat the input and the trailing control. Both move with <see cref="ContainerControl.Detach"/>
    /// and never with Remove: Remove would dispose a subtree that is only being re-parented, and Field
    /// disposes what it owns at replacement time instead. The trailing control is added FIRST because
    /// <see cref="DockLayout"/> walks its children in order and a Fill child reached first takes the
    /// entire rect, leaving the Right band nothing. The gap between the input and the glyph is the
    /// trailing control's own: its Margin, or its Width.
    /// </summary>
    private void RebuildRow()
    {
        if (_input is not null)
            DetachFromParent(_input);
        if (_trailing is not null)
            DetachFromParent(_trailing);

        if (_trailing is null)
        {
            if (_row is not null)
            {
                Remove(_row); // its children were detached above, so this disposes an empty panel
                _row = null;
            }
            if (_input is not null)
                Add(_input);
            return;
        }

        if (_row is null)
        {
            _row = new Panel { Layout = new DockLayout() };
            Add(_row);
        }

        var dock = (DockLayout)_row.Layout!;
        dock.SetDockPosition(_trailing, DockPosition.Right);
        _row.Add(_trailing);
        if (_input is not null)
        {
            dock.SetDockPosition(_input, DockPosition.Fill);
            _row.Add(_input);
        }
    }

    [ThemeExempt(
        "the reserved strips are a layout scaffold, not themeable spacing: the label claims exactly one strip "
            + "(the top in Vertical, the left column in Horizontal) and the footer the bottom, while every "
            + "remaining Padding inset is a literal zero standing for a side that reserves nothing — an absence, "
            + "not a spacing choice"
    )]
    private void UpdateReservedStrips()
    {
        int bottom = (string.IsNullOrEmpty(Hint) && string.IsNullOrEmpty(Error)) ? 0 : FooterStrip;
        Padding padding;
        if (Orientation == Orientation.Horizontal)
        {
            // An EXPLICIT LabelWidth reserves the column even with no label text: a self-labelling
            // control (a checkbox whose own caption is the label) still belongs in the form's input
            // column, and there is no label to auto-measure it from. Without a width, an empty label
            // reserves nothing, exactly as before.
            int left = string.IsNullOrEmpty(Label) ? LabelWidth : ResolveLabelColumnWidth();
            padding = new Padding(left, 0, 0, bottom);
        }
        else
        {
            int top = string.IsNullOrEmpty(Label) ? 0 : LabelStrip;
            padding = new Padding(0, top, 0, bottom);
        }
        if (Padding == padding)
            return;
        Padding = padding;
        RequestHostLayout();
    }

    // Horizontal left-column width: an explicit LabelWidth wins; otherwise the label's natural
    // single-line width plus one FormLabelGap of breathing room before the input. Measured at
    // FontWeightBold — the same weight OnPaintContent paints the label at (fontStyle: 1) — so the
    // reserved column matches the painted glyphs instead of under-reserving for the narrower regular weight.
    private int ResolveLabelColumnWidth()
    {
        if (LabelWidth > 0)
            return LabelWidth;
        var labelText = Required ? Label + " *" : Label;
        float measured = ThemeRenderer.MeasureText(labelText, Tokens.FontSizeSm, Tokens.FontWeightBold).Width;
        return (int)MathF.Ceiling(measured) + ThemeTokens.FormLabelGap;
    }

    // A theme change (e.g. Density swap) can shift FontSizeSm or the font family; an auto-measured
    // horizontal column caches its width from the old tokens until re-resolved. Rather than have every
    // Field self-subscribe to ThemeManager.TokensChanged, piggyback on the OnThemeChanged hook the
    // framework already drives across every visual-tree control on a live switch (Window/Popover/etc.
    // RefreshThemeTree) — no extra subscription, so no unhook/leak surface to maintain. Vertical and
    // fixed-width columns are constants untouched by tokens, so they're left alone (also skipped by
    // UpdateReservedStrips' own no-op-if-unchanged guard, but the condition here keeps the common paths
    // from even attempting the recompute).
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        if (Orientation == Orientation.Horizontal && LabelWidth == 0)
            UpdateReservedStrips();
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // contentArea is the padding-inset content-box — the same rectangle the
        // input child occupies. The label/footer live in the padding strips, so
        // paint OUTSIDE the content-box: the label above it (Vertical) or in the
        // left column (Horizontal), and the footer below it, never over the input.
        if (!string.IsNullOrEmpty(Label))
        {
            var labelText = Required ? Label + " *" : Label;
            int hAlign = LabelTextAlign switch
            {
                LabelTextAlign.Center => 1,
                LabelTextAlign.Right => 2,
                _ => 0,
            };
            if (Orientation == Orientation.Horizontal)
            {
                // The label lives in the left column [0, contentArea.X); the input starts at contentArea.X.
                // Start top-aligns with the input's first line, Center centres against the whole column.
                int vAlign = LabelAlign == LabelAlign.Center ? 1 : 0;
                // Center tracks the INPUT's arranged height, not Field's: a Stretch-aligned parent makes
                // Field taller than an input that carries its own explicit Height, and centring against
                // the box would detach the label from the control it names. Same rule the Vertical
                // branch applies on the other axis.
                float bandHeight = vAlign == 0 || Input is not { Height: > 0 } ? contentArea.Height : Input.Height;
                _labelVAlignForTest = vAlign;
                _labelBandHeightForTest = bandHeight;
                // Right-aligned text across the whole column would end flush against the input; it stops
                // one FormLabelGap short, the same breathing room a start-aligned label gets after it.
                float columnWidth =
                    LabelTextAlign == LabelTextAlign.Right
                        ? Math.Max(0, contentArea.X - ThemeTokens.FormLabelGap)
                        : contentArea.X;
                ctx.DrawText(
                    labelText,
                    Tokens.FontFamily,
                    Tokens.FontSizeSm,
                    fontStyle: 1,
                    Tokens.Foreground,
                    0,
                    contentArea.Y,
                    columnWidth,
                    bandHeight,
                    hAlign: hAlign,
                    vAlign: vAlign,
                    trim: TrimLabel
                );
            }
            else
            {
                float labelY = contentArea.Y - LabelStrip;
                // Left always paints across Field's own content-box width, unconditionally — this is
                // the historical, byte-identical-to-before-this-property formula, and Left needs no
                // other formula because near-alignment starts at the same edge regardless of box width.
                // Center/Right instead track the Input's own ARRANGED width: Field has no explicit
                // width of its own, so a Stretch-aligned outer container stretches Field to fill it,
                // while an Input given an explicit Width does not stretch with it and keeps its own
                // (narrower) size — see the LabelTextAlign XML doc for the full reasoning. Falls back
                // to contentArea.Width when there is no Input yet, or its width has not resolved to a
                // positive value (e.g. before the first layout pass).
                float labelWidth = hAlign == 0 || Input is not { Width: > 0 } ? contentArea.Width : Input.Width;
                ctx.DrawText(
                    labelText,
                    Tokens.FontFamily,
                    Tokens.FontSizeSm,
                    fontStyle: 1,
                    Tokens.Foreground,
                    contentArea.X,
                    labelY,
                    labelWidth,
                    18,
                    hAlign: hAlign,
                    vAlign: 1
                );
            }
        }

        string footer = string.IsNullOrEmpty(Error) ? Hint : Error;
        if (!string.IsNullOrEmpty(footer))
        {
            var color = string.IsNullOrEmpty(Error) ? Tokens.ForegroundMuted : Tokens.Destructive.Base;
            float footerY = contentArea.Y + contentArea.Height + 2;
            ctx.DrawText(
                footer,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                color,
                contentArea.X,
                footerY,
                contentArea.Width,
                16,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    private int _labelVAlignForTest;
    private float _labelBandHeightForTest;

    internal int LabelVAlignForTest => _labelVAlignForTest;

    internal float LabelBandHeightForTest => _labelBandHeightForTest;

    /// <summary>Drives one content paint through a caller-supplied context so tests can read what the
    /// label was aligned against without a live window. Takes the context rather than constructing one —
    /// this NativeAOT-compatible assembly ships no test-only <see cref="IDrawingContext"/> stub.</summary>
    internal void PaintForTest(IDrawingContext ctx)
    {
        var padding = Padding;
        var contentArea = new Rectangle(
            padding.Left,
            padding.Top,
            Math.Max(0, Width - padding.Horizontal),
            Math.Max(0, Height - padding.Vertical)
        );
        OnPaintContent(ctx, contentArea);
    }
}
