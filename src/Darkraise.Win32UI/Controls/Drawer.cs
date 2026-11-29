namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Side-anchored sliding panel — mirrors the web template's
/// <c>&lt;Drawer&gt;</c>. Renders a panel anchored to an edge of the
/// parent (left / right / top / bottom) over a blurred, dimmed backdrop
/// (matching <see cref="ModalDialog"/>), with an optional close button in the
/// sheet's top-right. Often used for narrow form sheets or filter panels.
/// </summary>
public class Drawer : ContainerControl, IFrameTickable, IVisualEffect, IOverlayHost
{
    // A topmost child of whatever hosts it: nothing painted by a sibling subtree may composite over
    // it, so while this control is visible the renderer stops hoisting overlay decorations out of
    // any scope containing it, at any depth. Closed, it is invisible and imposes no such barrier.
    internal override bool IsTopmostOverlay => true;

    /// <summary>Children are arranged on the sheet, which paints <c>SurfaceRaised</c>.</summary>
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Raised;

    public enum DrawerSide
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    // Inset of the sheet content (and the close button) from the sheet edges.
    private const int Pad = 16;
    private const int CloseHit = 28;
    private const int CloseGlyph = 13;

    // Reserved header / footer band heights when the Header / Footer slots are populated — the same
    // values ModalDialog reserves, so the two overlay families share one three-part anatomy metric.
    private const int HeaderH = 56;
    private const int FooterH = 60;

    // Grab-handle pill: 36x4 with a half-height radius (modals.md §Sheet Anatomy).
    private const int GrabberW = 36;
    private const int GrabberH = 4;

    // Gap between the close button and the content below it. The content is pushed
    // down by CloseHit + this gap when the close button is shown so the two never
    // overlap (a content child covering the button would also swallow its clicks).
    private static int CloseGap => Tokens.SpacingSm;

    public Drawer()
    {
        UsesBoxModel = true;
        Visible = false;
        Focusable = true;
        // MS-30: the × is a REAL control (tabbable, Enter/Space, §6 ring via the central pass) —
        // it dismisses regardless of Dismissible; an explicit affordance.
        _closeButton = new OverlayCloseButton(() => IsOpen = false) { GlyphSize = CloseGlyph };
        Add(_closeButton);
    }

    private readonly OverlayCloseButton _closeButton;
    internal OverlayCloseButton CloseButtonForTest => _closeButton;

    public DrawerSide Side { get; set; } = DrawerSide.Right;
    public int Extent { get; set; } = 360;
    public bool Dismissible { get; set; } = true;

    /// <summary>Show the close (×) button in the top-right of the sheet.</summary>
    public bool ShowCloseButton
    {
        get => _showCloseButton;
        set
        {
            if (_showCloseButton == value)
                return;
            _showCloseButton = value;
            // The × is a real child whose Visible flag syncs during layout (MS-30) — and the
            // header reserve above the content changes with it.
            PerformLayout();
            Invalidate();
        }
    }
    private bool _showCloseButton = true;

    /// <summary>
    /// Show the grab-handle pill at the top of the sheet and enable swipe-down-to-dismiss on it.
    /// Both the pill and the gesture are bottom-sheet idioms, so they stay inactive unless
    /// <see cref="Side"/> is <see cref="DrawerSide.Bottom"/>. Defaults to false here — a
    /// <see cref="Drawer"/> is byte-identical with the flag off — and to true on <see cref="Sheet"/>.
    /// The pill sits inside the existing content inset and reserves no space, so turning it on never
    /// moves the header, body, or footer.
    /// </summary>
    public bool ShowDragHandle
    {
        get => _showDragHandle;
        set
        {
            if (_showDragHandle == value)
                return;
            _showDragHandle = value;
            Invalidate();
        }
    }
    private bool _showDragHandle;

    private bool DragHandleActive => _showDragHandle && Side == DrawerSide.Bottom;

    /// <summary>Backdrop blur radius in DIPs applied behind the sheet, matching <see cref="ModalDialog"/>.
    /// Set 0 to disable (flat scrim only). Ramps with the open progress.</summary>
    public float BackdropBlur { get; set; } = 8f;

    // A populated Header reserves the full ModalDialog header band; otherwise the reserve is only the
    // close button's own strip (today's behavior), so a null-Header drawer stays byte-identical.
    private int HeaderReserve => Header is not null ? HeaderH : (ShowCloseButton ? CloseHit + CloseGap : 0);
    private int FooterReserve => Footer is not null ? FooterH : 0;

    private float? _openDurationMsOverride;
    private float? _closeDurationMsOverride;

    /// <summary>Default enter duration when no consumer override is set. <see cref="Sheet"/> overrides
    /// this to the larger §7 sheet tempo.</summary>
    protected virtual float DefaultOpenDurationMs => ThemeTokens.MotionExpressiveMs;

    /// <summary>Default exit duration when no consumer override is set — the §7 60% rule against
    /// <see cref="DefaultOpenDurationMs"/>.</summary>
    protected virtual float DefaultCloseDurationMs => ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor;

    /// <summary>Enter (slide-in) animation duration. Defaults live to <see cref="DefaultOpenDurationMs"/>
    /// until a consumer sets it explicitly, which then wins.</summary>
    public System.TimeSpan OpenDuration
    {
        get => System.TimeSpan.FromMilliseconds(_openDurationMsOverride ?? DefaultOpenDurationMs);
        set => _openDurationMsOverride = (float)value.TotalMilliseconds;
    }

    /// <summary>Exit (slide-out) animation duration. Defaults live to <see cref="DefaultCloseDurationMs"/>
    /// until a consumer sets it explicitly, which then wins.</summary>
    public System.TimeSpan CloseDuration
    {
        get => System.TimeSpan.FromMilliseconds(_closeDurationMsOverride ?? DefaultCloseDurationMs);
        set => _closeDurationMsOverride = (float)value.TotalMilliseconds;
    }

    internal void ResetOpenDurationForTest() => _openDurationMsOverride = null;

    internal void ResetCloseDurationForTest() => _closeDurationMsOverride = null;

    // ── Enter/leave animation (scrim fade + sheet slide from the edge) ──
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private float _animTarget = 1f;
    private bool _animRegistered;

    // A grab-handle drag drives _animProgress directly instead of running its own engine, so the
    // scalar has two possible drivers. Two invariants keep them from fighting over it: OnFrameTick
    // yields entirely while _dragging, and the ease collapses to the identity here — direct
    // manipulation is linear, so the sheet follows the pointer 1:1 with no curve between them.
    //
    // The identity mapping has to outlive the drag itself, all the way through the tween that
    // finishes it (see _linearProgress): switching mappings mid-flight re-reads the SAME unchanged
    // scalar through a front-loaded curve, which teleports the sheet by most of its travel. The one
    // safe place to switch back is a settled endpoint — Ease agrees with the identity at both
    // (Entrance(1) == 1, and the exit curve's complement is 0 at 0, both exactly).
    private float Eased => _linearProgress ? _animProgress : OverlayMotion.Ease(_animProgress, _animTarget > 0f);

    private bool _isOpen;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            if (value)
            {
                Visible = true;
                // Re-attach to the end of parent's children so we paint on
                // top and HitTestEngine (which walks reverse z-order) routes
                // input to us before anything underneath. Use Detach, NOT Remove:
                // Remove disposes the whole subtree (nulling every descendant's Parent,
                // which breaks wheel-routing walk-up); Detach just unlinks for re-parenting.
                if (Parent is ContainerControl cc)
                {
                    cc.Detach(this);
                    cc.Add(this);
                }
                IsHitTestTransparent = false;
                // Traps Tab/Shift+Tab inside this subtree, captures the pre-open focus to
                // restore on close, and moves focus onto the sheet (or its first focusable
                // child) so Escape-to-dismiss routes to OnKeyDown.
                _scopeRouter = OwnerWindow?.InputRouter;
                _scopeRouter?.PushFocusScope(this);
                _animTarget = 1f;
                if (OwnerWindow?.FrameScheduler is not null)
                    StartAnim();
                else
                    SettleAnim(1f);
            }
            else
            {
                // Covers Esc, the scrim click, the close ×, and any programmatic close — every one
                // of them can arrive with a grab-handle drag still in progress.
                EndDrag();
                IsHitTestTransparent = true;
                _animTarget = 0f;
                if (Visible && OwnerWindow?.FrameScheduler is not null)
                    StartAnim(); // slide + scrim-fade out, then hide on completion
                else
                {
                    SettleAnim(0f);
                    Visible = false;
                    PopScope();
                }
            }
            Invalidate();
        }
    }

    // ── Animation driver (main-window FrameScheduler) ──

    private void StartAnim()
    {
        if (OwnerWindow?.FrameScheduler is { } fs && !_animRegistered)
        {
            fs.RegisterContinuous(this);
            _animRegistered = true;
        }
    }

    private void StopAnim()
    {
        if (_animRegistered)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            _animRegistered = false;
        }
    }

    // _isOpen gates the whole test: both fields rest at progress 0 / target 1 from construction,
    // so without it a dialog that has never been opened would claim to be mid-enter.
    bool IOverlayHost.IsEnterInProgress => _isOpen && _animTarget > 0f && _animProgress < 1f;

    internal void SetAnimProgressForTests(float progress) => _animProgress = progress;

    internal void SetAnimTargetForTests(float target) => _animTarget = target;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        // The pointer owns _animProgress for the duration of a grab-handle drag; advancing it toward
        // _animTarget here would haul the sheet away from the user's finger.
        if (_dragging)
            return;

        var duration = _animTarget > 0f ? OpenDuration : CloseDuration;
        float step = deltaMs / System.MathF.Max((float)duration.TotalMilliseconds, 1f);
        if (_animProgress < _animTarget)
            _animProgress = System.Math.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = System.Math.Max(_animTarget, _animProgress - step);

        if (_animProgress == _animTarget)
        {
            SettleAnim(_animTarget);
            StopAnim();
            if (_animTarget <= 0f)
            {
                Visible = false;
                PopScope();
            }
        }
    }

    // ── IVisualEffect — slides the Content child in from the anchored edge (web
    // sheet/drawer motion), in step with the sheet chrome in OnPaintContent. The
    // sheet stays fully opaque; only the scrim fades (in OnPaintContent).
    // Dialog deliberately fades its whole node (single-unit feel for a zooming card);
    // Drawer must not — a translucent moving sheet reads as the page ghosting through it. ──
    float IVisualEffect.EffectOpacity => 1f;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress >= 0.999f)
            return;
        var (dx, dy) = SheetSlide();
        ctx.Translate(dx, dy);
    }

    bool IVisualEffect.ClipToBounds => _animProgress < 0.999f;

    // Offset the sheet by its full extent toward the anchored edge at progress 0,
    // easing to zero — the node clip (ClipToBounds while animating, plus the matching
    // SetClip in OnPaintContent) hides the off-screen portion so a sliding sheet
    // never paints over the title bar or outside the drawer's bounds.
    private (float dx, float dy) SheetSlide()
    {
        float off = (1f - Eased) * Extent;
        return Side switch
        {
            DrawerSide.Right => (off, 0f),
            DrawerSide.Left => (-off, 0f),
            DrawerSide.Top => (0f, -off),
            DrawerSide.Bottom => (0f, off),
            _ => (off, 0f),
        };
    }

    // ── Swipe-down-to-dismiss on the grab handle ──

    private bool _dragging;
    private int _dragStartY;
    private float _dragStartProgress;

    // Whether the pointer is over the grab-handle band without (yet) pressing it — the hover step of
    // the modals.md rest/hover/dragging ramp. Recomputed on every move rather than latched from
    // OnMouseEnter/Leave: the band is a sub-region of this control's own bounds, painted geometry
    // rather than a child control, so no hit-target change (and so no OnMouseEnter/Leave) fires when
    // the pointer drifts from the band into the rest of the sheet — only OnMouseMove sees that.
    private bool _handleHovered;

    // Held from the moment a drag takes the scalar until the tween that finishes the gesture lands
    // exactly on its target — see Eased for why it cannot be dropped at the release instead.
    private bool _linearProgress;

    // The router the drag captured through, held for the whole gesture rather than re-resolved on
    // release: ContainerControl.DisposeTree nulls OwnerWindow and Parent BEFORE OnDisposing runs, so
    // a dispose-time re-resolve would find no router and silently leak the capture — which routes
    // every later mouse message to a dead sheet and leaves the window unclickable.
    private Core.InputRouter? _dragCapture;

    /// <summary>modals.md §Sheet Motion — releasing with less than this fraction of the sheet still
    /// on screen dismisses; anything above springs back to fully open.</summary>
    private const float DismissProgressThreshold = 0.6f;

    private void BeginDrag(int y)
    {
        // Anchor on the DISPLAYED position, not the raw scalar: grabbing the handle part-way through
        // the open slide would otherwise snap the sheet from its eased position to the linear one the
        // instant the pointer lands, since the ease switches off for the drag.
        _dragStartProgress = Eased;
        _linearProgress = true;
        _dragging = true;
        _dragStartY = y;
        // Without capture the router re-hit-tests every move and stops delivering them the moment
        // the pointer leaves the handle band — a few pixels in.
        _dragCapture = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        _dragCapture?.Capture(this);
    }

    /// <summary>Idempotent end-of-gesture: the single point that hands the mouse capture back,
    /// reached from the release, from the <see cref="IsOpen"/> close branch (Esc, scrim, close ×,
    /// programmatic), and from disposal.</summary>
    private void EndDrag()
    {
        if (!_dragging)
            return;
        _dragging = false;
        // Only release a capture this drawer still owns — a handler that opened its own
        // capture-holding popup mid-drag must keep it.
        if (_dragCapture is { } router && router.IsCapturedBy(this))
            router.ReleaseCapture();
        _dragCapture = null;
    }

    /// <summary>Put progress exactly on its target and hand the scalar back to the eased mapping.
    /// The linear and eased mappings agree only at the two endpoints, so a settled target is the one
    /// place the switch is invisible (see <see cref="Eased"/>).</summary>
    private void SettleAnim(float progress)
    {
        _animProgress = progress;
        _linearProgress = false;
    }

    // Held, not re-resolved on close: ContainerControl.DisposeTree nulls OwnerWindow before
    // OnDisposing, and a scope left behind keeps Window.HasModalOverlay true for good.
    private Core.InputRouter? _scopeRouter;

    private void PopScope()
    {
        _scopeRouter?.PopFocusScope(this);
        _scopeRouter = null;
    }

    protected override void OnDisposing()
    {
        EndDrag();
        StopAnim();
        PopScope();
        base.OnDisposing();
    }

    private Control? _content;
    private ScrollViewer? _bodyScroll;
    private bool _scrollBody;

    /// <summary>
    /// Sheet body. When <see cref="ScrollBody"/> is true this is auto-wrapped in an internal
    /// <see cref="ScrollViewer"/> filling the body rect — the getter always returns this same
    /// consumer instance regardless of the flag; the wrapper is an internal implementation detail,
    /// never observable through this property.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            // Clear the field before removing: the removal below triggers PerformLayout, which
            // must not measure/arrange the outgoing (disposed) control as the current sheet body.
            if (_content is { } oldContent)
            {
                _content = null;
                if (_scrollBody && _bodyScroll is not null)
                    // Wrapper-owned removal — disposes the consumer control, same as the direct
                    // Remove below (matches Content's existing ownership contract either way).
                    _bodyScroll.Remove(oldContent);
                else
                    Remove(oldContent);
            }
            _content = value;
            if (value is null)
                return;
            if (_scrollBody)
            {
                _bodyScroll ??= CreateBodyScroll();
                _bodyScroll.Add(value);
            }
            else
                Add(value);
        }
    }

    /// <summary>
    /// When true, <see cref="Content"/> is auto-wrapped in an internal scrollable viewport that
    /// fills the body rect, so a body taller than the sheet scrolls instead of overflowing. The
    /// <see cref="Content"/> getter always returns the consumer's own control regardless of this
    /// flag — the wrapper is never observable through it. Toggling at runtime re-parents the
    /// existing <see cref="Content"/> between the wrapper and the sheet directly (no dispose, no
    /// identity change) — construction-time is the primary supported flow, but a later flip is
    /// handled correctly rather than corrupting state. Default false keeps the sheet exactly as
    /// before: <see cref="Content"/> fills the body rect directly, no wrapper, no scrolling.
    /// </summary>
    public bool ScrollBody
    {
        get => _scrollBody;
        set
        {
            if (_scrollBody == value)
                return;
            _scrollBody = value;
            RewrapContent();
            PerformLayout();
            Invalidate();
        }
    }

    /// <summary>Test seam: the internal <see cref="ScrollBody"/> wrapper, or null when unused.</summary>
    internal ScrollViewer? BodyScrollForTest => _bodyScroll;

    private ScrollViewer CreateBodyScroll()
    {
        var scroll = new ScrollViewer();
        // Publish the field BEFORE Add: Add triggers a synchronous PerformLayout, which reads
        // _bodyScroll to pick the body rect. Left null there, the wrapper falls through to the
        // untracked-child branch and is arranged to the full drawer bounds instead.
        _bodyScroll = scroll;
        Add(scroll);
        return scroll;
    }

    // Moves the existing Content between a direct sheet child and the ScrollBody wrapper when the
    // flag flips after Content is already set. Detach/Add, never Remove, for the piece that must
    // survive the move — Remove disposes the whole subtree, and the consumer's control is not
    // being discarded here, only re-parented (mirrors the Detach/Add re-parent already used above
    // to keep an open drawer on top of its siblings).
    private void RewrapContent()
    {
        if (_content is not { } content)
        {
            // No content yet — nothing to move. An empty wrapper only lingers here when Content
            // was cleared while ScrollBody stayed true (see the Content setter above); tear it
            // down now that the flag itself just turned off.
            if (!_scrollBody && _bodyScroll is not null)
            {
                Remove(_bodyScroll);
                _bodyScroll = null;
            }
            return;
        }

        if (_scrollBody)
        {
            Detach(content); // was a direct child of the sheet
            _bodyScroll = CreateBodyScroll();
            _bodyScroll.Add(content);
        }
        else
        {
            var scroll = _bodyScroll!;
            scroll.Detach(content); // pull the consumer control out before the wrapper is disposed
            _bodyScroll = null;
            Remove(scroll); // the wrapper is control-owned
            Add(content);
        }
    }

    private Control? _header;

    /// <summary>
    /// Optional header slot pinned to the top of the sheet, reserved at the same band height
    /// <see cref="ModalDialog"/> uses and separated from the body by a hairline below it. Null (the
    /// default) keeps the single-<see cref="Content"/> sheet exactly as before — the header band and
    /// its hairline are reserved and painted only when a header is set. The close button, when shown,
    /// stays at the sheet's top-right and a populated header is inset to clear it.
    /// </summary>
    public Control? Header
    {
        get => _header;
        set
        {
            // Clear the field before Remove: Remove triggers PerformLayout, which must not
            // measure/arrange the outgoing (disposed) control as the current header.
            if (_header is { } oldHeader)
            {
                _header = null;
                Remove(oldHeader);
            }
            _header = value;
            if (value is not null)
                Add(value);
        }
    }

    private Control? _footer;

    /// <summary>
    /// Optional footer slot pinned to the bottom of the sheet, reserved at the same band height
    /// <see cref="ModalDialog"/> uses and separated from the body by a hairline above it. Null (the
    /// default) keeps the single-<see cref="Content"/> sheet exactly as before — the footer band and
    /// its hairline are reserved and painted only when a footer is set. Use it for a pinned
    /// commit / cancel action row.
    /// </summary>
    public Control? Footer
    {
        get => _footer;
        set
        {
            if (_footer is { } oldFooter)
            {
                _footer = null;
                Remove(oldFooter);
            }
            _footer = value;
            if (value is not null)
                Add(value);
        }
    }

    // The translucent backdrop is painted (and faded) in OnPaintContent so it can
    // ramp with the open progress, rather than as a static box-model background.
    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Backdrop matches Dialog: a blur of the UI behind the sheet plus a dimming
        // scrim. Both the blur strength and the scrim alpha ramp with the open
        // progress — the drawer never fades its node (only the overlay), so unlike
        // Dialog the ramp lives here rather than in a node-level Opacity.
        var backdrop = ThemeTokens.ScrimModalBackdrop;
        var scrim = backdrop.WithAlpha((byte)(backdrop.A * Eased));
        if (BackdropBlur > 0)
            ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, Graphics.CornerRadius.Zero, BackdropBlur * Eased, scrim);
        else
            ctx.FillRectangle(0, 0, Width, Height, scrim);

        // Same rect source as PerformLayout/OnMouseDown — chrome, content, and hit
        // targets must agree on the sheet rect.
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));

        // Slide the sheet chrome in step with the Content child (IVisualEffect).
        bool animating = _animProgress < 0.999f;
        uint st = 0;
        if (animating)
        {
            st = ctx.SaveState();
            ctx.SetClip(0, 0, Width, Height);
            var (dx, dy) = SheetSlide();
            ctx.Translate(dx, dy);
        }

        ctx.FillRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.SurfaceRaised);
        // Edge stroke
        ctx.DrawRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.Border, 1f);

        if (DragHandleActive)
        {
            var grabber = GrabberRect(sheet);
            var grabberFill =
                _dragging ? Tokens.Foreground
                : _handleHovered ? Tokens.ForegroundMuted
                : Tokens.ForegroundSubtle;
            ctx.FillRoundedRect(grabber.X, grabber.Y, grabber.Width, grabber.Height, GrabberH / 2f, grabberFill);
        }

        // Header / footer hairlines — inset 1px so they sit inside the sheet border. Painted inside
        // the same slide transform as the chrome, so all three parts ride the slide in lockstep. The
        // +0.5 centers the 1px stroke on a single pixel row (mirrors ModalDialog).
        if (Header is not null)
            ctx.DrawLine(sheet.X + 1, sheet.Y + HeaderH + 0.5f, sheet.Right - 1, sheet.Y + HeaderH + 0.5f, Tokens.Border, 1f);
        if (Footer is not null)
            ctx.DrawLine(
                sheet.X + 1,
                sheet.Bottom - FooterH + 0.5f,
                sheet.Right - 1,
                sheet.Bottom - FooterH + 0.5f,
                Tokens.Border,
                1f
            );

        if (animating)
            ctx.RestoreState(st);
    }

    // Mirrors ModalDialog.CloseRect(card): once a Header is populated, the × sits vertically
    // centred in the HeaderH band beside the title. With no Header there is no band to centre in —
    // the × keeps its original Pad-inset top-right position (the pre-T-6.13, no-header strip).
    private Rectangle CloseRect(Rectangle sheet) =>
        new(
            sheet.Right - Pad - CloseHit,
            Header is not null ? sheet.Y + (HeaderH - CloseHit) / 2 : sheet.Y + Pad,
            CloseHit,
            CloseHit
        );

    /// <summary>The one geometry source for the grab handle — the painted pill. Both
    /// <see cref="OnPaintContent"/> and <see cref="GrabberBand"/> derive from it, so the visible
    /// affordance can never drift from what actually accepts the gesture.</summary>
    private static Rectangle GrabberRect(Rectangle sheet) =>
        new(sheet.X + (sheet.Width - GrabberW) / 2, sheet.Y + Tokens.SpacingSm, GrabberW, GrabberH);

    // A 4px-tall pill is far too small to grab, so the whole handle row drags (modals.md: "Don't
    // treat the handle row as dead space"): full sheet width, from the top edge down past the pill.
    // Floored at Pad — every content band starts at Pad, so the band contains the pill without ever
    // reaching into the header, body, or footer.
    private static Rectangle GrabberBand(Rectangle sheet)
    {
        var grabber = GrabberRect(sheet);
        return new Rectangle(sheet.X, sheet.Y, sheet.Width, System.Math.Max(grabber.Bottom - sheet.Y, Pad));
    }

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    // Guards the close-button reorder below: Add() triggers a recursive PerformLayout mid-pass;
    // it must be a no-op (mirrors ModalDialog).
    private bool _reorderingCloseButton;

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0 || _reorderingCloseButton)
            return;
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
        int headerReserve = HeaderReserve;
        int footerReserve = FooterReserve;

        if (Header is not null)
        {
            Header.IsVisualNode = true;
            // Pull the header's right edge in to clear the close button when it is shown.
            int closeInset = ShowCloseButton ? CloseHit + CloseGap : 0;
            Header.ArrangeOverride(
                new Rectangle(
                    sheet.X + Pad,
                    sheet.Y + Pad,
                    System.Math.Max(sheet.Width - Pad * 2 - closeInset, 0),
                    HeaderH - Pad * 2
                )
            );
        }

        if (_scrollBody)
        {
            // The wrapper is a fill-type control (ScrollViewer) — it always claims the full body
            // rect; Content's own explicit sizing, if any, is honored INSIDE it by the wrapper's
            // own measure/arrange pass rather than here.
            if (_bodyScroll is not null)
            {
                _bodyScroll.IsVisualNode = true;
                // ScrollViewer.PerformLayout does not itself propagate IsVisualNode down to its
                // children — set here for the same reason Content.IsVisualNode is set below: a
                // tree built before the sheet becomes a visual node needs this set explicitly
                // rather than relying on Add()'s attach-time propagation.
                if (Content is not null)
                    Content.IsVisualNode = true;
                int cw = sheet.Width - Pad * 2;
                int ch = sheet.Height - Pad * 2 - headerReserve - footerReserve;
                _bodyScroll.ArrangeOverride(new Rectangle(sheet.X + Pad, sheet.Y + Pad + headerReserve, cw, ch));
            }
        }
        else if (Content is not null)
        {
            Content.IsVisualNode = true;
            int cw = Content.HasExplicitWidth ? Content.Width : sheet.Width - Pad * 2;
            int ch = Content.HasExplicitHeight ? Content.Height : sheet.Height - Pad * 2 - headerReserve - footerReserve;
            Content.ArrangeOverride(new Rectangle(sheet.X + Pad, sheet.Y + Pad + headerReserve, cw, ch));
        }

        if (Footer is not null)
        {
            Footer.IsVisualNode = true;
            Footer.ArrangeOverride(
                new Rectangle(sheet.X + Pad, sheet.Bottom - FooterH + 12, sheet.Width - Pad * 2, FooterH - 24)
            );
        }

        // Keep the × the LAST child so Tab lands on the content first and the glyph paints above
        // the sheet chrome. Detach, not Remove — Remove disposes the subtree.
        if (Children.Count > 0 && Children[^1] != _closeButton)
        {
            _reorderingCloseButton = true;
            Detach(_closeButton);
            Add(_closeButton);
            _reorderingCloseButton = false;
        }
        _closeButton.Visible = ShowCloseButton;
        _closeButton.IsVisualNode = true;
        _closeButton.ArrangeOverride(CloseRect(sheet));

        // A child added outside Content / Header / Footer keeps the base fill behaviour so it is not
        // silently abandoned.
        foreach (var child in Children)
        {
            if (child == Content || child == _header || child == _footer || child == _closeButton || child == _bodyScroll)
                continue;
            ArrangeFill(child, new Rectangle(0, 0, Width, Height));
        }
    }

    private Rectangle SheetRect(Rectangle bounds) =>
        Side switch
        {
            DrawerSide.Right => new Rectangle(bounds.Width - Extent, 0, Extent, bounds.Height),
            DrawerSide.Left => new Rectangle(0, 0, Extent, bounds.Height),
            DrawerSide.Top => new Rectangle(0, 0, bounds.Width, Extent),
            DrawerSide.Bottom => new Rectangle(0, bounds.Height - Extent, bounds.Width, Extent),
            _ => new Rectangle(bounds.Width - Extent, 0, Extent, bounds.Height),
        };

    /// <summary>The sheet rect as currently PAINTED, including the mid-animation slide offset — the
    /// coordinate space the scrim-click boundary check, the drag hit test, and the handle-hover test
    /// all compare pointer positions against, so none of them can drift from what the user sees.</summary>
    private Rectangle DisplayedSheetRect()
    {
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
        var (dx, dy) = SheetSlide();
        return new Rectangle(sheet.X + (int)dx, sheet.Y + (int)dy, sheet.Width, sheet.Height);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        // The close × is a real child control now (MS-30) — its own hit-testing, hover, cursor,
        // and OnClick handle dismissal; only the scrim click stays here.
        var sheet = DisplayedSheetRect();

        // Swipe-down-to-dismiss is a dismissal path, so — like Esc and the scrim click — it obeys
        // Dismissible. The pill still paints when it doesn't: it is the sheet's visual signature.
        if (!Dismissible)
            return;

        if (DragHandleActive && Contains(GrabberBand(sheet), x, y))
        {
            BeginDrag(y);
            return;
        }

        if (x < sheet.X || x >= sheet.X + sheet.Width || y < sheet.Y || y >= sheet.Y + sheet.Height)
            IsOpen = false;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        // Hover feedback for the grab handle — checked on every move, not latched from an
        // enter/leave pair, since leaving the band for the rest of the sheet is not a hit-target
        // change (see _handleHovered). Ahead of the dragging early-return below: hover still matters
        // while a drag is not yet (or no longer) in progress, which is most of the time this fires.
        if (DragHandleActive)
        {
            bool overBand = Contains(GrabberBand(DisplayedSheetRect()), x, y);
            if (overBand != _handleHovered)
            {
                _handleHovered = overBand;
                Cursor = overBand ? CursorType.Hand : CursorType.Arrow;
                Invalidate();
            }
        }

        if (!_dragging)
            return;
        // Something else took the mouse (a popup grabbing capture mid-gesture), so the matching
        // mouse-up will never reach us and the tick would stay suspended at the dragged offset
        // forever. Resolve it as an INCOMPLETE drag — spring back, never dismiss: the user never
        // committed the gesture, and a steal must not decide for them. IsCapturedBy only changes
        // through Capture/ReleaseCapture, so it cannot read false transiently mid-drag, and a null
        // router (an unparented drawer) is not a steal.
        if (_dragCapture?.IsCapturedBy(this) == false)
        {
            EndDrag();
            SpringBack();
            return;
        }
        // Downward pointer travel maps straight onto shown-ness (Eased is the identity mid-drag, so
        // the sheet moves exactly as far as the pointer); upward is clamped so it never rides above
        // the docked edge.
        float travel = (y - _dragStartY) / (float)System.Math.Max(Extent, 1);
        _animProgress = System.Math.Clamp(_dragStartProgress - travel, 0f, 1f);
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_dragging)
            return;
        // Ends the gesture BEFORE either outcome below, so the frame tick owns the scalar again for
        // whichever tween runs next.
        EndDrag();
        if (_animProgress < DismissProgressThreshold)
            IsOpen = false;
        else
            SpringBack();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        // The pointer leaving the window entirely never runs an OnMouseMove at all, so it needs its
        // own clear path here — otherwise a handle last seen hovered stays stuck in its hover fill
        // and hand cursor once the cursor exits the sheet.
        if (!_handleHovered)
            return;
        _handleHovered = false;
        Cursor = CursorType.Arrow;
        Invalidate();
    }

    /// <summary>Return the sheet to fully open, tweening the remaining travel where a scheduler is
    /// available. The scalar stays linear across the whole return (see <see cref="Eased"/>).</summary>
    private void SpringBack()
    {
        _animTarget = 1f;
        if (OwnerWindow?.FrameScheduler is not null)
            StartAnim();
        else
            SettleAnim(1f);
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && Dismissible) // VK_ESCAPE
        {
            IsOpen = false;
            return true;
        }
        return false;
    }
}

/// <summary>
/// <see cref="Drawer"/> variant that anchors to the bottom edge by
/// default — equivalent of the web template's <c>&lt;Sheet&gt;</c>
/// modal-sheet pattern.
/// </summary>
public class Sheet : Drawer
{
    public Sheet()
    {
        Side = DrawerSide.Bottom;
        Extent = 480;
        ShowDragHandle = true;
    }

    /// <summary>Sheets use the §7 large/page-transition tempo, not Drawer's dialog tempo.</summary>
    protected override float DefaultOpenDurationMs => ThemeTokens.MotionLargeMs;

    protected override float DefaultCloseDurationMs => ThemeTokens.MotionLargeMs * ThemeTokens.MotionExitFactor;
}
