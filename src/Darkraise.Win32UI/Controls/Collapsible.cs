namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single show/hide pane with a clickable header — mirrors the web
/// template's <c>&lt;Collapsible&gt;</c>. Toggling <see cref="IsOpen"/>
/// tweens the content region's height (a slide reveal matching the web
/// template's <c>data-state</c> height keyframes) and reflows the hosting
/// layout so siblings and scroll ranges track the change.
/// </summary>
public class Collapsible : Panel, IFrameTickable
{
    private const int HeaderHeight = 32;
    private const float AnimDurationMs = 200f;

    public Collapsible()
    {
        // Reserve the header strip via top padding so the StackLayout arranges
        // the content child below it instead of over the title text.
        Padding = new Padding(0, HeaderHeight, 0, 0);
        Layout = new StackLayout(Orientation.Vertical, 0);
    }

    public string Title { get; set; } = "";

    /// <summary>
    /// Raised whenever <see cref="IsOpen"/> changes, with the new state. Fires on
    /// the logical state change (when toggled or set), not when the slide
    /// animation settles — so coordinators like <see cref="Accordion"/> can react
    /// immediately rather than waiting for a later input event.
    /// </summary>
    public event Action<bool>? OpenChanged;

    private bool _isOpen = true;
    private float _openFraction = 1f; // 0 = collapsed, 1 = fully expanded
    private bool _animating;
    private float _animStart;
    private float _animTarget;
    private float _animElapsed;

    // Content size captured when a tween starts; the content cannot change size
    // during a tween (Content changes cancel it) so this is reused per frame
    // instead of re-measuring the subtree.
    private int _contentNaturalHeight;
    private int _contentNaturalWidth;
    private int _lastReportedHeight = -1;
    private FrameScheduler? _registeredScheduler;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            OpenChanged?.Invoke(value);
            if (_content is null)
            {
                Invalidate();
                return;
            }

            if (CanAnimate())
            {
                // Keep the content visible for the whole tween — including the
                // close direction so it slides up rather than vanishing — then
                // hide it once a close settles (see OnFrameTick).
                _content.Visible = true;
                var cs = _content.MeasureOverride(new Size(Math.Max(Width, 0), int.MaxValue));
                _contentNaturalHeight = cs.Height;
                _contentNaturalWidth = cs.Width;
                _animStart = _openFraction;
                _animTarget = value ? 1f : 0f;
                _animElapsed = 0f;
                _animating = true;
                _lastReportedHeight = ReportedHeight();
                // Swap the clip on instantly (animate:false) — a boolean clip
                // must not ride the BoxStyle TransitionEngine, which would report
                // the pre-change (unclipped) style until its first tick and let
                // the first slide frame overflow into the next pane.
                InvalidateBoxStyle(animate: false); // enable the child clip while sliding
                _registeredScheduler = OwnerWindow?.FrameScheduler;
                _registeredScheduler?.RegisterContinuous(this);
                RequestHostLayout();
            }
            else
            {
                // Not yet live (constructed but unattached / not arranged): snap
                // to the target and ask the host to reflow so a pane that opened
                // before its first layout still gets room for its content.
                _openFraction = value ? 1f : 0f;
                _content.Visible = value;
                RequestHostLayout();
                Invalidate();
            }
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            // A tween in flight measures/clips against the outgoing child; cancel
            // it before swapping so the new (or absent) content isn't sized from
            // a stale fraction or left under a dangling clip.
            CancelAnimation();
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (value is not null)
            {
                value.Visible = _isOpen;
                Add(value);
            }
        }
    }

    private bool CanAnimate() => IsVisualNode && Width > 0 && Height > 0 && OwnerWindow?.FrameScheduler is not null;

    private int ReportedHeight() => HeaderHeight + (int)MathF.Round(_contentNaturalHeight * _openFraction);

    private void CancelAnimation()
    {
        if (!_animating)
            return;
        _registeredScheduler?.UnregisterContinuous(this);
        _registeredScheduler = null;
        _animating = false;
        _openFraction = _isOpen ? 1f : 0f;
        InvalidateBoxStyle(animate: false); // release the child clip
    }

    public override Size MeasureOverride(Size available)
    {
        int contentH = 0;
        int contentW = 0;
        if (_content is not null && (_isOpen || _animating))
        {
            int naturalH,
                naturalW;
            if (_animating)
            {
                naturalH = _contentNaturalHeight;
                naturalW = _contentNaturalWidth;
            }
            else
            {
                var cs = _content.MeasureOverride(new Size(Math.Max(available.Width, 0), int.MaxValue));
                naturalH = cs.Height;
                naturalW = cs.Width;
            }
            contentW = naturalW;
            contentH = (int)MathF.Round(naturalH * _openFraction);
        }
        return new Size(HasExplicitWidth ? Width : contentW, HeaderHeight + contentH);
    }

    // Clip the content to the (animating) bounds only while sliding so the
    // naturally-sized content reveals from under the header; when fully open
    // or closed there is no overflow, so leave overflow:visible (Panel default)
    // and let child drop shadows escape.
    protected override bool ClipsContent => _animating;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Header strip with title + chevron indicator. It lives in the top
        // padding reserved by HeaderHeight, so paint it above the content box
        // (contentArea starts below the reserved strip).
        if (string.IsNullOrEmpty(Title))
            return;
        int headerY = contentArea.Y - HeaderHeight;
        ctx.DrawText(
            Title,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 1,
            Tokens.Foreground,
            contentArea.X,
            headerY,
            contentArea.Width - 20,
            HeaderHeight,
            hAlign: 0,
            vAlign: 1
        );
        // Chevron rotates with the reveal: ChevronRight points right when
        // collapsed (0°) and spins to point down (90°) as the pane opens, in
        // lock-step with the height slide.
        const float chevronSize = 16f;
        float chevronX = contentArea.X + contentArea.Width - 4 - chevronSize;
        float chevronY = headerY + (HeaderHeight - chevronSize) / 2f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            chevronX,
            chevronY,
            chevronSize,
            Tokens.ForegroundMuted,
            rotationDeg: _openFraction * 90f
        );
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        Cursor = (y < HeaderHeight && !string.IsNullOrEmpty(Title)) ? CursorType.Hand : CursorType.Arrow;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        // Click in the header strip toggles open/closed.
        if (y < HeaderHeight)
            IsOpen = !_isOpen;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _animElapsed += deltaMs;
        float t = AnimDurationMs <= 0f ? 1f : System.Math.Clamp(_animElapsed / AnimDurationMs, 0f, 1f);
        _openFraction = _animStart + (_animTarget - _animStart) * CubicEaseOut(t);

        if (t >= 1f)
        {
            _openFraction = _animTarget;
            _animating = false;
            if (!_isOpen && _content is not null)
                _content.Visible = false;
            InvalidateBoxStyle(animate: false); // release the child clip
            _registeredScheduler?.UnregisterContinuous(this);
            _registeredScheduler = null;
            RequestHostLayout(); // final settle — guarantees exact terminal geometry
            return;
        }

        // Reflow the host only when the rounded pane height changes; the ease-out
        // tail produces several frames at the same integer height.
        int reported = ReportedHeight();
        if (reported != _lastReportedHeight)
        {
            _lastReportedHeight = reported;
            RequestHostLayout();
        }
    }

    // CSS cubic-bezier(0.4, 0, 0.2, 1) approximation — matches TransitionEngine.
    private static float CubicEaseOut(float t)
    {
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    protected override void OnDisposing()
    {
        _registeredScheduler?.UnregisterContinuous(this);
        _registeredScheduler = null;
        base.OnDisposing();
    }

    // Walk up to the nearest render host (the closest non-visual-node ancestor,
    // i.e. an HWND-backed ScrollViewer / Panel / Window) and re-run its layout.
    // A visual node's own Invalidate() only repaints; it never re-measures, so
    // a changed desired height would otherwise never reach the parent stack or
    // the scroll range.
    private void RequestHostLayout()
    {
        Control? current = Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current is ContainerControl host)
                    host.PerformLayout();
                return;
            }
            current = current.Parent;
        }
        OwnerWindow?.PerformLayout();
    }
}
