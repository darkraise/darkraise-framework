namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Wraps a single child and plays a finite enter/leave animation when
/// <see cref="Show"/> is toggled — fade, fly, slide, or scale. Mirrors the
/// common Svelte transition set. The effect (opacity + transform, with an
/// optional box clip for slide) is applied by the <see cref="VisualTreeRenderer"/>
/// via <see cref="IVisualEffect"/>; the child is hidden from layout/hit-testing
/// once a leave completes.
/// </summary>
public class Transition : ContainerControl, IFrameTickable, IVisualEffect
{
    public Transition()
    {
        UsesBoxModel = true;
    }

    // progress: 1 = fully shown/in, 0 = fully hidden/out. _target is the value
    // progress eases toward; the control animates only while they differ.
    private float _progress = 1f;
    private float _target = 1f;
    private bool _animating;

    public TransitionType Type { get; set; } = TransitionType.Fade;

    /// <summary>Travel direction for <see cref="TransitionType.Fly"/> / <see cref="TransitionType.Slide"/>.</summary>
    public TransitionDirection Direction { get; set; } = TransitionDirection.Up;

    private float? _durationMsOverride;

    /// <summary>
    /// Enter/leave duration. Defaults live to the §7 open tempo
    /// (<see cref="Theming.ThemeTokens.MotionOpenMs"/>, 180ms ease-out per media-motion.md) until a
    /// consumer sets it explicitly, which then wins.
    /// </summary>
    public TimeSpan Duration
    {
        get => TimeSpan.FromMilliseconds(_durationMsOverride ?? ThemeTokens.MotionOpenMs);
        set => _durationMsOverride = (float)value.TotalMilliseconds;
    }

    /// <summary>Offset distance in pixels for <see cref="TransitionType.Fly"/>.</summary>
    public float Distance { get; set; } = 24f;

    private bool _show = true;

    /// <summary>
    /// Toggling this plays the enter (true) or leave (false) animation. The child
    /// is made visible immediately on enter and hidden once a leave finishes.
    /// </summary>
    public bool Show
    {
        get => _show;
        set
        {
            if (_show == value)
                return;
            _show = value;
            _target = value ? 1f : 0f;

            // Not yet attached to a live render tree (no running FrameScheduler):
            // snap to the target state instead of animating, so a Transition
            // created with Show=false starts hidden rather than flashing in and
            // playing a spurious leave on first display.
            if (!IsVisualNode || OwnerWindow?.FrameScheduler is null)
            {
                _progress = _target;
                if (Child is { } snapped)
                    snapped.Visible = value;
                Invalidate();
                return;
            }

            if (value && Child is { } c)
                c.Visible = true;
            StartAnimation();
            Invalidate();
        }
    }

    public Control? Child
    {
        get => Children.Count > 0 ? Children[0] : null;
        set
        {
            while (Children.Count > 0)
                Remove(Children[0]);
            if (value is not null)
            {
                ConfigureChild(value);
                value.Visible = _show;
                Add(value);
            }
        }
    }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle { ClipChildren = false };

    // ── IVisualEffect (renderer-driven; see VisualTreeRenderer) ──

    float IVisualEffect.EffectOpacity
    {
        get
        {
            float e = Eased(_progress);
            // Slide is a pure clip+translate reveal; the others fade.
            return Type == TransitionType.Slide ? 1f : e;
        }
    }

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        float e = Eased(_progress);
        if (e >= 0.9999f)
            return; // fully settled — identity

        switch (Type)
        {
            case TransitionType.Fade:
                break; // opacity only

            case TransitionType.Scale:
            {
                // Pivot on the child's own centre in WORLD space (Translate/Scale
                // post-multiply, so a local pivot must be mapped through ctx first).
                float s = 0.85f + 0.15f * e;
                var (cx, cy) = ChildCentreWorld(ctx, w, h);
                ctx.Translate(-cx, -cy);
                ctx.Scale(s, s);
                ctx.Translate(cx, cy);
                break;
            }

            case TransitionType.Fly:
            {
                float off = (1f - e) * Distance;
                var (dx, dy) = DirectionOffset(off);
                ctx.Translate(dx, dy);
                break;
            }

            case TransitionType.Slide:
            {
                // Travel a full extent so the box clip fully hides the child at e=0.
                bool horizontal = Direction is TransitionDirection.Left or TransitionDirection.Right;
                float extent = horizontal ? (Child?.Width ?? w) : (Child?.Height ?? h);
                float off = (1f - e) * extent;
                var (dx, dy) = DirectionOffset(off);
                ctx.Translate(dx, dy);
                break;
            }
        }
    }

    bool IVisualEffect.ClipToBounds => Type == TransitionType.Slide && _animating;

    // Offset along the travel axis. The element ENTERS moving in Direction, so at
    // e=0 it sits one offset away on the opposite side and slides toward rest.
    private (float dx, float dy) DirectionOffset(float off) =>
        Direction switch
        {
            TransitionDirection.Up => (0f, off), // starts below, moves up
            TransitionDirection.Down => (0f, -off), // starts above, moves down
            TransitionDirection.Left => (off, 0f), // starts right, moves left
            TransitionDirection.Right => (-off, 0f), // starts left, moves right
            _ => (0f, off),
        };

    private (float cx, float cy) ChildCentreWorld(IDrawingContext ctx, float w, float h)
    {
        float lcx,
            lcy;
        if (Child is { } child && child.Width > 0 && child.Height > 0)
        {
            lcx = child.X + child.Width / 2f;
            lcy = child.Y + child.Height / 2f;
        }
        else
        {
            lcx = w / 2f;
            lcy = h / 2f;
        }
        return ctx.TransformPoint(lcx, lcy);
    }

    // Smoothstep — symmetric ease-in-out so enter and leave feel identical.
    private static float Eased(float p)
    {
        p = Math.Clamp(p, 0f, 1f);
        return p * p * (3f - 2f * p);
    }

    // ── IFrameTickable ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float durationMs = MotionSettings.Clamp((float)Duration.TotalMilliseconds);
        if (durationMs <= 0)
        {
            _progress = _target;
        }
        else
        {
            float step = deltaMs / durationMs;
            if (_progress < _target)
                _progress = MathF.Min(_target, _progress + step);
            else if (_progress > _target)
                _progress = MathF.Max(_target, _progress - step);
        }

        if (_progress == _target)
        {
            // Settled: hide the child after a completed leave so it leaves layout
            // and stops being hit-tested; then stop ticking.
            if (_target <= 0f && Child is { } c)
                c.Visible = false;
            StopAnimation();
        }
    }

    // ── Start/Stop ──

    private void StartAnimation()
    {
        _animating = true;
        if (IsVisualNode)
        {
            TickScheduler = OwnerWindow?.FrameScheduler;
            TickScheduler?.RegisterContinuous(this);
        }
    }

    private void StopAnimation()
    {
        _animating = false;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        EnsureChildTree();
        if (_progress != _target)
            StartAnimation();
    }

    protected override void OnHandleDestroyed()
    {
        StopAnimation();
        base.OnHandleDestroyed();
    }

    protected override void OnDisposing()
    {
        StopAnimation();
    }

    // ── Layout (hug the child at its measured size, like Animate) ──

    public override Size MeasureOverride(Size available)
    {
        if (Child is null)
            return base.MeasureOverride(available);
        var childSize = Child.Measure(
            new Size(Math.Max(available.Width - Padding.Horizontal, 0), Math.Max(available.Height - Padding.Vertical, 0))
        );
        return new Size(
            HasExplicitWidth ? AuthoredWidth : childSize.Width + Padding.Horizontal,
            HasExplicitHeight ? AuthoredHeight : childSize.Height + Padding.Vertical
        );
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        EnsureChildTree();
        if (IsVisualNode && _progress != _target && OwnerWindow?.FrameScheduler is not null)
            StartAnimation();
    }

    public override void PerformLayout()
    {
        if (Child is not { } child)
            return;
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
        }
        else if (Handle == IntPtr.Zero)
        {
            return;
        }

        var desired = child.Measure(new Size(Math.Max(Width - Padding.Horizontal, 0), Math.Max(Height - Padding.Vertical, 0)));
        child.ArrangeOverride(new Rectangle(Padding.Left, Padding.Top, desired.Width, desired.Height));
    }

    private void EnsureChildTree()
    {
        if (Child is not null)
            ConfigureChild(Child);
    }

    private void ConfigureChild(Control child)
    {
        child.IsVisualNode = true;
        child.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
        if (child is ContainerControl cc)
            ContainerControl.PropagateVisualMode(cc);
    }
}
