namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Horizontally scrolling ticker — mirrors the web template's
/// <c>&lt;Marquee&gt;</c>. Continuously scrolls the <see cref="Text"/>
/// content (or an arbitrary <see cref="Content"/> control) right-to-left.
/// Useful for status tickers, attribution rolls.
/// </summary>
public class Marquee : Control, IFrameTickable
{
    public Marquee()
    {
        UsesBoxModel = true;
    }

    private string _text = "";
    private Control? _content;

    /// <summary>
    /// An arbitrary control to scroll in place of <see cref="Text"/> — a Badge/Icon/Label composite,
    /// say. When set it WINS: the ticker scrolls this control and <see cref="Text"/> is ignored.
    /// Rendered as a non-child visual node drawn once per wrap copy (mirroring <see cref="Swap"/>'s
    /// recipe), so clicks land on the Marquee, never the scrolling content — input routing INTO the
    /// content is deliberately unsupported.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            _content?.Dispose();
            _content = value;
            if (value is not null)
            {
                value.IsVisualNode = true;
                value.IsHitTestVisible = false; // clicks must reach the Marquee, not the scrolling content
                value.Visible = true;
                value.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
                if (value is ContainerControl cc)
                    ContainerControl.PropagateVisualMode(cc);
            }
            RequestHostLayout();
            Invalidate();
        }
    }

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

    /// <summary>When true, hovering the strip freezes the offset in place; leaving resumes from
    /// there. Deliberately not built on <see cref="IsScrolling"/> — that setter resets the offset
    /// to 0, which would snap the strip back to the start on every mouse-over.</summary>
    public bool PauseOnHover { get; set; }

    private float _offset;
    private bool _isScrolling = true;
    private bool _hoverPaused;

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
                TickScheduler?.UnregisterContinuous(this);
                TickScheduler = null;
            }
            Invalidate();
        }
    }

    // The scrolling copies run past both edges, so the ticker declares a content clip: ClipChildren
    // bounds child controls only, never a host's own OnPaintContent drawing.
    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = true, ClipContent = true };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Paint-time re-arm: a Marquee that never registered (reduced motion was already on when it
        // first arranged) or unregistered mid-scroll resumes once animations are re-enabled and a
        // paint pass reaches it (the WM_SETTINGCHANGE handler's window invalidate).
        EnsureRegisteredIfAnimating();

        if (_content is not null)
        {
            RenderContent(ctx, contentArea, _content);
            return;
        }

        if (string.IsNullOrEmpty(Text))
            return;

        // Measure once per paint — cheap with the cache, and lets us know
        // how often to repeat the text to fill the visible width.
        var (textW, _) = ThemeRenderer.MeasureText(Text, Tokens.FontSizeMd);
        // Render two copies offset so the scroll wraps seamlessly — feedback.md:511-512:
        // "the seamless wrap gap between the last and first item is 2 x SpacingXl".
        float spacing = 2 * Tokens.SpacingXl;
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

    // Scroll a non-child visual node: measure + arrange it ONCE per paint (NOT the outer arrange that
    // requests host layout — that would re-enter layout from inside the paint pass), then draw it once
    // per wrap copy at the scroll offsets. Mirrors Swap.RenderContent. Unlike Swap — which centres a
    // small glyph in its box — the content's natural width is NOT clamped to the viewport, so the wrap
    // period stays correct for content wider than the strip; the ClipContent bracket bounds the overrun.
    private void RenderContent(IDrawingContext ctx, Rectangle contentArea, Control content)
    {
        content.IsVisualNode = true;
        content.OwnerWindow ??= OwnerWindow ?? FindOwnerWindow();

        var size = content.Measure(new Layout.Size(contentArea.Width, contentArea.Height));
        int cw = System.Math.Max(1, size.Width);
        int ch = System.Math.Min(contentArea.Height, System.Math.Max(1, size.Height));
        content.ArrangeOverride(new Rectangle(0, 0, cw, ch));

        float full = cw + 2 * Tokens.SpacingXl; // same seamless-wrap gap as the text path
        float baseX = contentArea.X - (_offset % full);
        float y = contentArea.Y + (contentArea.Height - ch) / 2f; // vertically centred, mirroring the text vAlign:1 baseline
        for (int i = 0; baseX + i * full < contentArea.X + contentArea.Width; i++)
        {
            var st = ctx.SaveState();
            ctx.Translate(baseX + i * full, y);
            VisualTreeRenderer.Render(content, ctx, cw, ch);
            ctx.RestoreState(st);
        }
    }

    /// <summary>Test seam for paint step 4 — routed through the renderer's own content painter so the
    /// declared <see cref="BoxStyle.ClipContent"/> bracket applies exactly as it does in a real frame.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) =>
        VisualTreeRenderer.PaintNodeContent(this, ctx, CurrentBoxStyle, contentArea);

    internal float OffsetForTest => _offset;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        // Not-visible gating (M-26) mirrors reduced motion (M-27): the check runs at tick time, not in
        // the Visible setter, so the tickable stays a single early-return branch — a control that
        // regains visibility repaints, and OnPaintContent's EnsureRegisteredIfAnimating re-arms it.
        if (!MotionSettings.AnimationsEnabled || !IsScrolling || !Visible)
        {
            _offset = 0f;
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
            Invalidate();
            return;
        }
        if (PauseOnHover && _hoverPaused)
        {
            // Stay registered so leaving the strip can resume ticking without a paint pass to re-arm.
            return;
        }
        _offset += PixelsPerSecond * deltaMs / 1000f;
        Invalidate();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        _hoverPaused = true;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hoverPaused = false;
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
            TickScheduler is null
            && MotionSettings.AnimationsEnabled
            && IsScrolling
            && Visible
            && IsVisualNode
            && OwnerWindow?.FrameScheduler is { } fs
        )
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
        }
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        _content?.Dispose();
        base.OnDisposing();
    }
}
