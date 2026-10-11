namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A small, continuously rotating loading indicator — mirrors the web template's <c>&lt;Spinner&gt;</c>.
/// Use it for INDETERMINATE inline loading: a compact "working…" cue next to text, inside a button, or
/// in a toolbar (default sizes 12 / 16 / 24&#160;px). It is its own <see cref="IFrameTickable"/> so a
/// Spinner can be dropped inline without composing it with <see cref="Animate"/>.
/// <para>For a DETERMINATE progress meter (a 0–100 value, percentage label, gauge, or completion
/// checkmark) — or a larger indeterminate ring — use <see cref="CircularProgressBar"/>; its
/// indeterminate mode draws the same arc via the shared <c>SpinnerArc</c> renderer.</para>
/// </summary>
public class Spinner : Control, IFrameTickable
{
    public enum SpinnerSize
    {
        Sm,
        Md,
        Lg,
    }

    public enum SpinnerVariant
    {
        Default,
        Primary,
        Muted,
    }

    public Spinner()
    {
        UsesBoxModel = true;
    }

    private SpinnerSize _size = SpinnerSize.Md;
    private SpinnerVariant _variant = SpinnerVariant.Default;

    public SpinnerSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout(); // the size step drives the measured diameter
        }
    }

    public SpinnerVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            Invalidate();
        }
    }

    // Read every frame tick, so a change takes effect on the next frame without an explicit repaint.
    public System.TimeSpan Duration { get; set; } = System.TimeSpan.FromSeconds(1);

    private float _progress;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var px = PixelSizeFor(Size);
        float stroke = StrokeFor(Size);
        // Center the circle inside the content area; it is `px` wide/tall, leaving room for the stroke.
        float halfStroke = stroke / 2f;
        float x = contentArea.X + (contentArea.Width - px) / 2f + halfStroke;
        float y = contentArea.Y + (contentArea.Height - px) / 2f + halfStroke;
        float diameter = px - stroke;

        // The 90° gap orbits the circle by offsetting the arc's start angle (1 rev/sec) — see SpinnerArc.
        SpinnerArc.Draw(ctx, x, y, diameter, stroke, -90f + _progress * 360f, ColorFor(Variant));
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);
        var px = PixelSizeFor(Size);
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : px, HasExplicitHeight ? AuthoredHeight : px);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _progress += deltaMs / (float)Duration.TotalMilliseconds;
        if (_progress >= 1f)
            _progress -= 1f;
    }

    // Visual-node controls don't have HWNDs, so OnHandleCreated never fires.
    // Hook ArrangeOverride to register with the FrameScheduler the first
    // time OwnerWindow becomes available — same pattern Animate uses.
    public override void ArrangeOverride(Rectangle bounds)
    {
        // The arc is a fixed pixel size centred in its box; cap so a stretching parent
        // can't spread the spinner full-width with the arc floating in the middle.
        int px = PixelSizeFor(Size);
        int w = HasExplicitWidth ? Width : px;
        int h = HasExplicitHeight ? Height : px;
        base.ArrangeOverride(new Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
        if (TickScheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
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

    [ThemeExempt(
        "spec'd intrinsic glyph-size ramp — status.md:145-146 pins Sm 12 / Md 16 / Lg 24 explicitly (Md matches "
            + "the §8 in-control icon size so a Spinner substitutes 1:1 for a 16px icon slot); no glyph-size token "
            + "family exists"
    )]
    private static int PixelSizeFor(SpinnerSize s) =>
        s switch
        {
            SpinnerSize.Sm => 12,
            SpinnerSize.Md => 16,
            SpinnerSize.Lg => 24,
            _ => 16,
        };

    private static float StrokeFor(SpinnerSize s) =>
        s switch
        {
            SpinnerSize.Sm => 2f,
            SpinnerSize.Md => 2.5f,
            SpinnerSize.Lg => 3f,
            _ => 2.5f,
        };

    private static Color ColorFor(SpinnerVariant v) =>
        v switch
        {
            SpinnerVariant.Default => Tokens.Foreground,
            SpinnerVariant.Primary => Tokens.Primary.Base,
            SpinnerVariant.Muted => Tokens.ForegroundMuted,
            _ => Tokens.Foreground,
        };

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal float SpinDegreesForTest => _progress * 360f;
}
