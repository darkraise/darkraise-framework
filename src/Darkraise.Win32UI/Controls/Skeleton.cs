namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Pulsing placeholder rectangle — mirrors the web template's
/// <c>&lt;Skeleton&gt;</c>. Renders a muted-surface block whose opacity
/// oscillates between 1.0 and ~0.5 once per cycle, producing the standard
/// "content loading" shimmer.
/// </summary>
/// <remarks>
/// Implemented as a self-pulsing <see cref="IFrameTickable"/> rather than
/// wrapping the contents in <see cref="Animate"/> so the call site is a
/// single <c>View.Skeleton().Width(120).Height(16)</c> instead of
/// <c>View.Animate(AnimationType.Pulse, View.Box())</c>. Easier to scatter
/// across a card layout.
/// </remarks>
public class Skeleton : Control, IFrameTickable
{
    public Skeleton()
    {
        UsesBoxModel = true;
    }

    public System.TimeSpan Duration { get; set; } = System.TimeSpan.FromSeconds(2);

    private float _progress;

    protected override BoxStyle ComputeBoxStyle()
    {
        // Opacity cycles 1.0 → 0.5 → 1.0 over Duration (matches Tailwind's
        // animate-pulse keyframes: opacity 1 / 0.5 / 1); reduced motion freezes at a fixed 0.8.
        float alpha = MotionSettings.AnimationsEnabled
            ? 0.75f + 0.25f * System.MathF.Cos(_progress * System.MathF.PI * 2f)
            : 0.8f;
        return new BoxStyle
        {
            Background = Tokens.Surface3,
            // Tracks the theme's radius axis (0 Sharp / 4 Rounded / 10 Pill), same as other controls.
            Radius = new CornerRadius(Tokens.RadiusSm),
            Opacity = alpha,
        };
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        // Skeleton has no intrinsic content — it relies on the caller to
        // provide Width and Height (typical pattern: place inside a Stack
        // with explicit child sizes mirroring the real content they're
        // standing in for).
        return new Layout.Size(
            HasExplicitWidth ? AuthoredWidth : System.Math.Max(available.Width, 0),
            HasExplicitHeight ? AuthoredHeight : 16
        );
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
            InvalidateBoxStyle(animate: false);
            return;
        }
        _progress += deltaMs / (float)Duration.TotalMilliseconds;
        if (_progress >= 1f)
            _progress -= 1f;
        InvalidateBoxStyle(animate: false);
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        EnsureRegisteredIfAnimating();
    }

    // Paint-time re-arm: a Skeleton that never registered (reduced motion was already on when it
    // first arranged) or unregistered mid-pulse picks its pulse back up once animations are
    // re-enabled and a paint pass reaches it (the WM_SETTINGCHANGE handler's window invalidate).
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => EnsureRegisteredIfAnimating();

    private void EnsureRegisteredIfAnimating()
    {
        if (TickScheduler is null && MotionSettings.AnimationsEnabled && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
        }
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    internal void PaintContentForTest(IDrawingContext ctx) => OnPaintContent(ctx, default);
}
