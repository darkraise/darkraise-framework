namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single show/hide pane with a clickable header — mirrors the web
/// template's <c>&lt;Collapsible&gt;</c>. Toggling <see cref="IsOpen"/>
/// tweens the content region's height (a slide reveal matching the web
/// template's <c>data-state</c> height keyframes) and reflows the hosting
/// layout so siblings and scroll ranges track the change.
/// </summary>
public class Collapsible : Panel, IFrameTickable
{
    /// <summary>Tween duration for the current direction — §7 open tempo, or its 60%-rule close
    /// counterpart while <see cref="_animTarget"/> is 0. Read live (never snapshotted) so a theme/density
    /// change mid-flight is honoured on the very next tick.</summary>
    private float AnimDurationMs =>
        _animTarget > 0f ? ThemeTokens.MotionOpenMs : ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;

    internal float AnimDurationMsForTest => AnimDurationMs;

    /// <summary>
    /// The Padding exists solely to reserve the header strip: the only live metric is
    /// <see cref="HeaderHeight"/> (Tokens.Cell/CellLg) on top; the zero sides are the
    /// absence of an inset, not a spacing value.
    /// </summary>
    [ThemeExempt("structural zero insets — the padding's only live metric is the token-driven HeaderHeight top strip")]
    private Padding HeaderStripPadding => new(0, HeaderHeight, 0, 0);

    public Collapsible()
    {
        // Reserve the header strip via top padding so the StackLayout arranges
        // the content child below it instead of over the title text.
        Padding = HeaderStripPadding;
        Layout = new StackLayout(Orientation.Vertical);
        Focusable = true;
    }

    // containers.md: "Header is a single tab stop. Enter/Space toggles."
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private CollapsibleHeaderSize _headerSize = CollapsibleHeaderSize.Default;

    /// <summary>
    /// How tall the header row is. <see cref="CollapsibleHeaderSize.Large"/> is what
    /// <see cref="Accordion.AddPane"/> gives its panes (containers.md: "Pane header: height CellLg
    /// (40) for the default reading-oriented accordion"); <see cref="CollapsibleHeaderSize.Compact"/>
    /// is for a sidebar section, which is a navigation row rather than something to read.
    /// </summary>
    public CollapsibleHeaderSize HeaderSize
    {
        get => _headerSize;
        set
        {
            if (_headerSize == value)
                return;
            _headerSize = value;
            Padding = HeaderStripPadding;
            RequestHostLayout();
            Invalidate();
        }
    }

    private ChevronPlacement _chevronPlacement = ChevronPlacement.Trailing;

    /// <summary>Which end of the header the chevron sits at. <see cref="ChevronPlacement.Leading"/> is the
    /// sidebar-section look, where the chevron reads as the row's disclosure control.</summary>
    public ChevronPlacement ChevronPlacement
    {
        get => _chevronPlacement;
        set
        {
            if (_chevronPlacement == value)
                return;
            _chevronPlacement = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private float TrailingInset => _chevronPlacement == ChevronPlacement.Trailing ? ChevronReserve : Tokens.SpacingSm;

    private int HeaderHeight =>
        _headerSize switch
        {
            CollapsibleHeaderSize.Compact => Tokens.CellSm,
            CollapsibleHeaderSize.Large => Tokens.CellLg,
            _ => Tokens.Cell,
        };

    private Control? _headerActions;

    /// <summary>
    /// A control seated at the trailing edge of the header row, inboard of the chevron — the actions
    /// that belong to this section rather than to its content.
    /// <para>It lives in <see cref="ContainerControl.Children"/> so it paints and hit-tests normally,
    /// but it is arranged by <see cref="PerformLayout"/> rather than by the content flow: the header
    /// is reserved padding, not a row the layout knows about. A press that lands on it does not reach
    /// the header's own toggle, so a button here cannot also collapse the section.
    /// </para>
    /// </summary>
    public Control? HeaderActions
    {
        get => _headerActions;
        set
        {
            if (ReferenceEquals(_headerActions, value))
                return;
            if (_headerActions is not null)
                Remove(_headerActions);
            _headerActions = value;
            if (value is not null)
                Add(value);
            RequestHostLayout();
            Invalidate();
        }
    }

    private CollapsibleHeaderStyle _headerStyle = CollapsibleHeaderStyle.Standard;

    /// <summary>How the title is drawn; <see cref="CollapsibleHeaderStyle.Caps"/> is the panel-column look.</summary>
    public CollapsibleHeaderStyle HeaderStyle
    {
        get => _headerStyle;
        set
        {
            if (_headerStyle == value)
                return;
            _headerStyle = value;
            Invalidate();
        }
    }

    private string? _headerSummary;

    /// <summary>
    /// A short line shown right-aligned in the header, in <c>ForegroundSubtle</c>, only while the pane is collapsed:
    /// what the hidden content would say at a glance ("3 layers · Sky"). Ignored while
    /// <see cref="HeaderSummaryContent"/> is set.
    /// </summary>
    public string? HeaderSummary
    {
        get => _headerSummary;
        set
        {
            if (_headerSummary == value)
                return;
            _headerSummary = value;
            Invalidate();
        }
    }

    private Control? _headerSummaryContent;
    private bool _summaryWasVisible;
    private bool _summaryWasHitTestVisible;
    private bool _summaryWasHitTestTransparent;

    /// <summary>
    /// A control shown in place of <see cref="HeaderSummary"/> (a swatch, a chip), seated at the trailing end of the
    /// header inboard of <see cref="HeaderActions"/>, visible only while collapsed. Display only: it is made
    /// hit-test-transparent, so a press on it toggles the header like any other press on the strip. Replacing or
    /// clearing it hands the old control back with the visibility and hit-test flags it had when it was set.
    /// </summary>
    public Control? HeaderSummaryContent
    {
        get => _headerSummaryContent;
        set
        {
            if (ReferenceEquals(_headerSummaryContent, value))
                return;
            if (_headerSummaryContent is { } old)
            {
                Detach(old);
                old.IsHitTestTransparent = _summaryWasHitTestTransparent;
                old.IsHitTestVisible = _summaryWasHitTestVisible;
                old.Visible = _summaryWasVisible;
            }
            _headerSummaryContent = value;
            if (value is not null)
            {
                _summaryWasVisible = value.Visible;
                _summaryWasHitTestVisible = value.IsHitTestVisible;
                _summaryWasHitTestTransparent = value.IsHitTestTransparent;
                value.IsHitTestVisible = false;
                value.IsHitTestTransparent = true;
                value.Visible = !_isOpen;
                Add(value);
            }
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Where the summary content was last put, in this control's coordinates.</summary>
    private Rectangle _summarySeat;

    // Text drawing here has no tracking control, so a hair space between letters stands in for letter-spacing.
    private const char HairSpace = ' ';

    internal static string CapsTitle(string title)
    {
        var upper = title.ToUpperInvariant();
        var builder = new System.Text.StringBuilder(upper.Length * 2);
        for (int i = 0; i < upper.Length; i++)
        {
            if (i > 0 && !char.IsLowSurrogate(upper[i]))
                builder.Append(HairSpace);
            builder.Append(upper[i]);
        }
        return builder.ToString();
    }

    /// <summary>The right end of a summary: inboard of the seated actions when there are any, else
    /// <paramref name="fallback"/>.</summary>
    private int SummaryRight(int fallback) =>
        _headerActions is { Visible: true } && _actionsSeat.Width > 0 ? _actionsSeat.X - Tokens.SpacingSm : fallback;

    /// <summary>Width the chevron reserves at the trailing edge of the header.</summary>
    private static float ChevronReserve => Tokens.SpacingSm + ChevronSize;

    private const float ChevronSize = 16f;

    /// <summary>Whether this pane asks for a share of the accordion's leftover height instead of
    /// being sized by its content. See <see cref="Accordion.AddPane"/>.</summary>
    public bool FillsAvailableHeight { get; set; }

    /// <summary>The live 0..1 reveal, for an <see cref="Accordion"/> sharing height by it.</summary>
    internal float OpenFraction => _openFraction;

    internal int HeaderHeightForLayout => HeaderHeight;

    /// <summary>The whole pane's height when fully open, written by the hosting <see cref="Accordion"/>
    /// for a filling pane. A filling pane's arranged height tracks its tween, so its content is laid out
    /// at this height for the whole slide and the clip reveals it, instead of being resized every frame.</summary>
    internal int FillOpenHeight { get; set; }

    // Header-row hover/press state, gated the same way as ToggleSwitch's _overSwitch/_pressInSwitch:
    // the whole control's IsHovered/IsPressed can in principle be set from anywhere in its bounds,
    // but §6 states apply to the header row only.
    private bool _overHeader;
    private bool _pressInHeader;

    public string Title { get; set; } = "";

    private bool _titleVisible = true;

    /// <summary>
    /// False leaves the header its band, chevron and toggle but draws no title, for a header whose actions already
    /// name what it holds (a row of tabs). <see cref="Title"/> keeps its value.
    /// </summary>
    public bool TitleVisible
    {
        get => _titleVisible;
        set
        {
            if (_titleVisible == value)
                return;
            _titleVisible = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Raised whenever <see cref="IsOpen"/> changes, with the new state. Fires on
    /// the logical state change (when toggled or set), not when the slide
    /// animation settles — so coordinators like <see cref="Accordion"/> can react
    /// immediately rather than waiting for a later input event.
    /// </summary>
    public event Action<bool>? OpenChanged;

    private bool _isOpen = true;
    private float _openFraction = 1f; // 0 = collapsed, 1 = fully expanded
    private bool _animating;
    private float _animStart;
    private float _animTarget;
    private float _animElapsed;

    // Content size captured when a tween starts; the content cannot change size
    // during a tween (Content changes cancel it) so this is reused per frame
    // instead of re-measuring the subtree.
    private int _contentNaturalHeight;
    private int _contentNaturalWidth;
    private int _lastReportedHeight = -1;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            OpenChanged?.Invoke(value);
            if (_headerSummaryContent is { } summary)
                summary.Visible = !value;
            if (_content is null)
            {
                Invalidate();
                return;
            }

            if (CanAnimate())
            {
                // Keep the content visible for the whole tween — including the
                // close direction so it slides up rather than vanishing — then
                // hide it once a close settles (see OnFrameTick).
                _content.Visible = true;
                var cs = _content.Measure(new Size(Math.Max(Width, 0), int.MaxValue));
                _contentNaturalHeight = cs.Height;
                _contentNaturalWidth = cs.Width;
                _animStart = _openFraction;
                _animTarget = value ? 1f : 0f;
                _animElapsed = 0f;
                _animating = true;
                _lastReportedHeight = ReportedHeight();
                // Swap the clip on instantly (animate:false) — a boolean clip
                // must not ride the BoxStyle TransitionEngine, which would report
                // the pre-change (unclipped) style until its first tick and let
                // the first slide frame overflow into the next pane.
                InvalidateBoxStyle(animate: false); // enable the child clip while sliding
                TickScheduler = OwnerWindow?.FrameScheduler;
                TickScheduler?.RegisterContinuous(this);
                RequestHostLayout();
            }
            else
            {
                // Not yet live (constructed but unattached / not arranged): snap
                // to the target and ask the host to reflow so a pane that opened
                // before its first layout still gets room for its content.
                _openFraction = value ? 1f : 0f;
                _content.Visible = value;
                RequestHostLayout();
                Invalidate();
            }
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            // A tween in flight measures/clips against the outgoing child; cancel
            // it before swapping so the new (or absent) content isn't sized from
            // a stale fraction or left under a dangling clip.
            CancelAnimation();
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (value is not null)
            {
                value.Visible = _isOpen;
                Add(value);
            }
        }
    }

    private bool CanAnimate() => IsVisualNode && Width > 0 && Height > 0 && OwnerWindow?.FrameScheduler is not null;

    private int ReportedHeight() => HeaderHeight + (int)MathF.Round(_contentNaturalHeight * _openFraction);

    private void CancelAnimation()
    {
        if (!_animating)
            return;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        _animating = false;
        _openFraction = _isOpen ? 1f : 0f;
        InvalidateBoxStyle(animate: false); // release the child clip
    }

    public override Size MeasureOverride(Size available)
    {
        int contentH = 0;
        int contentW = 0;
        if (_content is not null && (_isOpen || _animating))
        {
            int naturalH,
                naturalW;
            if (_animating)
            {
                naturalH = _contentNaturalHeight;
                naturalW = _contentNaturalWidth;
            }
            else
            {
                var cs = _content.Measure(new Size(Math.Max(available.Width, 0), int.MaxValue));
                naturalH = cs.Height;
                naturalW = cs.Width;
            }
            contentW = naturalW;
            contentH = (int)MathF.Round(naturalH * _openFraction);
        }
        return new Size(HasExplicitWidth ? AuthoredWidth : contentW, HeaderHeight + contentH);
    }

    /// <summary>
    /// Arranges the two things the content flow cannot: the seated header actions, which live in the
    /// reserved strip, and the content, which is given the whole box beneath that strip when this pane
    /// has been handed MORE height than its content needs (an <see cref="Accordion"/> filling pane).
    /// <para>The content keeps its natural height whenever the pane is content-sized, tween included:
    /// a slide works by clipping a full-height child, and re-arranging it to the tweened height every
    /// frame would resize the content instead of revealing it.</para>
    /// </summary>
    public override void PerformLayout()
    {
        if (!IsVisualNode || Width <= 0 || Height <= 0)
        {
            base.PerformLayout();
            return;
        }

        int header = HeaderHeight;
        int chevronReserve = _chevronPlacement == ChevronPlacement.Trailing ? (int)MathF.Ceiling(ChevronReserve) : 0;

        if (_headerActions is { Visible: true } actions)
        {
            int room = Math.Max(0, Width - chevronReserve - Tokens.SpacingSm * 2);
            var seat = actions.Measure(new Size(room, header));
            int w = Math.Min(seat.Width, room);
            int h = Math.Min(seat.Height, header);
            int x = Math.Max(0, Width - chevronReserve - Tokens.SpacingSm - w);
            _actionsSeat = new Rectangle(x, Math.Max(0, (header - h) / 2), w, h);
            actions.ArrangeOverride(_actionsSeat);
        }
        else
        {
            _actionsSeat = default;
        }

        if (_headerSummaryContent is { Visible: true } summary)
        {
            int right = SummaryRight(Width - chevronReserve - Tokens.SpacingSm);
            int room = Math.Max(0, right - Tokens.SpacingSm);
            var seat = summary.Measure(new Size(room, header));
            int w = Math.Min(seat.Width, room);
            int h = Math.Min(seat.Height, header);
            _summarySeat = new Rectangle(Math.Max(0, right - w), Math.Max(0, (header - h) / 2), w, h);
            summary.ArrangeOverride(_summarySeat);
        }
        else
        {
            _summarySeat = default;
        }

        if (_content is { Visible: true } content)
        {
            int natural = _animating ? _contentNaturalHeight : content.Measure(new Size(Math.Max(Width, 0), int.MaxValue)).Height;
            int remaining = Math.Max(0, Height - header);
            int arranged = Math.Max(natural, remaining);
            if (_animating && FillsAvailableHeight)
                arranged = Math.Max(arranged, FillOpenHeight - header);
            content.ArrangeOverride(new Rectangle(0, header, Math.Max(0, Width), arranged));
        }
    }

    // Clip the content to the (animating) bounds only while sliding so the
    // naturally-sized content reveals from under the header; when fully open
    // or closed there is no overflow, so leave overflow:visible (Panel default)
    // and let child drop shadows escape.
    protected override bool ClipsContent => _animating;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Header strip with title + chevron indicator. It lives in the top
        // padding reserved by HeaderHeight, so paint it above the content box
        // (contentArea starts below the reserved strip).
        if (string.IsNullOrEmpty(Title))
        {
            // Still a Tab stop that Enter toggles, so its empty header band shows the ring.
            PaintHeaderFocusRing(ctx, contentArea.Width);
            return;
        }
        int headerHeight = HeaderHeight;
        int headerY = contentArea.Y - headerHeight;

        // §6 header states: hover/pressed fills sit behind the title and chevron, one/two surface
        // steps above the host. IsHeaderPressed also covers an armed keyboard Space (base contract
        // sets IsPressed while _pressInHeader was pre-armed by OnKeyDown).
        var fill =
            IsHeaderPressed ? Tokens.Surface2
            : _overHeader ? Tokens.Surface1
            : (Color?)null;
        // The band stays full-bleed edge-to-edge — only the label/chevron below inset off it (see
        // titleX/chevronX). RadiusSm (a row-scale radius) matches every other row/chip hover recipe
        // in the system (TreeView row chips, Banner/NotificationCard close buttons) — RadiusLg is
        // reserved for Accordion's own outer container border, not its per-pane header bands.
        if (fill is { } f)
            ctx.FillRoundedRect(contentArea.X, headerY, contentArea.Width, headerHeight, Tokens.RadiusSm, f);

        // Hover/press move the chevron to full Foreground alongside the label (§6: "Chevron → Foreground").
        var chevronColor = (_overHeader || IsHeaderPressed) ? Tokens.Foreground : Tokens.ForegroundMuted;

        // Chevron rotates with the reveal: ChevronRight points right when collapsed (0°) and spins to
        // point down (90°) as the pane opens, in lock-step with the height slide. Declared ahead of
        // DrawText below so the title's width bound can stop exactly where the chevron begins.
        float chevronSize = ChevronSize;
        bool leading = _chevronPlacement == ChevronPlacement.Leading;

        // Label and chevron each inset SpacingSm from the header row's true edges (containers.md:
        // "leading padding SpacingSm", "trailing-aligned with SpacingSm right padding") — only the
        // hover/press fill above stays full-bleed.
        float chevronX = leading
            ? contentArea.X + Tokens.SpacingSm
            : contentArea.X + contentArea.Width - Tokens.SpacingSm - chevronSize;
        int titleX = leading ? (int)MathF.Ceiling(chevronX + chevronSize + Tokens.SpacingXs) : contentArea.X + Tokens.SpacingSm;
        float summaryLeft = float.PositiveInfinity;
        if (_headerSummaryContent is { Visible: true } && _summarySeat.Width > 0)
            summaryLeft = _summarySeat.X;
        else if (!_isOpen && _headerSummaryContent is null && !string.IsNullOrEmpty(_headerSummary))
            summaryLeft = PaintSummary(ctx, contentArea, headerY, headerHeight, titleX);

        bool caps = _headerStyle == CollapsibleHeaderStyle.Caps;
        if (_titleVisible)
        {
            ctx.DrawText(
                caps ? CapsTitle(Title) : Title,
                Tokens.FontFamily,
                caps ? Tokens.FontSizeSmall : Tokens.FontSizeMd,
                fontStyle: 1,
                caps ? Tokens.ForegroundMuted : Tokens.Foreground,
                titleX,
                headerY,
                TitleWidth(contentArea, titleX, summaryLeft),
                headerHeight,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );
        }
        float chevronY = headerY + (headerHeight - chevronSize) / 2f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            chevronX,
            chevronY,
            chevronSize,
            chevronColor,
            rotationDeg: _openFraction * 90f
        );

        // Focus-visible ring around the header row ONLY — never around the open content below it
        // (containers.md). The shared BoxStyle.FocusRing mechanism rings the whole control's box, so
        // this is painted manually, scoped to the header rect, reusing the same §6 ring recipe. Radius
        // matches the hover/press band above via BoxStyle.EffectiveRadius, so the ring never squares
        // off a rounded fill.
        PaintHeaderFocusRing(ctx, contentArea.Width);
    }

    private void PaintHeaderFocusRing(IDrawingContext ctx, int width)
    {
        if (IsFocusVisible)
            VisualTreeRenderer.PaintFocusRing(
                ctx,
                width,
                HeaderHeight,
                new BoxStyle { FocusRing = FocusRing.Default(Tokens), Radius = new CornerRadius(Tokens.RadiusSm) }
            );
    }

    /// <summary>
    /// How much room the title has: up to the chevron, and no further than the seated actions or the summary begin.
    /// <para>Without the second bound a header wide enough for its name but not for its name AND its
    /// buttons paints one over the other, which reads as neither. Trimmed to an ellipsis rather than hidden: on a wide
    /// header both fit and both show, and on a narrow one the actions win — which is the trade a
    /// header that has actions has already made.</para>
    /// </summary>
    internal float TitleWidth(Rectangle contentArea, int titleX, float summaryLeft = float.PositiveInfinity)
    {
        float width = contentArea.X + contentArea.Width - TrailingInset - titleX;
        if (_headerActions is { Visible: true } && _actionsSeat.Width > 0)
            width = Math.Min(width, Math.Max(0, _actionsSeat.X - Tokens.SpacingSm - titleX));
        if (!float.IsPositiveInfinity(summaryLeft))
            width = Math.Min(width, Math.Max(0, summaryLeft - Tokens.SpacingSm - titleX));
        return Math.Max(0, width);
    }

    /// <summary>Paints the text summary right-aligned against its bound, at most half the room after the title
    /// start, and returns its left edge for the title to stop at.</summary>
    private float PaintSummary(IDrawingContext ctx, Rectangle contentArea, int headerY, int headerHeight, int titleX)
    {
        string summary = _headerSummary!;
        float right = SummaryRight((int)(contentArea.X + contentArea.Width - TrailingInset));
        float room = MathF.Max(0f, (right - titleX) / 2f);
        var (measured, _) = ctx.MeasureText(summary, Tokens.FontFamily, Tokens.FontSizeSmall, 0);
        float width = MathF.Min(MathF.Ceiling(measured), room);
        float left = right - width;
        ctx.DrawText(
            summary,
            Tokens.FontFamily,
            Tokens.FontSizeSmall,
            0,
            Tokens.ForegroundSubtle,
            left,
            headerY,
            width,
            headerHeight,
            hAlign: 2,
            vAlign: 1,
            trim: true
        );
        return left;
    }

    private bool IsHeaderPressed => IsPressed && _pressInHeader;

    /// <summary>Where the seated actions were last put, in this control's coordinates. Kept here
    /// rather than read back off the child: the seat is this pane's decision, and a child is free to
    /// do what it likes with the bounds it is handed.</summary>
    private Rectangle _actionsSeat;

    /// <summary>Whether a header-strip point lands on the seated actions rather than the strip itself.</summary>
    private bool OverHeaderActions(int x, int y) =>
        _headerActions is { Visible: true }
        && _actionsSeat.Width > 0
        && x >= _actionsSeat.X
        && x < _actionsSeat.X + _actionsSeat.Width
        && y >= _actionsSeat.Y
        && y < _actionsSeat.Y + _actionsSeat.Height;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool overHeader = y < HeaderHeight && !string.IsNullOrEmpty(Title) && !OverHeaderActions(x, y);
        Cursor = overHeader ? CursorType.Hand : CursorType.Arrow;
        if (overHeader != _overHeader)
        {
            _overHeader = overHeader;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_overHeader)
        {
            _overHeader = false;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        // Record whether the press started in the header strip; the actual toggle happens in
        // OnClick (fired on the matching mouse-up, or by the base keyboard activation contract) so
        // a drag that leaves the control before release doesn't toggle it.
        // A press inside the seated actions belongs to whatever button it landed on; treating it as a
        // header press too would collapse the section out from under the click.
        _pressInHeader = y < HeaderHeight && !OverHeaderActions(x, y);
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        if (!Enabled || !_pressInHeader)
            return;
        // Click in the header strip toggles open/closed. Do NOT toggle a disabled-open pane
        // (containers.md: "a disabled-open pane stays open").
        IsOpen = !_isOpen;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        // A key bubbling up from the body belongs to the control that held focus; only the pane's
        // own focus activates the header.
        if (!IsFocused)
            return false;
        if (keyCode is VkReturn or VkSpace)
            // Keyboard activation always targets the header — pre-arm the same gate OnClick checks,
            // mirroring ToggleSwitch's _pressInSwitch fix (there is no keyboard equivalent of "outside
            // the header strip").
            _pressInHeader = true;
        return base.OnKeyDown(keyCode);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _animElapsed += deltaMs;
        float duration = AnimDurationMs;
        float t = duration <= 0f ? 1f : System.Math.Clamp(_animElapsed / duration, 0f, 1f);
        // Opening (fresh 0..1 elapsed fraction) decelerates via Entrance; closing accelerates via
        // Exit — both curves take t directly since t already resets to 0 at the start of each phase
        // (unlike the overlay hosts' continuous shown-ness progress, which never resets).
        float eased = _animTarget > 0f ? Easing.Entrance(t) : Easing.Exit(t);
        _openFraction = _animStart + (_animTarget - _animStart) * eased;

        if (t >= 1f)
        {
            _openFraction = _animTarget;
            _animating = false;
            if (!_isOpen && _content is not null)
                _content.Visible = false;
            InvalidateBoxStyle(animate: false); // release the child clip
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
            RequestHostLayout(); // final settle — guarantees exact terminal geometry
            return;
        }

        // Reflow the host only when the rounded pane height changes; the ease-out
        // tail produces several frames at the same integer height.
        // A filling pane's arranged height comes from its fraction, not its content, so every tick moves it.
        int reported = ReportedHeight();
        if (reported != _lastReportedHeight || FillsAvailableHeight)
        {
            _lastReportedHeight = reported;
            RequestHostLayout();
        }
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // Padding.Top reserves the header strip and is otherwise only set once, in the
        // constructor — a density switch must re-snapshot it or the header (which reads
        // HeaderHeight live in ReportedHeight/MeasureOverride/OnPaintContent) desyncs from
        // where StackLayout starts the content, causing the two to visually overlap.
        Padding = HeaderStripPadding;
        RequestHostLayout();
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }
}
