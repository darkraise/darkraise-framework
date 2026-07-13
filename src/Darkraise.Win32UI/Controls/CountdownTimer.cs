namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Live countdown / count-up display — mirrors the web template's
/// <c>&lt;Timer&gt;</c>. Drives off the FrameScheduler so it ticks every
/// frame; displays HH:MM:SS or MM:SS depending on remaining duration.
/// </summary>
public class CountdownTimer : Control, IFrameTickable
{
    public CountdownTimer()
    {
        UsesBoxModel = true;
    }

    public System.TimeSpan Remaining { get; private set; }
    public System.TimeSpan Initial { get; set; } = System.TimeSpan.FromMinutes(5);
    public bool CountingDown { get; set; } = true;
    public bool IsRunning { get; private set; }

    public event System.Action? Elapsed;

    private Graphics.FrameScheduler? _scheduler;

    public void Start()
    {
        Remaining = Initial;
        IsRunning = true;
        EnsureRegistered();
    }

    public void Pause()
    {
        IsRunning = false;
        Unregister();
    }

    public void Reset()
    {
        Remaining = Initial;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var span = Remaining;
        string text =
            span.TotalHours >= 1
                ? $"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}"
                : $"{span.Minutes:D2}:{span.Seconds:D2}";
        ctx.DrawText(
            text,
            Tokens.FontFamilyMono,
            Tokens.FontSizeXl,
            fontStyle: 1,
            Tokens.Foreground,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        // Measure with the same family/size/bold weight OnPaintContent draws with
        // (FontFamilyMono, FontSizeXl, bold); the widest format is HH:MM:SS.
        var (tw, th) = Renderer.MeasureText(
            "00:00:00",
            Tokens.FontFamilyMono,
            Tokens.FontSizeXl,
            fontWeight: Tokens.FontWeightBold
        );
        return new(
            HasExplicitWidth ? Width : System.Math.Max(120, (int)System.Math.Ceiling(tw) + 4),
            HasExplicitHeight ? Height : System.Math.Max(40, (int)System.Math.Ceiling(th) + 4)
        );
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!IsRunning)
            return;
        var delta = System.TimeSpan.FromMilliseconds(deltaMs);
        if (CountingDown)
        {
            Remaining -= delta;
            if (Remaining <= System.TimeSpan.Zero)
            {
                Remaining = System.TimeSpan.Zero;
                IsRunning = false;
                Unregister();
                Elapsed?.Invoke();
            }
        }
        else
        {
            Remaining += delta;
        }
        Invalidate();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        EnsureRegistered();
    }

    private void EnsureRegistered()
    {
        if (_scheduler is null && IsRunning && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            _scheduler = fs;
            _scheduler.RegisterContinuous(this);
        }
    }

    private void Unregister()
    {
        if (_scheduler is not null)
        {
            _scheduler.UnregisterContinuous(this);
            _scheduler = null;
        }
    }

    protected override void OnDisposing()
    {
        Unregister();
        base.OnDisposing();
    }
}
