namespace Darkraise.Win32UI.Input;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A drag from one control to another inside one window. The source calls <see cref="Begin"/> from its
/// <see cref="Control.OnMouseMove"/> once the pointer has moved past the drag threshold with the button down; from
/// then on the window's input router hands every pointer event to the session instead of to the control under the
/// pointer, so the source gets no mouse-up or click for that press. On each move the session hit-tests the window,
/// offers the drag to the nearest enabled <see cref="IDropTarget"/> among the control under the pointer and its
/// ancestors, shows the outcome as a caption next to the pointer and a no-drop cursor, and drops on release.
/// Escape, a second mouse button, or a lost capture cancel it.
/// <para>
/// The effect is the target's accepted effects intersected with the source's allowed ones, chosen by the held
/// modifiers: Ctrl+Shift or Alt asks for Link, Ctrl for Copy, Shift for Move; without one (or when the one asked for
/// is not available) the first of Move, Copy, Link that remains.
/// </para>
/// <para>One session at a time per UI thread. It never leaves the window; it is not an OLE drag.</para>
/// </summary>
public static class DragSession
{
    [ThreadStatic]
    private static ActiveDrag? _current;

    /// <summary>True between <see cref="Begin"/> and the drop or cancel that ends the session.</summary>
    public static bool IsActive => _current is not null;

    /// <summary>
    /// Start a drag from <paramref name="source"/>, which must be in a window. <paramref name="caption"/> labels the
    /// pointer's adorner (for example a branch name); without one the adorner shows only the effect.
    /// </summary>
    public static void Begin(Control source, DragData data, DragEffects allowed, string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(data);
        if (allowed == DragEffects.None)
            throw new ArgumentException("A drag must allow at least one effect.", nameof(allowed));
        if (_current is not null)
            throw new InvalidOperationException("A drag session is already active.");

        var window =
            source as Window
            ?? source.OwnerWindow
            ?? source.FindOwnerWindow()
            ?? throw new InvalidOperationException("The drag source is not in a window.");
        var router =
            window.InputRouter ?? throw new InvalidOperationException("The drag source's window does not take input yet.");

        var drag = new ActiveDrag(window, router, data, allowed, caption);
        _current = drag;
        try
        {
            router.BeginPointerSession(drag);
        }
        catch
        {
            if (ReferenceEquals(_current, drag))
                _current = null;
            throw;
        }

        // A capture-lost handler run by BeginPointerSession may have cancelled this drag before the router registered it.
        if (!ReferenceEquals(_current, drag))
            router.EndPointerSession(drag);
    }

    /// <summary>End the active session without dropping; the target under the pointer hears <see cref="IDropTarget.OnDragLeave"/>.</summary>
    public static void Cancel() => _current?.End(drop: false);

    internal static ActiveDrag? Current => _current;

    /// <summary>
    /// The adorner, painted last by <paramref name="window"/>'s foreground pass while its session runs;
    /// <paramref name="area"/> is the window's client area, which the adorner stays inside.
    /// </summary>
    internal static void PaintAdorner(Window window, IDrawingContext ctx, Rectangle area)
    {
        if (_current is { } drag && ReferenceEquals(drag.Window, window))
            drag.PaintAdorner(ctx, area);
    }

    /// <summary>Where the adorner sits: below and right of the pointer, flipped to stay inside the area.</summary>
    internal static Rectangle AdornerBounds(Point pointer, int width, int height, int areaWidth, int areaHeight)
    {
        int x = pointer.X + AdornerPointerGap;
        int y = pointer.Y + AdornerPointerGap;
        if (x + width > areaWidth)
            x = pointer.X - AdornerPointerGap - width;
        if (y + height > areaHeight)
            y = pointer.Y - AdornerPointerGap - height;
        return new Rectangle(Math.Max(0, x), Math.Max(0, y), width, height);
    }

    // Clears the arrow cursor, which covers about 16 logical units below and right of its hot spot.
    internal const int AdornerPointerGap = 16;

    internal const int AdornerIconSize = 16;

    internal const int AdornerMaxCaptionWidth = 280;

    internal sealed class ActiveDrag(Window window, InputRouter router, DragData data, DragEffects allowed, string? caption)
        : IPointerSession
    {
        private Control? _targetControl;
        private Point _position;

        internal Window Window { get; } = window;

        internal DragData Data { get; } = data;

        internal DragEffects Allowed { get; } = allowed;

        internal string? Caption { get; } = caption;

        /// <summary>The effect a release would drop with now; None when nothing under the pointer accepts the drag.</summary>
        internal DragEffects Effect { get; private set; }

        internal IDropTarget? Target => _targetControl as IDropTarget;

        /// <summary>The last pointer position in window coordinates; null before the first move.</summary>
        internal Point? Pointer { get; private set; }

        internal void Move(int windowX, int windowY)
        {
            Pointer = new Point(windowX, windowY);
            Update();
        }

        /// <summary>A modifier changed while the pointer stood still: ask the target again.</summary>
        internal void Refresh()
        {
            if (Pointer is not null)
                Update();
        }

        internal void Release(int windowX, int windowY)
        {
            Move(windowX, windowY);
            End(drop: true);
        }

        internal void End(bool drop)
        {
            if (!ReferenceEquals(_current, this))
                return;

            // The session is gone before any target code runs, so a drop handler may open a dialog or start a drag.
            _current = null;
            // A zoom change held for the drag applies once the target has run: it re-lays the tree out, and the drop
            // handler resolves its row or node from the layout the user dropped on.
            var priorHold = router.HoldGestureSync();
            try
            {
                router.EndPointerSession(this);
                Window.ApplyDragCursor(CursorType.Arrow);
                Window.InvalidateVisual();

                var target = Target;
                if (drop && target is not null && Effect != DragEffects.None)
                    target.OnDrop(Data, _position, Effect);
                else
                    target?.OnDragLeave();
            }
            finally
            {
                router.ReleaseGestureSync(priorHold);
            }
        }

        void IPointerSession.PointerMoved(int windowX, int windowY) => Move(windowX, windowY);

        void IPointerSession.PointerReleased(int windowX, int windowY) => Release(windowX, windowY);

        void IPointerSession.Cancel() => End(drop: false);

        void IPointerSession.ModifiersChanged() => Refresh();

        Control? IDismissibleOverlay.DismissForEscape()
        {
            End(drop: false);
            return null;
        }

        private void Update()
        {
            var pointer = Pointer!.Value;
            var targetControl = FindTarget(HitTestEngine.HitTest(Window, pointer.X, pointer.Y));
            // A target may cancel the drag from any callback; the session is then over and must not touch anything more.
            if (!ReferenceEquals(targetControl, _targetControl))
            {
                var previous = Target;
                _targetControl = null;
                previous?.OnDragLeave();
                if (!ReferenceEquals(_current, this))
                    return;
                _targetControl = targetControl;
            }

            if (Target is { } target)
            {
                var (localX, localY) = CoordinateMapper.FromWindow(_targetControl!, pointer.X, pointer.Y);
                _position = new Point((int)localX, (int)localY);
                var modifiers = DragEffectRules.Current();
                var accepted = target.OnDragOver(Data, _position, modifiers);
                if (!ReferenceEquals(_current, this))
                    return;
                Effect = DragEffectRules.Resolve(Allowed & accepted, modifiers);
            }
            else
            {
                Effect = DragEffects.None;
            }

            // Windows sends no WM_SETCURSOR while the window holds the capture, so the session sets it on every move.
            Window.ApplyDragCursor(Effect == DragEffects.None ? CursorType.No : CursorType.Arrow);
            Window.InvalidateVisual();
        }

        private static Control? FindTarget(Control? hit)
        {
            for (var control = hit; control is not null; control = control.Parent)
            {
                if (control is IDropTarget && control.Enabled)
                    return control;
            }
            return null;
        }

        internal void PaintAdorner(IDrawingContext ctx, Rectangle area)
        {
            if (Pointer is not { } pointer)
                return;

            var tokens = ThemeManager.Current;
            float fontSize = tokens.FontSizeSm;
            int captionWidth = Caption is null
                ? 0
                : (int)MathF.Ceiling(MathF.Min(ThemeRenderer.MeasureText(ctx, Caption, fontSize).Width, AdornerMaxCaptionWidth));
            int padding = tokens.SpacingSm;
            int width = padding + AdornerIconSize + (Caption is null ? 0 : tokens.SpacingXs + captionWidth) + padding;
            int height = tokens.ControlHeightSm;
            var bounds = AdornerBounds(pointer, width, height, area.Width, area.Height);

            foreach (var shadow in tokens.Raise2.Span)
                ctx.DrawBoxShadow(bounds.X, bounds.Y, bounds.Width, bounds.Height, tokens.RadiusMd, shadow);
            ctx.FillRoundedRectWithBorder(
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                tokens.RadiusMd,
                tokens.SurfaceOverlay,
                tokens.Border
            );

            var (glyph, glyphColor) = Effect switch
            {
                DragEffects.Copy => (IconKind.Plus, tokens.Foreground),
                DragEffects.Move => (IconKind.MoveRight, tokens.Foreground),
                DragEffects.Link => (IconKind.Link, tokens.Foreground),
                _ => (IconKind.Ban, tokens.Destructive.Base),
            };
            IconPainter.Stroke(
                ctx,
                glyph,
                bounds.X + padding,
                bounds.Y + (height - AdornerIconSize) / 2f,
                AdornerIconSize,
                glyphColor
            );

            if (Caption is not null)
            {
                ThemeRenderer.DrawText(
                    ctx,
                    Caption,
                    Effect == DragEffects.None ? tokens.ForegroundMuted : tokens.Foreground,
                    bounds.X + padding + AdornerIconSize + tokens.SpacingXs,
                    bounds.Y,
                    captionWidth,
                    height,
                    fontSize,
                    vAlign: 1,
                    trim: true
                );
            }
        }
    }
}
