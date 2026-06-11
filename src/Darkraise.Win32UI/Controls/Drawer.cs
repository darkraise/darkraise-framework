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
    }

    public DrawerSide Side { get; set; } = DrawerSide.Right;
    public int Extent { get; set; } = 360;
    public bool Dismissible { get; set; } = true;

    // ── Enter/leave animation (backdrop fade + sheet slide from the edge) ──
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private float _animTarget = 1f;
    private bool _animRegistered;
    private float Eased => OverlayMotion.EaseOut(_animProgress);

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
                _animTarget = 1f;
                if (OwnerWindow?.FrameScheduler is not null)
                {
                    Opacity = Eased;
                    StartAnim();
                }
                else
                {
                    _animProgress = 1f;
                    Opacity = 1f;
                }
            }
            else
            {
                _animTarget = 0f;
                if (Visible && OwnerWindow?.FrameScheduler is not null)
                    StartAnim(); // scale + fade out, then hide on completion
                else
                {
                    _animProgress = 0f;
                    Opacity = 1f;
                    Visible = false;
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

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float step = deltaMs / OverlayMotion.DefaultDurationMs;
        if (_animProgress < _animTarget)
            _animProgress = System.Math.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = System.Math.Max(_animTarget, _animProgress - step);

        // Fade the whole drawer (backdrop + sheet) as one node-level layer.
        Opacity = Eased;

        if (_animProgress == _animTarget)
        {
            StopAnim();
            if (_animTarget <= 0f)
                Visible = false;
        }
    }

    // ── IVisualEffect — slides the Content child in from the anchored edge (web
    // sheet/drawer motion), in step with the sheet chrome in OnPaintContent. The
    // backdrop + sheet fade together via the node-level Opacity. ──
    float IVisualEffect.EffectOpacity => 1f;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress >= 0.999f)
            return;
        var (dx, dy) = SheetSlide();
        ctx.Translate(dx, dy);
    }

    bool IVisualEffect.ClipToBounds => false;

    // Offset the sheet by its full extent toward the anchored edge at progress 0,
    // easing to zero — the window edge clips the off-screen portion.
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
        // Backdrop scrim at full strength; the node-level Opacity fades it in step
        // with the sheet so the whole drawer animates as one.
        ctx.FillRectangle(0, 0, Width, Height, new Color(0, 0, 0, 96));

        var sheet = SheetRect(contentArea);

        // Slide the sheet chrome in step with the Content child (IVisualEffect).
        bool animating = _animProgress < 0.999f;
        uint st = 0;
        if (animating)
        {
            st = ctx.SaveState();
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
        if (x < sheet.X || x >= sheet.X + sheet.Width || y < sheet.Y || y >= sheet.Y + sheet.Height)
            IsOpen = false;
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
