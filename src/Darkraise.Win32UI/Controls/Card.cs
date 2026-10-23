namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A themed card container — Panel with the Raised surface role, border, rounded corners, and a subtle drop shadow.
/// Common pattern for grouping related content with visual separation.
/// </summary>
public class Card : Panel
{
    public Card()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        // ComputeBoxStyle reads Tokens.RadiusLg live, so the corner radius tracks the Radius axis on
        // every theme change without callers refreshing properties manually.
        Padding = _derivedPadding = new Padding(Tokens.ContainerPadding);
        Layout = _defaultLayout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
    }

    // Only the card's own stack and padding are re-derived on a theme change; a layout the caller set (a DockLayout
    // holding dock positions, say) would lose its state if it were replaced, and a padding the caller set would revert.
    private StackLayout _defaultLayout;
    private Padding _derivedPadding;

    private SemanticVariant _borderVariant = SemanticVariant.Default;
    private Color _customBorderColor; // alpha 0 = unset → falls back to the active accent

    /// <summary>Gap either side of a Legend caption, between the border it breaks and the text.</summary>
    [ThemeExempt(
        "legend geometry, not spacing: this is how much border the caption erases either side of "
            + "itself, a property of the drawn shape rather than a gap between two things, and a scale "
            + "token would leave the caption sitting on the line it is meant to break"
    )]
    private const int LegendGap = 6;

    /// <summary>How far in from the left corner a Legend caption starts, so it clears the radius.</summary>
    [ThemeExempt("see LegendGap — the caption must start past the corner arc, which is a shape fact")]
    private const int LegendInset = 10;

    private string _header = "";

    /// <summary>
    /// The card's title. Empty (the default) draws no header at all, which is what a card used purely
    /// as a container wants.
    /// </summary>
    public string Header
    {
        get => _header;
        set
        {
            if (_header == value)
                return;
            _header = value;
            UpdateHeaderPadding();

            // Whether the box model draws the border depends on there BEING a legend to break it, so
            // gaining or losing a header changes the box style, not only the painted caption.
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    private CardHeaderStyle _headerStyle = CardHeaderStyle.Inset;

    /// <summary>How <see cref="Header"/> is drawn. Ignored while the header is empty.</summary>
    public CardHeaderStyle HeaderStyle
    {
        get => _headerStyle;
        set
        {
            if (_headerStyle == value)
                return;
            _headerStyle = value;
            UpdateHeaderPadding();
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    private bool HasHeader => _header.Length > 0;

    private bool DrawsLegend => _headerStyle == CardHeaderStyle.Legend && HasHeader;

    private Control? _headerContent;

    /// <summary>
    /// A control seated in the legend, after the caption, and OUTSIDE the content flow — it is not
    /// measured or arranged with <see cref="ContainerControl.Children"/>.
    /// <para>
    /// This is what makes a real group box: a section whose whole body can be switched off wears the
    /// switch on its own border, where it reads as governing the group. Put inside the body it reads
    /// as one more member of the set it governs, which is the thing a group box exists to avoid.
    /// Needs a non-empty <see cref="Header"/> in either style; the caption is what the control is
    /// seated beside. A <see cref="CardHeaderStyle.Legend"/> seats it on the border after the
    /// caption, a <see cref="CardHeaderStyle.Inset"/> at the trailing edge of the header row.
    /// </para>
    /// </summary>
    public Control? HeaderContent
    {
        get => _headerContent;
        set
        {
            if (ReferenceEquals(_headerContent, value))
                return;

            if (_headerContent is not null)
                Remove(_headerContent);

            _headerContent = value;
            if (value is not null)
                Add(value);

            UpdateHeaderPadding();
            RequestHostLayout();
        }
    }

    /// <summary>The children that take part in the content flow — everything but the header seat.</summary>
    private IReadOnlyList<Control> FlowChildren =>
        _headerContent is null ? Children : Children.Where(c => !ReferenceEquals(c, _headerContent)).ToList();

    /// <summary>The legend's own height: the caption, or the seated control when that is taller.</summary>
    private int LegendHeight =>
        _headerContent is null
            ? HeaderTextHeight
            : Math.Max(HeaderTextHeight, _headerContent.Measure(new Size(int.MaxValue, int.MaxValue)).Height);

    /// <summary>
    /// An inset header row with a control seated in it — the ordinary card header a section wears
    /// when its title is inside the box rather than straddling the border.
    /// <para>The caption is optional here, unlike a legend's: a legend with no text is a border with
    /// no break in it, which is just a card, but a header row carrying only its actions is an
    /// ordinary thing to want. A seat is enough on its own to earn the row.</para>
    /// </summary>
    private bool SeatsInsetHeader => _headerStyle == CardHeaderStyle.Inset && _headerContent is not null;

    /// <summary>The inset header strip: the caption's own height, or the seat's when that is taller.
    /// A strip sized to the text alone would let a seated button hang into the first row of content,
    /// which is the same overlap the legend's padding already accounts for.</summary>
    private int InsetHeaderHeight => SeatsInsetHeader ? Math.Max(HeaderTextHeight, SeatSize.Height) : HeaderTextHeight;

    /// <summary>Gap between an inset caption and the control seated after it.</summary>
    private static int InsetHeaderGap => Tokens.SpacingSm;

    private Size SeatSize => _headerContent!.Measure(new Size(int.MaxValue, int.MaxValue));

    /// <summary>
    /// Reserve the room the caption needs above the children.
    /// <para>
    /// A legend straddles the top border, so only HALF its height is inside the card and the content
    /// starts below the caption rather than below the border. An inset caption is wholly inside, so it
    /// costs its full height — which is the difference between the two styles.
    /// </para>
    /// </summary>
    private void UpdateHeaderPadding()
    {
        // A legend straddles the border: half of it sits above, outside the box, and half hangs BELOW
        // the border and into the box. The top inset therefore has to clear both — the strip above,
        // plus whichever is larger of the ordinary container padding and the half that hangs in. With
        // only the container padding under it, a legend taller than that padding (a caption is not,
        // but a seated switch is) overlapped the first row of content.
        int above =
            DrawsLegend ? LegendHeight / 2
            : SeatsInsetHeader ? InsetHeaderHeight
            : HasHeader ? HeaderTextHeight
            : 0;
        // A CAPTION's hanging half is what the container padding was always sized to absorb, and a
        // legend card stays shorter than an inset one because of it. A SEAT is taller than a caption,
        // and the difference is not absorbed by anything — it hung into the first row. Only that
        // difference is added, so a text-only legend measures exactly as it did.
        int below = Tokens.ContainerPadding + (DrawsLegend && HasHeader ? Math.Max(0, (LegendHeight - HeaderTextHeight) / 2) : 0);

        var padding = new Padding(Tokens.ContainerPadding, above + below, Tokens.ContainerPadding, Tokens.ContainerPadding);

        _derivedPadding = padding;
        if (Padding == padding)
            return;
        Padding = padding;
        RequestHostLayout();
    }

    private static int HeaderTextHeight => (int)MathF.Ceiling(Tokens.FontSizeSm) + 4;

    /// <summary>
    /// Border colour variant. <see cref="SemanticVariant.Default"/> is the neutral theme border;
    /// the semantic variants recolour the border to their token set; <see cref="SemanticVariant.Custom"/>
    /// uses <see cref="CustomBorderColor"/>.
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
        // Drives Panel.BorderColor, which overrides the default border. Null (Default) keeps the
        // existing neutral border that Card always shows.
        BorderColor = _borderVariant.ResolveBorder(Tokens, _customBorderColor);
        InvalidateBoxStyle();
    }

    /// <summary>
    /// The legend seat is measured out of the flow, and the card is never narrower than its own
    /// legend — a caption plus a switch that ran past the corner would be drawn over the border it is
    /// supposed to break.
    /// </summary>
    public override Size MeasureOverride(Size available)
    {
        if (_headerContent is null)
            return base.MeasureOverride(available);

        var flow = Layout is not null ? Layout.Measure(FlowChildren, available, Padding) : base.MeasureOverride(available);

        // An inset header is a row inside the content box, so its floor is the container padding
        // either side rather than the legend's corner inset. The caption is measured with the
        // legend's bold metric and painted with a lighter one, so this can only over-reserve — which
        // widens a minimum and never clips a caption.
        if (SeatsInsetHeader)
        {
            // No caption means no gap after one, so a header row that is only its seat reserves the
            // seat and the padding either side and nothing more.
            int caption = HasHeader ? LegendTextWidth() + InsetHeaderGap : 0;
            int header = Tokens.ContainerPadding + caption + SeatSize.Width + Tokens.ContainerPadding;
            return new Size(Math.Max(flow.Width, header), flow.Height);
        }

        if (!DrawsLegend)
            return flow;

        int legend =
            LegendInset
            + LegendTextWidth()
            + LegendGap
            + _headerContent.Measure(new Size(int.MaxValue, int.MaxValue)).Width
            + LegendInset;
        return new Size(Math.Max(flow.Width, legend), flow.Height);
    }

    /// <summary>The caption's own width, measured with the same font the legend paints it in.</summary>
    private int LegendTextWidth() =>
        HasHeader ? (int)MathF.Ceiling(ThemeRenderer.MeasureText(_header, Tokens.FontSizeSm, Tokens.FontWeightBold).Width) : 0;

    protected override BoxStyle ComputeBoxStyle()
    {
        // Cards carry a fixed, gentle drop shadow so they read as lifted off the
        // page — the §5 Raise1 level (a softer lift than the Raise2 popover/menu
        // ramp).
        var baseStyle = base.ComputeBoxStyle();
        var style = baseStyle with { Radius = new CornerRadius(Tokens.RadiusLg), Shadows = Tokens.Raise1 };

        if (!DrawsLegend)
            return style;

        // A legend card paints its OWN box, because the box model cannot draw the shape it needs.
        //
        // The card's bounds are taller than its border: the top strip is where the caption straddles,
        // and it must show whatever is BEHIND the card. So the fill, the border and the shadow are all
        // suppressed here and redrawn in OnPaintContent against the bordered rectangle alone — leaving
        // the box model to fill the whole bounds would put a band of card colour above the border,
        // which reads as the background overflowing the box.
        return style with
        {
            BorderColor = null,
            Background = null,
            BackgroundGradient = null,
            Shadows = default,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (!HasHeader)
            return;

        ArgumentNullException.ThrowIfNull(ctx);

        if (!DrawsLegend)
        {
            // Inset: an ordinary muted caption at the top of the content box. Painted rather than
            // added as a child so both styles look the same to a caller — Children holds what the
            // caller put there, whichever header style is set.
            // A seated control owns the trailing end of the strip, so the caption is given the room
            // left over rather than the whole width — otherwise a long title runs under the seat and
            // trims against the card's edge instead of against the control beside it. The strip is
            // as tall as the taller of the two, and the caption stays centred in it.
            int seatReserve = SeatsInsetHeader ? SeatSize.Width + InsetHeaderGap : 0;
            ctx.DrawText(
                _header,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 1,
                Tokens.ForegroundMuted,
                Tokens.ContainerPadding,
                Tokens.ContainerPadding,
                Math.Max(0, Width - (Tokens.ContainerPadding * 2) - seatReserve),
                InsetHeaderHeight,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );
            return;
        }

        var border = _borderVariant.ResolveBorder(Tokens, _customBorderColor) ?? Tokens.Border;
        // The same colour the box model would have filled with, so suppressing its fill above changes
        // only WHERE the card is painted, never what it looks like.
        var fill = GetPaintedBackground();
        var style = CurrentBoxStyle;
        float bw = style.EffectiveBorderThickness.Uniform;
        var radius = style.Radius;

        // The box is the card MINUS the strip the caption straddles. Everything above `top` stays
        // unpainted so whatever sits behind the card shows through there — that gap is what makes the
        // caption read as sitting on the border rather than on a block of card colour.
        //
        // Integer division so the box edge lands on a whole pixel.
        float top = LegendHeight / 2;
        float boxHeight = Height - top;

        // Two concentric fills, NOT a stroke — the same border-box paint the box model uses for an
        // opaque bordered card (VisualTreeRenderer). A stroke is centred on its rectangle, so it needs
        // the geometry offset by half its width to land on whole pixels, and getting that wrong renders
        // one theme pixel of border as two antialiased ones. Filling the border colour and covering all
        // but a `bw` frame of it has no centre to align, so it is exactly as wide as the theme says at
        // any thickness, and matches every ordinary Card in the same dialog.
        ctx.FillRoundedRect(0f, top, Width, boxHeight, radius, border);
        ctx.FillRoundedRect(bw, top + bw, Width - (2 * bw), boxHeight - (2 * bw), radius.Inner(bw), fill);

        var (textWidth, _) = ctx.MeasureText(_header, Tokens.FontFamily, Tokens.FontSizeSm, fontStyle: 1);
        float gapStart = LegendInset - LegendGap;
        float seatWidth = _headerContent is null ? 0f : _headerContent.Width + LegendGap;
        float gapWidth = textWidth + seatWidth + (LegendGap * 2);

        // Erase the length of border the caption crosses — exactly the rows the frame occupies,
        // downward only: painting above the line would put card colour back into the strip that has to
        // stay clear, and painting further down would eat into the fill for no reason.
        ctx.FillRectangle(gapStart, top, gapWidth, bw, fill);

        ctx.DrawText(
            _header,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 1,
            Tokens.ForegroundMuted,
            LegendInset,
            0,
            textWidth + 2,
            LegendHeight,
            hAlign: 0,
            vAlign: 1,
            trim: false
        );
    }

    protected internal override void OnThemeChanged()
    {
        // The variant border colour comes from theme tokens, so re-resolve it; the corner radius is read
        // live in ComputeBoxStyle, so base.OnThemeChanged's InvalidateBoxStyle picks up the new axis.
        ApplyBorderVariant();
        // The constructor snapshots StackGap into the StackLayout at construction time, so a live
        // density switch must re-snapshot it too, or the child gap goes stale (Collapsible/AdornedInput idiom).
        if (ReferenceEquals(Layout, _defaultLayout))
            Layout = _defaultLayout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
        // A legend's top inset is derived from the font size, so a density or type-scale switch has to
        // re-derive it for the same reason the gap above is re-snapshotted.
        if (Padding == _derivedPadding)
            UpdateHeaderPadding();
        // base.OnThemeChanged() MUST run before RequestHostLayout(): it stamps Control's theme-generation
        // counter, which is what stops a re-entrant layout pass (e.g. a Transition re-touching OwnerWindow
        // in EnsureChildTree) from seeing this control as still theme-stale and calling back into
        // OnThemeChanged() again. Requesting layout first left the stamp uncommitted during that
        // re-entrant pass, recursing indefinitely (stack overflow) whenever a Card lived inside a
        // Transition during a live theme change. Every other OnThemeChanged override in the framework
        // follows base-first (see StackPanel/Grid/AdornedInput/Collapsible) — keep this one consistent.
        base.OnThemeChanged();
        RequestHostLayout();
    }

    /// <summary>
    /// Override layout: when Card has explicit height and a single child,
    /// fill the child to available space (so ScrollViewer fills the Card).
    /// When multiple children, use StackLayout normally.
    /// </summary>
    public override void PerformLayout()
    {
        var ep = GetEffectivePadding();
        Rectangle bounds;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.GetClientRect(Handle, out var rect);
            // GetClientRect reports physical pixels; the arrange pass below runs in logical units.
            float scale = DpiUtil.ScaleFor(Handle);
            bounds = new Rectangle(0, 0, DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
        }

        // Card re-implements PerformLayout and never calls base, so it resolves for itself — against
        // its own padding-inset content box, which is narrower than the width an ancestor would use.
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: MeasuredWidthWasImposed);

        var inner = new Rectangle(ep.Left, ep.Top, bounds.Width - ep.Horizontal, bounds.Height - ep.Vertical);

        var flow = FlowChildren;

        // Seated on the border, vertically centred in the strip the caption straddles, immediately
        // after the caption. Arranged before the flow so a re-entrant measure of the flow sees the
        // seat at its final size.
        if (_headerContent is not null && DrawsLegend)
        {
            var seat = _headerContent.Measure(new Size(int.MaxValue, int.MaxValue));
            int seatX = LegendInset + LegendTextWidth() + LegendGap;
            int seatY = Math.Max(0, (LegendHeight - seat.Height) / 2);
            _headerContent.ArrangeOverride(new Rectangle(seatX, seatY, seat.Width, seat.Height));
        }
        else if (SeatsInsetHeader && _headerContent is { } insetHeader)
        {
            // Trailing edge of the header strip, the way a section header wears its actions. Clamped
            // to the leading padding rather than trusted to fit: a card narrower than its own header
            // would otherwise arrange the seat past its right edge, where nothing paints it and no
            // hit test reaches it — a control the user can see no way to press.
            var seat = SeatSize;
            int seatX = Math.Max(Tokens.ContainerPadding, Width - Tokens.ContainerPadding - seat.Width);
            int seatY = Tokens.ContainerPadding + Math.Max(0, (InsetHeaderHeight - seat.Height) / 2);
            insetHeader.ArrangeOverride(new Rectangle(seatX, seatY, seat.Width, seat.Height));
        }

        // Single child + fixed height → fill child to inner bounds
        // This lets ScrollViewer fill the Card and scroll internally
        if (HasExplicitHeight && flow.Count == 1)
        {
            ArrangeFill(flow[0], inner);
            return;
        }

        // Multiple children → use StackLayout for content-sized layout
        if (Layout is not null)
            Layout.Arrange(flow, bounds, ep);
        else
            foreach (var child in flow)
                ArrangeFill(child, inner);
    }
}
