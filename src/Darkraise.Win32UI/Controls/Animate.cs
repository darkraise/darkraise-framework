namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Wraps a single child control and applies CSS-style animation.
/// In retained mode, the renderer applies transforms via <see cref="ApplyAnimationTransform"/>.
/// In HWND (legacy) mode, the child subtree is rendered manually in <see cref="OnPaint"/>
/// so visual animation still works for decorative content. Interactive wrapped controls
/// should use retained mode.
/// </summary>
public class Animate : ContainerControl, IFrameTickable, IVisualEffect
{
    public Animate()
    {
        UsesBoxModel = true;
    }

    private const int AnimTimerId = 0x4441; // 'DA'
    private const float PulseMid = 0.65f;
    private const float PulseAmplitude = 0.35f;
    private float _progress; // 0.0 → 1.0, cycles continuously
    private bool _timerRunning;

    public AnimationType Type { get; set; } = AnimationType.Spin;

    private TimeSpan? _duration;

    /// <summary>
    /// Cycle duration. Defaults to the active preset's media-motion.md cycle (Spin/Ping/Bounce
    /// 1000ms, Pulse 2000ms) — derived live from <see cref="Type"/>, so Type/Duration assignment
    /// order never matters. Setting an explicit value overrides the preset default.
    /// </summary>
    public TimeSpan Duration
    {
        get => _duration ?? DefaultCycleFor(Type);
        set => _duration = value;
    }

    private static TimeSpan DefaultCycleFor(AnimationType type) =>
        type == AnimationType.Pulse ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(1);

    // Spin keeps running under reduced motion (it reads as a busy indicator, not decoration); every
    // other preset freezes at rest — see media-motion.md's reduced-motion preset rows.
    private bool AnimationRuns => _isActive && (MotionSettings.AnimationsEnabled || Type == AnimationType.Spin);

    internal float ProgressForTest => _progress;

    internal void SetProgressForTest(float value) => _progress = value;

    private bool _isActive = true;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;
            _isActive = value;
            if (value)
                StartAnimation();
            else
                StopAnimation();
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
                ConfigureAnimatedChild(value);
                Add(value);
            }
        }
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        EnsureAnimatedChildTree();
        if (_isActive)
            StartAnimation();
    }

    protected override void OnHandleDestroyed()
    {
        StopAnimation();
        base.OnHandleDestroyed();
    }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle { ClipChildren = false };

    // Paint-time re-arm: a preset that never registered (reduced motion was already on when it first
    // arranged) or unregistered mid-flight picks its animation back up once animations are re-enabled
    // and a paint pass reaches it (the WM_SETTINGCHANGE handler's window invalidate).
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (_isActive)
            StartAnimation();
    }

    internal void PaintContentForTest(IDrawingContext ctx) => OnPaintContent(ctx, default);

    // ── Animation transforms (retained mode — called by VisualTreeRenderer) ──

    /// <summary>
    /// Apply the current animation transform to the drawing context.
    /// Called by the renderer BEFORE painting children.
    /// </summary>
    internal void ApplyAnimationTransform(IDrawingContext ctx, float w, float h)
    {
        if (!AnimationRuns)
            return;
        ApplyTransform(ctx, w, h);
    }

    /// <summary>Apply opacity/scale effects AFTER children are painted.</summary>
    internal static void ApplyAnimationPostEffects(IDrawingContext ctx, float w, float h)
    {
        // No post-effects — Pulse and Ping now use transforms (opacity/scale), not overlays
    }

    private void ApplyTransform(IDrawingContext ctx, float w, float h)
    {
        // Pivot on the child's own centre, not the wrapper's: a vertical stack
        // stretches the wrapper to full row width while the child stays small at
        // the origin, so w/2 is nowhere near the child.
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

        // Translate/Rotate/Scale post-multiply, so the ops compose in WORLD
        // space — a pivot expressed in this control's local coordinates must be
        // mapped through the current transform first. In the old HWND path the
        // context was identity (local == world), which masked this; in retained
        // mode the ancestor translation is non-trivial and the local pivot would
        // fling the element off-screen. Order is -P, op, +P about the world pivot.
        var (cx, cy) = ctx.TransformPoint(lcx, lcy);
        switch (Type)
        {
            case AnimationType.Spin:
            {
                float angle = _progress * 360f;
                ctx.Translate(-cx, -cy);
                ctx.Rotate(angle);
                ctx.Translate(cx, cy);
                break;
            }

            case AnimationType.Bounce:
                ctx.Translate(0, MathF.Sin(_progress * MathF.PI * 2) * -6f);
                break;

            case AnimationType.Ping:
            {
                float pingScale = 1f + _progress;
                ctx.Translate(-cx, -cy);
                ctx.Scale(pingScale, pingScale);
                ctx.Translate(cx, cy);
                break;
            }
        }
    }

    /// <summary>True if the animation needs children rendered twice (base + animated overlay).</summary>
    internal bool NeedsDualRender => AnimationRuns && Type == AnimationType.Ping;

    // ── IVisualEffect (renderer-driven opacity/transform; see VisualTreeRenderer) ──
    float IVisualEffect.EffectOpacity => GetAnimationOpacity();

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h) => ApplyAnimationTransform(ctx, w, h);

    bool IVisualEffect.ClipToBounds => false;

    /// <summary>Compute the current opacity for Pulse and Ping animations.</summary>
    internal float GetAnimationOpacity()
    {
        if (!_isActive)
            return 1f;
        if (!AnimationRuns)
            // Reduced motion at rest: Pulse holds a static 70% dim; Ping/Bounce paint the child fully opaque.
            return Type == AnimationType.Pulse ? 0.7f : 1f;
        return Type switch
        {
            // WPF reference: opacity 1→0.3→1 (ease-in-out cosine wave), range [0.30, 1.00]
            AnimationType.Pulse => PulseMid + PulseAmplitude * MathF.Cos(_progress * MathF.PI * 2),
            // WPF reference: opacity 0.75→0 (ease-out)
            AnimationType.Ping => 0.75f * (1f - _progress),
            _ => 1f,
        };
    }

    // ── HWND (legacy) mode paint — applies transforms directly ──

    protected internal override void OnPaint(PaintEventArgs e)
    {
        if (Child is null)
            return;

        var ctx = e.Context;
        int w = e.ClipBounds.Width,
            h = e.ClipBounds.Height;
        var state = ctx.SaveState();

        // Apply animation opacity
        float opacity = _isActive ? GetAnimationOpacity() : 1f;
        if (opacity < 1f)
            ctx.PushOpacity(opacity);

        // Apply animation transform
        if (AnimationRuns)
            ApplyTransform(ctx, w, h);

        ctx.Translate(Child.X, Child.Y);
        VisualTreeRenderer.Render(Child, ctx, Child.Width, Child.Height);

        if (opacity < 1f)
            ctx.PopOpacity();
        ctx.RestoreState(state);
    }

    // ── IFrameTickable ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!AnimationRuns)
        {
            // Reduced motion turned a non-Spin preset off mid-flight: freeze at rest and stop ticking
            // so the window's frame timer can go idle. A later paint pass re-arms it if it flips back on.
            StopAnimation();
            Invalidate();
            return;
        }
        _progress += deltaMs / (float)Duration.TotalMilliseconds;
        if (_progress >= 1f)
            _progress -= 1f;
    }

    // ── HWND mode timer ──

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
        {
            ((IFrameTickable)this).OnFrameTick(16f);
            Invalidate();
            return IntPtr.Zero;
        }
        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Start/Stop ──

    private void StartAnimation()
    {
        if (!AnimationRuns)
            return;
        if (IsVisualNode)
        {
            if (TickScheduler is null && OwnerWindow?.FrameScheduler is { } fs)
            {
                TickScheduler = fs;
                fs.RegisterContinuous(this);
            }
        }
        else if (Handle != IntPtr.Zero && !_timerRunning)
        {
            NativeMethods.SetTimer(Handle, (IntPtr)AnimTimerId, 16, IntPtr.Zero);
            _timerRunning = true;
        }
    }

    private void StopAnimation()
    {
        // Use captured scheduler ref — OwnerWindow may already be null (dispose/remove)
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;

        if (_timerRunning && Handle != IntPtr.Zero)
        {
            NativeMethods.KillTimer(Handle, (IntPtr)AnimTimerId);
            _timerRunning = false;
        }
    }

    protected override void OnDisposing()
    {
        StopAnimation();
    }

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
        EnsureAnimatedChildTree();
        if (IsVisualNode && _isActive && OwnerWindow?.FrameScheduler is not null)
            StartAnimation();
    }

    // Arrange the wrapped child at its own measured size at the local origin
    // rather than stretching it to fill. ContainerControl's default layout fills
    // children to the full bounds; for a tight animation wrapper that pushes a
    // small icon to the centre of a stretched row, reading as empty space.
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

    private void EnsureAnimatedChildTree()
    {
        if (Child is not null)
            ConfigureAnimatedChild(Child);
    }

    private void ConfigureAnimatedChild(Control child)
    {
        child.IsVisualNode = true;
        child.OwnerWindow = OwnerWindow ?? FindOwnerWindow();

        if (child is ContainerControl cc)
            ContainerControl.PropagateVisualMode(cc);
    }
}
