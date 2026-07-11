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
    private Graphics.FrameScheduler? _scheduler;

    protected override BoxStyle ComputeBoxStyle()
    {
        // Opacity cycles 1.0 → 0.5 → 1.0 over Duration (matches Tailwind's
        // animate-pulse keyframes: opacity 1 / 0.5 / 1).
        float alpha = 0.75f + 0.25f * System.MathF.Cos(_progress * System.MathF.PI * 2f);
        return new BoxStyle
        {
            Background = Tokens.Surface3,
            // Default 4px radius; the universal Control.CornerRadius knob overrides it (applied centrally).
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
        return new Layout.Size(HasExplicitWidth ? Width : System.Math.Max(available.Width, 0), HasExplicitHeight ? Height : 16);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _progress += deltaMs / (float)Duration.TotalMilliseconds;
        if (_progress >= 1f)
            _progress -= 1f;
        InvalidateBoxStyle(animate: false);
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_scheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            _scheduler = fs;
            _scheduler.RegisterContinuous(this);
        }
    }

    protected override void OnDisposing()
    {
        _scheduler?.UnregisterContinuous(this);
        _scheduler = null;
        base.OnDisposing();
    }
}
