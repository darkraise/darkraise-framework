namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Continuously rotating loading indicator — mirrors the web template's
/// <c>&lt;Spinner&gt;</c>. Draws a 270° stroke arc that spins around the
/// control centre at one revolution per second. Implemented as its own
/// <see cref="IFrameTickable"/> rather than wrapping a child in
/// <see cref="Animate"/> so callers can drop a Spinner inline without
/// having to compose two controls.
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

    public SpinnerSize Size { get; set; } = SpinnerSize.Md;
    public SpinnerVariant Variant { get; set; } = SpinnerVariant.Default;
    public System.TimeSpan Duration { get; set; } = System.TimeSpan.FromSeconds(1);

    private float _progress;
    private Graphics.FrameScheduler? _scheduler;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var px = PixelSizeFor(Size);
        float stroke = StrokeFor(Size);
        // Center the arc inside the content area; the actual circle is `px`
        // wide and tall, leaving room for the stroke to spill outside.
        float halfStroke = stroke / 2f;
        float x = contentArea.X + (contentArea.Width - px) / 2f + halfStroke;
        float y = contentArea.Y + (contentArea.Height - px) / 2f + halfStroke;
        float diameter = px - stroke;
        if (diameter <= 0f)
            return;
        float cx = x + diameter / 2f;
        float cy = y + diameter / 2f;
        float angle = _progress * 360f;

        var color = ColorFor(Variant);

        // Faint full-circle track underneath so the indicator reads as a ring
        // even in a static frame (progress == 0) — mirrors the web template's
        // <Spinner> base track. Drawn untransformed so it never spins.
        using (var track = ctx.CreatePath())
        {
            track.AddEllipse(x, y, diameter, diameter);
            ctx.StrokePath(track, color.WithAlpha(48), stroke);
        }

        // Foreground 270° arc. Rotate around the arc's centre so the gap orbits
        // the circle. Build the path with an explicit MoveTo to the arc start so
        // the geometry is self-contained and never inherits a stale sink point.
        var state = ctx.SaveState();
        ctx.Translate(cx, cy);
        ctx.Rotate(angle);
        ctx.Translate(-cx, -cy);

        float startRad = -90f * System.MathF.PI / 180f;
        float r = diameter / 2f;
        float sx = cx + r * System.MathF.Cos(startRad);
        float sy = cy + r * System.MathF.Sin(startRad);

        using var path = ctx.CreatePath();
        path.MoveTo(sx, sy);
        path.AddArc(x, y, diameter, diameter, startAngle: -90, sweepAngle: 270);
        ctx.StrokePath(path, color, stroke, lineCap: 2);

        ctx.RestoreState(state);
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);
        var px = PixelSizeFor(Size);
        return new Layout.Size(HasExplicitWidth ? Width : px, HasExplicitHeight ? Height : px);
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

    private Color ColorFor(SpinnerVariant v) =>
        v switch
        {
            SpinnerVariant.Default => Tokens.Foreground,
            SpinnerVariant.Primary => Tokens.Primary.Base,
            SpinnerVariant.Muted => Tokens.ForegroundMuted,
            _ => Tokens.Foreground,
        };
}
