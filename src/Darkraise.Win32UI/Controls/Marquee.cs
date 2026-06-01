namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Horizontally scrolling text ticker — mirrors the web template's
/// <c>&lt;Marquee&gt;</c>. Continuously scrolls the <see cref="Text"/>
/// content right-to-left. Useful for status tickers, attribution rolls.
/// </summary>
public class Marquee : Control, IFrameTickable
{
    public Marquee()
    {
        UsesBoxModel = true;
    }

    public string Text { get; set; } = "";
    public float PixelsPerSecond { get; set; } = 40f;

    private float _offset;
    private Graphics.FrameScheduler? _scheduler;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = true };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        // Measure once per paint — cheap with the cache, and lets us know
        // how often to repeat the text to fill the visible width.
        var (textW, _) = Renderer.MeasureText(Text, Tokens.FontSizeMd);
        // Render two copies offset so the scroll wraps seamlessly.
        float spacing = 32f;
        float full = textW + spacing;
        float baseX = contentArea.X - (_offset % full);
        for (int i = 0; baseX + i * full < contentArea.X + contentArea.Width; i++)
        {
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                Tokens.FontSizeMd,
                fontStyle: 0,
                Tokens.Foreground,
                baseX + i * full,
                contentArea.Y,
                (int)System.MathF.Ceiling(textW) + 4,
                contentArea.Height,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _offset += PixelsPerSecond * deltaMs / 1000f;
        Invalidate();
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
