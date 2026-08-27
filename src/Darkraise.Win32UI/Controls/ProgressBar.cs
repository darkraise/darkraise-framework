namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ProgressBar : Control, IFrameTickable
{
    public ProgressBar()
    {
        UsesBoxModel = true;
    }

    private double _value;
    private bool _isIndeterminate;
    private float _animOffset;

    private const int DefaultHeight = 8;
    private const int DefaultWidth = 200;

    // Full indeterminate sweep (segment travels from off the left edge to off the right
    // edge) in ~1.3 s — matched to the previous tick cadence.
    private const float AnimSweepMs = 1333f;

    // status.md: the indeterminate sweep is exempt from reduced-motion zeroing (it is the sanctioned
    // progress-indicator loop) but drops to a slow 2000ms cadence when OS animations are off.
    private const float ReducedAnimSweepMs = 2000f;

    private static float EffectiveSweepMs => MotionSettings.AnimationsEnabled ? AnimSweepMs : ReducedAnimSweepMs;

    public double Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, Min, Max);
            Invalidate();
        }
    }

    private double _min;
    private double _max = 100;

    public double Min
    {
        get => _min;
        set
        {
            if (_min == value)
                return;
            _min = value;
            Invalidate(); // the painted fraction is derived from the range
        }
    }

    public double Max
    {
        get => _max;
        set
        {
            if (_max == value)
                return;
            _max = value;
            Invalidate();
        }
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set
        {
            if (_isIndeterminate == value)
                return;
            _isIndeterminate = value;
            UpdateAnimationState();
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = (float)contentArea.Width;
        var h = (float)contentArea.Height;
        var ox = (float)contentArea.X;
        var oy = (float)contentArea.Y;
        var radius = Tokens.RadiusSm;

        // Track background
        ctx.FillRoundedRect(ox, oy, w, h, radius, Tokens.Surface3);

        // Shared clip path for filling within rounded track
        using var clipPath = ctx.CreatePath();
        clipPath.AddRoundedRect(ox, oy, w, h, radius);

        if (_isIndeterminate)
        {
            var segW = w * 0.3f;
            // _animOffset runs 0..1: maps segment leading edge from -segW to +w
            var segX = ox + _animOffset * (w + segW) - segW;

            var saved = ctx.SaveState();
            ctx.SetClipPath(clipPath);
            ctx.FillRoundedRect(segX, oy, segW, h, radius, Tokens.Primary.Base);
            ctx.RestoreState(saved);
        }
        else
        {
            var range = Max - Min;
            if (range > 0)
            {
                var fraction = (float)((Value - Min) / range);
                var fillW = w * fraction;
                if (fillW > 0)
                {
                    var saved = ctx.SaveState();
                    ctx.SetClipPath(clipPath);
                    ctx.FillRoundedRect(ox, oy, fillW, h, radius, Tokens.Primary.Base);
                    ctx.RestoreState(saved);
                }
            }
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _animOffset += deltaMs / EffectiveSweepMs;
        if (_animOffset > 1f)
            _animOffset -= 1f;
    }

    // Visual-node controls have no HWND, so a WM_TIMER bound to Handle never fires and the bar
    // stays empty. Register with the owner window's FrameScheduler once it's available — the
    // same pattern Spinner/Skeleton use — so indeterminate bars animate inside the visual tree.
    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        UpdateAnimationState();
    }

    private void UpdateAnimationState()
    {
        if (_isIndeterminate)
        {
            if (TickScheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
            {
                TickScheduler = fs;
                TickScheduler.RegisterContinuous(this);
            }
        }
        else if (TickScheduler is not null)
        {
            TickScheduler.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    public override Size MeasureOverride(Size available)
    {
        var w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : DefaultWidth;
        var h = HasExplicitHeight ? AuthoredHeight : DefaultHeight;
        return new Size(w, h);
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);
}
