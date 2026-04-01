namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Wraps a single child control and applies CSS-style animation.
/// In retained mode, the renderer applies transforms via <see cref="ApplyAnimationTransform"/>.
/// In HWND (legacy) mode, the child subtree is rendered manually in <see cref="OnPaint"/>
/// so visual animation still works for decorative content. Interactive wrapped controls
/// should use retained mode.
/// </summary>
public class Animate : ContainerControl, IFrameTickable
{
    public Animate() { UsesBoxModel = true; }

    private const int AnimTimerId = 0x4441; // 'DA'
    private float _progress; // 0.0 → 1.0, cycles continuously
    private bool _timerRunning;
    private Graphics.FrameScheduler? _registeredScheduler;

    public AnimationType Type { get; set; } = AnimationType.Spin;
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(1);

    private bool _isActive = true;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            if (value) StartAnimation();
            else StopAnimation();
            Invalidate();
        }
    }

    public Control? Child
    {
        get => Children.Count > 0 ? Children[0] : null;
        set
        {
            while (Children.Count > 0) Remove(Children[0]);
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
        if (_isActive) StartAnimation();
    }

    protected override void OnHandleDestroyed()
    {
        StopAnimation();
        base.OnHandleDestroyed();
    }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle { ClipChildren = false };

    // ── Animation transforms (retained mode — called by VisualTreeRenderer) ──

    /// <summary>
    /// Apply the current animation transform to the drawing context.
    /// Called by the renderer BEFORE painting children.
    /// </summary>
    internal void ApplyAnimationTransform(IDrawingContext ctx, float w, float h)
    {
        if (!_isActive) return;
        ApplyTransform(ctx, w, h);
    }

    /// <summary>Apply opacity/scale effects AFTER children are painted.</summary>
    internal void ApplyAnimationPostEffects(IDrawingContext ctx, float w, float h)
    {
        // No post-effects — Pulse and Ping now use transforms (opacity/scale), not overlays
    }

    private void ApplyTransform(IDrawingContext ctx, float w, float h)
    {
        float cx = w / 2f, cy = h / 2f;
        switch (Type)
        {
            case AnimationType.Spin:
            {
                float angle = _progress * 360f;
                float rad = angle * MathF.PI / 180f;
                float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
                var (ax, ay) = GetAbsolutePosition();
                ctx.ResetTransform();
                ctx.Rotate(angle);
                ctx.Translate(cx * (1 - cos) + cy * sin + ax, cy * (1 - cos) - cx * sin + ay);
                break;
            }

            case AnimationType.Bounce:
                ctx.Translate(0, MathF.Sin(_progress * MathF.PI * 2) * -6f);
                break;

            case AnimationType.Ping:
            {
                float pingScale = 1f + _progress;
                var (ax, ay) = GetAbsolutePosition();
                ctx.ResetTransform();
                ctx.Scale(pingScale, pingScale);
                ctx.Translate(cx * (1 - pingScale) + ax, cy * (1 - pingScale) + ay);
                break;
            }
        }
    }

    private (int X, int Y) GetAbsolutePosition()
    {
        int ax = 0, ay = 0;
        Control? c = this;
        while (c is not null && c is not Window)
        {
            ax += c.X;
            ay += c.Y;
            c = c.Parent;
        }
        return (ax, ay);
    }

    /// <summary>True if the animation needs children rendered twice (base + animated overlay).</summary>
    internal bool NeedsDualRender => _isActive && Type == AnimationType.Ping;

    /// <summary>Compute the current opacity for Pulse and Ping animations.</summary>
    internal float GetAnimationOpacity()
    {
        if (!_isActive) return 1f;
        return Type switch
        {
            // WPF reference: opacity 1→0.5→1 (ease-in-out sine wave)
            AnimationType.Pulse => 0.75f + 0.25f * MathF.Cos(_progress * MathF.PI * 2),
            // WPF reference: opacity 0.75→0 (ease-out)
            AnimationType.Ping => 0.75f * (1f - _progress),
            _ => 1f,
        };
    }

    // ── HWND (legacy) mode paint — applies transforms directly ──

    protected internal override void OnPaint(PaintEventArgs e)
    {
        if (Child is null) return;

        var ctx = e.Context;
        int w = e.ClipBounds.Width, h = e.ClipBounds.Height;
        var state = ctx.SaveState();

        // Apply animation opacity
        float opacity = _isActive ? GetAnimationOpacity() : 1f;
        if (opacity < 1f) ctx.PushOpacity(opacity);

        // Apply animation transform
        if (_isActive)
            ApplyTransform(ctx, w, h);

        ctx.Translate(Child.X, Child.Y);
        VisualTreeRenderer.Render(Child, ctx, Child.Width, Child.Height);

        if (opacity < 1f) ctx.PopOpacity();
        ctx.RestoreState(state);
    }

    // ── IFrameTickable ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _progress += deltaMs / (float)Duration.TotalMilliseconds;
        if (_progress >= 1f) _progress -= 1f;
    }

    // ── HWND mode timer ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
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
        if (IsVisualNode)
        {
            _registeredScheduler = OwnerWindow?.FrameScheduler;
            _registeredScheduler?.RegisterContinuous(this);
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
        _registeredScheduler?.UnregisterContinuous(this);
        _registeredScheduler = null;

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
        if (Child is not null)
            return Child.MeasureOverride(available);
        return base.MeasureOverride(available);
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        EnsureAnimatedChildTree();
        if (IsVisualNode && _isActive && OwnerWindow?.FrameScheduler is not null)
            StartAnimation();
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
