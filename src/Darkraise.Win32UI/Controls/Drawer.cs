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
public class Drawer : ContainerControl, IFrameTickable, IVisualEffect
{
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

    // Gap between the close button and the content below it. The content is pushed
    // down by CloseHit + this gap when the close button is shown so the two never
    // overlap (a content child covering the button would also swallow its clicks).
    private int CloseGap => Tokens.SpacingSm;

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

    /// <summary>Backdrop blur radius in DIPs applied behind the sheet, matching <see cref="ModalDialog"/>.
    /// Set 0 to disable (flat scrim only). Ramps with the open progress.</summary>
    public float BackdropBlur { get; set; } = 8f;

    private int HeaderReserve => ShowCloseButton ? CloseHit + CloseGap : 0;

    private float? _openDurationMsOverride;
    private float? _closeDurationMsOverride;

    /// <summary>Default enter duration when no consumer override is set. <see cref="Sheet"/> overrides
    /// this to the larger §7 sheet tempo.</summary>
    protected virtual float DefaultOpenDurationMs => Tokens.MotionExpressiveMs;

    /// <summary>Default exit duration when no consumer override is set — the §7 60% rule against
    /// <see cref="DefaultOpenDurationMs"/>.</summary>
    protected virtual float DefaultCloseDurationMs => Tokens.MotionExpressiveMs * Tokens.MotionExitFactor;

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
    private float Eased => OverlayMotion.Ease(_animProgress, _animTarget > 0f);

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
                OwnerWindow?.InputRouter?.PushFocusScope(this);
                _animTarget = 1f;
                if (OwnerWindow?.FrameScheduler is not null)
                    StartAnim();
                else
                    _animProgress = 1f;
            }
            else
            {
                IsHitTestTransparent = true;
                _animTarget = 0f;
                if (Visible && OwnerWindow?.FrameScheduler is not null)
                    StartAnim(); // slide + scrim-fade out, then hide on completion
                else
                {
                    _animProgress = 0f;
                    Visible = false;
                    OwnerWindow?.InputRouter?.PopFocusScope(this);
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

    internal void SetAnimProgressForTests(float progress) => _animProgress = progress;

    internal void SetAnimTargetForTests(float target) => _animTarget = target;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        var duration = _animTarget > 0f ? OpenDuration : CloseDuration;
        float step = deltaMs / System.MathF.Max((float)duration.TotalMilliseconds, 1f);
        if (_animProgress < _animTarget)
            _animProgress = System.Math.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = System.Math.Max(_animTarget, _animProgress - step);

        if (_animProgress == _animTarget)
        {
            StopAnim();
            if (_animTarget <= 0f)
            {
                Visible = false;
                OwnerWindow?.InputRouter?.PopFocusScope(this);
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

    protected override void OnDisposing()
    {
        StopAnim();
        base.OnDisposing();
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            // Clear the field before Remove: Remove triggers PerformLayout, which must
            // not measure/arrange the outgoing (disposed) control as the current sheet body.
            if (_content is { } oldContent)
            {
                _content = null;
                Remove(oldContent);
            }
            _content = value;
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
        var backdrop = Tokens.ScrimModalBackdrop;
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

        if (animating)
            ctx.RestoreState(st);
    }

    private Rectangle CloseRect(Rectangle sheet) => new(sheet.Right - Pad - CloseHit, sheet.Y + Pad, CloseHit, CloseHit);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    // Guards the close-button reorder below: Add() triggers a recursive PerformLayout mid-pass;
    // it must be a no-op (mirrors ModalDialog).
    private bool _reorderingCloseButton;

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0 || _reorderingCloseButton)
            return;
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
            int cw = Content.HasExplicitWidth ? Content.Width : sheet.Width - Pad * 2;
            int ch = Content.HasExplicitHeight ? Content.Height : sheet.Height - Pad * 2 - HeaderReserve;
            Content.ArrangeOverride(new Rectangle(sheet.X + Pad, sheet.Y + Pad + HeaderReserve, cw, ch));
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
        _closeButton.ArrangeOverride(CloseRect(SheetRect(new Rectangle(0, 0, Width, Height))));

        // A child added outside Content keeps the base fill behaviour so it is not
        // silently abandoned.
        foreach (var child in Children)
        {
            if (child == Content || child == _closeButton)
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

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        // The close × is a real child control now (MS-30) — its own hit-testing, hover, cursor,
        // and OnClick handle dismissal; only the scrim click stays here.
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
        // Mid-animation the sheet is drawn displaced by SheetSlide; hit-test against what the
        // user SEES, not the logical rect.
        var (dx, dy) = SheetSlide();

        if (!Dismissible)
            return;
        int sx = sheet.X + (int)dx,
            sy = sheet.Y + (int)dy;
        if (x < sx || x >= sx + sheet.Width || y < sy || y >= sy + sheet.Height)
            IsOpen = false;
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
    }

    /// <summary>Sheets use the §7 large/page-transition tempo, not Drawer's dialog tempo.</summary>
    protected override float DefaultOpenDurationMs => Tokens.MotionLargeMs;

    protected override float DefaultCloseDurationMs => Tokens.MotionLargeMs * Tokens.MotionExitFactor;
}
