using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

/// <summary>A named moment of a clip, drawn as a flag on a <see cref="ClipTimeline"/>.</summary>
/// <param name="Time">When, in seconds from the clip's start.</param>
/// <param name="Name">What happens then (a footstep, a sound…).</param>
public readonly record struct ClipEvent(float Time, string Name);

/// <summary>
/// A timeline of one clip: a ruler in seconds, a playhead dragged to scrub, trim handles below the track that keep part
/// of the clip, loop handles above it that bound what plays on repeat, and event flags. The left button on the track
/// moves the playhead; on a handle it moves the handle. Left and Right step the playhead by a frame, Home and End jump.
/// </summary>
public sealed class ClipTimeline : Control
{
    private const float FrameStep = 1f / 30;
    private const int HandleReach = 6;

    private enum Drag
    {
        None,
        Playhead,
        TrimStart,
        TrimEnd,
        LoopStart,
        LoopEnd,
    }

    private float _duration;
    private float _time;
    private float _trimStart;
    private float _trimEnd;
    private float _loopStart;
    private float _loopEnd;
    private IReadOnlyList<ClipEvent> _events = [];
    private Drag _drag;

    public ClipTimeline()
    {
        Focusable = true;
        Height = TimelineHeight;
    }

    private static int TimelineHeight => (Tokens.Cell * 2) + 8;

    /// <summary>The clip's length in seconds. Setting it resets trim and loop to the whole clip.</summary>
    public float Duration
    {
        get => _duration;
        set
        {
            _duration = Math.Max(0, value);
            _trimStart = _loopStart = 0;
            _trimEnd = _loopEnd = _duration;
            _time = Math.Clamp(_time, 0, _duration);
            Invalidate();
        }
    }

    /// <summary>The playhead, in seconds. Setting it moves the playhead without raising <see cref="Scrubbed"/>.</summary>
    public float Time
    {
        get => _time;
        set
        {
            float time = Math.Clamp(value, 0, _duration);
            if (time == _time)
                return;
            _time = time;
            Invalidate();
        }
    }

    /// <summary>The part of the clip kept, in seconds.</summary>
    public (float Start, float End) Trim
    {
        get => (_trimStart, _trimEnd);
        set
        {
            _trimStart = Math.Clamp(value.Start, 0, _duration);
            _trimEnd = Math.Clamp(value.End, _trimStart, _duration);
            Invalidate();
        }
    }

    /// <summary>The part that plays on repeat, in seconds.</summary>
    public (float Start, float End) LoopRange
    {
        get => (_loopStart, _loopEnd);
        set
        {
            _loopStart = Math.Clamp(value.Start, 0, _duration);
            _loopEnd = Math.Clamp(value.End, _loopStart, _duration);
            Invalidate();
        }
    }

    /// <summary>The clip's events, drawn as flags.</summary>
    public IReadOnlyList<ClipEvent> Events
    {
        get => _events;
        set
        {
            _events = value ?? [];
            Invalidate();
        }
    }

    /// <summary>Raised while the playhead is dragged or stepped by the user, with the new time.</summary>
    public event Action<float>? Scrubbed;

    /// <summary>Raised when a trim handle is let go after a drag, with the kept range.</summary>
    public event Action<float, float>? TrimChanged;

    /// <summary>Raised when a loop handle is let go after a drag, with the loop range.</summary>
    public event Action<float, float>? LoopChanged;

    /// <summary>Where a time is drawn, in the control's pixels.</summary>
    public float XOf(float time) => Left + ((_duration <= 0 ? 0 : time / _duration) * (Right - Left));

    /// <summary>The time at a point of the control.</summary>
    public float TimeAt(float x) =>
        _duration <= 0 ? 0 : Math.Clamp((x - Left) / Math.Max(1, Right - Left) * _duration, 0, _duration);

    /// <summary>The vertical middle of the trim handles (below the track) and of the loop handles (above it).</summary>
    public (float Trim, float Loop) HandleRows => (TrackBottom + (HandleSize / 2f), TrackTop - (HandleSize / 2f));

    private static int Left => Tokens.SpacingSm;

    private int Right => Math.Max(Left + 1, Width - Tokens.SpacingSm);

    private static int HandleSize => Math.Max(6, Tokens.SpacingSm + 2);

    private static int TrackTop => Tokens.Cell / 2 + HandleSize;

    private int TrackBottom => Height - HandleSize - (Tokens.Cell / 2);

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Height = TimelineHeight;
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled || _duration <= 0)
            return;
        _drag = HandleAt(x, y);
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        DragTo(x);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_drag != Drag.None)
            DragTo(x);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || _drag == Drag.None)
            return;
        Drag ended = _drag;
        _drag = Drag.None;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        if (ended is Drag.TrimStart or Drag.TrimEnd)
            TrimChanged?.Invoke(_trimStart, _trimEnd);
        else if (ended is Drag.LoopStart or Drag.LoopEnd)
            LoopChanged?.Invoke(_loopStart, _loopEnd);
    }

    private Drag HandleAt(int x, int y)
    {
        bool below = y >= TrackBottom;
        bool above = y <= TrackTop;
        if (below)
        {
            if (Math.Abs(x - XOf(_trimStart)) <= HandleReach)
                return Drag.TrimStart;
            if (Math.Abs(x - XOf(_trimEnd)) <= HandleReach)
                return Drag.TrimEnd;
        }

        if (above)
        {
            if (Math.Abs(x - XOf(_loopStart)) <= HandleReach)
                return Drag.LoopStart;
            if (Math.Abs(x - XOf(_loopEnd)) <= HandleReach)
                return Drag.LoopEnd;
        }

        return Drag.Playhead;
    }

    private void DragTo(int x)
    {
        float t = TimeAt(x);
        switch (_drag)
        {
            case Drag.Playhead:
                Scrub(t);
                break;
            case Drag.TrimStart:
                _trimStart = Math.Min(t, _trimEnd - FrameStep);
                break;
            case Drag.TrimEnd:
                _trimEnd = Math.Max(t, _trimStart + FrameStep);
                break;
            case Drag.LoopStart:
                _loopStart = Math.Min(t, _loopEnd - FrameStep);
                break;
            case Drag.LoopEnd:
                _loopEnd = Math.Max(t, _loopStart + FrameStep);
                break;
        }

        Invalidate();
    }

    private void Scrub(float time)
    {
        _time = Math.Clamp(time, 0, _duration);
        Invalidate();
        Scrubbed?.Invoke(_time);
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_duration > 0)
        {
            switch (keyCode)
            {
                case VirtualKeys.Left:
                    Scrub(_time - FrameStep);
                    return true;
                case VirtualKeys.Right:
                    Scrub(_time + FrameStep);
                    return true;
                case VirtualKeys.Home:
                    Scrub(0);
                    return true;
                case VirtualKeys.End:
                    Scrub(_duration);
                    return true;
            }
        }

        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int top = TrackTop,
            bottom = TrackBottom,
            left = Left,
            right = Right;
        ctx.FillRectangle(left, top, right - left, bottom - top, Tokens.SurfaceSunken);
        if (_duration <= 0)
        {
            PaintFocusRing(ctx, left, top, right, bottom);
            return;
        }

        // What is trimmed away is shaded; the loop range is a band along the track's top.
        Color shade = Tokens.Background.WithAlpha(170);
        ctx.FillRectangle(left, top, XOf(_trimStart) - left, bottom - top, shade);
        ctx.FillRectangle(XOf(_trimEnd), top, right - XOf(_trimEnd), bottom - top, shade);
        ctx.FillRectangle(XOf(_loopStart), top, XOf(_loopEnd) - XOf(_loopStart), 3, Tokens.Info.Base);

        // The ruler: a tick a tenth of a second when there is room, labelled each second (or each half second).
        float pixelsPerSecond = (right - left) / _duration;
        float tick =
            pixelsPerSecond >= 60 ? 0.1f
            : pixelsPerSecond >= 20 ? 0.5f
            : 1f;
        float label =
            pixelsPerSecond >= 80 ? 0.5f
            : pixelsPerSecond >= 30 ? 1f
            : 5f;
        float size = Tokens.FontSizeSm;
        for (int i = 0; i * tick <= _duration + 1e-4f; i++)
        {
            float t = i * tick;
            float x = XOf(t);
            bool major = MathF.Abs((t / label) - MathF.Round(t / label)) < 1e-3f;
            ctx.FillRectangle(x, bottom - (major ? 8 : 4), 1, major ? 8 : 4, Tokens.ForegroundMuted);
            if (major)
                ThemeRenderer.DrawText(
                    ctx,
                    t.ToString(label < 1 ? "0.0" : "0", CultureInfo.InvariantCulture) + "s",
                    Tokens.ForegroundMuted,
                    x + 2,
                    top + 2,
                    40,
                    Tokens.Cell,
                    fontSize: size
                );
        }

        foreach (ClipEvent clipEvent in _events)
        {
            float x = XOf(clipEvent.Time);
            ctx.FillRectangle(x, top, 2, bottom - top, Tokens.Warning.Base);
            ThemeRenderer.DrawText(
                ctx,
                clipEvent.Name,
                Tokens.Warning.Base,
                x + 3,
                ((top + bottom) / 2f) - 2,
                120,
                Tokens.Cell,
                fontSize: size
            );
        }

        // Handles: trim below the track, loop above it.
        int h = HandleSize;
        foreach (float t in (float[])[_trimStart, _trimEnd])
            ctx.FillRectangle(XOf(t) - (h / 2f), bottom, h, h, Tokens.Success.Base);
        foreach (float t in (float[])[_loopStart, _loopEnd])
            ctx.FillRectangle(XOf(t) - (h / 2f), top - h, h, h, Tokens.Info.Base);

        float playhead = XOf(_time);
        ctx.FillRectangle(playhead - 1, top - h, 3, bottom - top + (2 * h), Tokens.Primary.Base);
        PaintFocusRing(ctx, left, top, right, bottom);
    }

    private void PaintFocusRing(IDrawingContext ctx, int left, int top, int right, int bottom)
    {
        if (!IsFocusVisible)
            return;
        var ring = FocusRing.Default(Tokens);
        VisualTreeRenderer.PaintFocusRingAt(
            ctx,
            left - 2,
            top - 2,
            right - left + 4,
            bottom - top + 4,
            new CornerRadius(Tokens.RadiusSm),
            ring,
            ring.Width
        );
    }

    public override Size MeasureOverride(Size available) => new(Math.Max(available.Width, 120), TimelineHeight);
}
