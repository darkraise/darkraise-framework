namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Side-anchored sliding panel — mirrors the web template's
/// <c>&lt;Drawer&gt;</c>. Renders a panel anchored to an edge of the
/// parent (left / right / top / bottom) with a translucent backdrop
/// overlay behind. Often used for narrow form sheets or filter panels.
/// </summary>
public class Drawer : ContainerControl, IFrameTickable, IVisualEffect
{
    public enum DrawerSide
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    public Drawer()
    {
        UsesBoxModel = true;
        Visible = false;
        Focusable = true;
    }

    public DrawerSide Side { get; set; } = DrawerSide.Right;
    public int Extent { get; set; } = 360;
    public bool Dismissible { get; set; } = true;

    /// <summary>Enter (slide-in) animation duration.</summary>
    public System.TimeSpan OpenDuration { get; set; } = System.TimeSpan.FromMilliseconds(250);

    /// <summary>Exit (slide-out) animation duration — web overlays exit faster than they enter.</summary>
    public System.TimeSpan CloseDuration { get; set; } = System.TimeSpan.FromMilliseconds(200);

    // ── Enter/leave animation (scrim fade + sheet slide from the edge) ──
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private float _animTarget = 1f;
    private bool _animRegistered;
    private float Eased => OverlayMotion.EaseOut(_animProgress);

    private bool _isOpen;
    private Control? _restoreFocus;

    private void RestoreFocus()
    {
        var owner = OwnerWindow;
        var target = _restoreFocus;
        _restoreFocus = null;
        var focused = owner?.InputRouter?.FocusedControl;
        // Restore only when focus is still somewhere inside this overlay (the node
        // itself or a child like a footer button) — if the user moved focus to an
        // outside control, don't steal it back.
        if (owner is null || focused is null || !ContainsInTree(focused))
            return;
        owner.SetFocus(target is { Visible: true } && target.OwnerWindow == owner ? target : null);
    }

    private bool ContainsInTree(Control control)
    {
        for (Control? c = control; c is not null; c = c.Parent)
            if (c == this)
                return true;
        return false;
    }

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
                var prev = OwnerWindow?.InputRouter?.FocusedControl;
                if (prev != this)
                    _restoreFocus = prev; // keep the original target when reopening mid-close
                // Take keyboard focus so Escape-to-dismiss routes to OnKeyDown.
                OwnerWindow?.SetFocus(this);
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
                    RestoreFocus();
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
                RestoreFocus();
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
        // Scrim alpha ramps with the open progress; the sheet itself slides at full
        // opacity (web drawer parity — only the overlay fades).
        ctx.FillRectangle(0, 0, Width, Height, new Color(0, 0, 0, (byte)(96 * Eased)));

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

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
            int cw = Content.HasExplicitWidth ? Content.Width : sheet.Width - 32;
            int ch = Content.HasExplicitHeight ? Content.Height : sheet.Height - 32;
            Content.ArrangeOverride(new Rectangle(sheet.X + 16, sheet.Y + 16, cw, ch));
        }

        // A child added outside Content keeps the base fill behaviour so it is not
        // silently abandoned.
        foreach (var child in Children)
        {
            if (child == Content)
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
        if (!Dismissible || button != MouseButton.Left)
            return;
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
        // Mid-animation the sheet is drawn displaced by SheetSlide; dismiss on what
        // the user SEES as backdrop, not the logical (final) sheet rect.
        var (dx, dy) = SheetSlide();
        int sx = sheet.X + (int)dx,
            sy = sheet.Y + (int)dy;
        if (x < sx || x >= sx + sheet.Width || y < sy || y >= sy + sheet.Height)
            IsOpen = false;
    }

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && Dismissible)
            IsOpen = false; // VK_ESCAPE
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
}
