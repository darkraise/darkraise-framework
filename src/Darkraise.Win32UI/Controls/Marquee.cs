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

    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate(); // the per-frame invalidate masks this only while scrolling — paused strips went stale
        }
    }

    public float PixelsPerSecond { get; set; } = 40f;

    private float _offset;
    private Graphics.FrameScheduler? _scheduler;
    private bool _isScrolling = true;

    /// <summary>Stop/start the strip. False rests the offset at 0 and unregisters from the frame
    /// scheduler immediately; true re-arms on the control's next paint pass (mirrors the reduced-motion
    /// gate below — one registration mechanism, not two).</summary>
    public bool IsScrolling
    {
        get => _isScrolling;
        set
        {
            if (_isScrolling == value)
                return;
            _isScrolling = value;
            if (!value)
            {
                _offset = 0f;
                _scheduler?.UnregisterContinuous(this);
                _scheduler = null;
            }
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = true };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Paint-time re-arm: a Marquee that never registered (reduced motion was already on when it
        // first arranged) or unregistered mid-scroll resumes once animations are re-enabled and a
        // paint pass reaches it (the WM_SETTINGCHANGE handler's window invalidate).
        EnsureRegisteredIfAnimating();

        if (string.IsNullOrEmpty(Text))
            return;

        // The scrolling copies run past both edges, so clip to the content box here:
        // the renderer's ClipChildren only bounds child controls, not a host's own
        // OnPaintContent drawing, which would otherwise spill outside the ticker.
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);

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

        ctx.RestoreState(state);
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal float OffsetForTest => _offset;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        // Not-visible gating (M-26) mirrors reduced motion (M-27): the check runs at tick time, not in
        // the Visible setter, so the tickable stays a single early-return branch — a control that
        // regains visibility repaints, and OnPaintContent's EnsureRegisteredIfAnimating re-arms it.
        if (!MotionSettings.AnimationsEnabled || !IsScrolling || !Visible)
        {
            _offset = 0f;
            _scheduler?.UnregisterContinuous(this);
            _scheduler = null;
            Invalidate();
            return;
        }
        _offset += PixelsPerSecond * deltaMs / 1000f;
        Invalidate();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        EnsureRegisteredIfAnimating();
    }

    private void EnsureRegisteredIfAnimating()
    {
        if (
            _scheduler is null
            && MotionSettings.AnimationsEnabled
            && IsScrolling
            && Visible
            && IsVisualNode
            && OwnerWindow?.FrameScheduler is { } fs
        )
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
