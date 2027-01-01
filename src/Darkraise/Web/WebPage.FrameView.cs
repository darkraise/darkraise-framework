using System.Numerics;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// Frames in the page's view: their size and place, the time they get, their items in the page's list, and the user's input
// and focus. The page's own frame stays without them; only the list a host gets has them.
public sealed partial class WebPage
{
    // How far from the view a lazy frame is loaded, as an image is.
    private const float LazyFrameMargin = 1250;

    // The size of a frame without a box, which its scripts read as 0; a page always has a size.
    private const float NoSize = 0.01f;

    // How long the frames work in one update before the host has its turn, as a part of the time one layout may take.
    private const int FrameTurn = 4;

    // The same for frames whose markup is read meanwhile, of which a page may have many at once.
    private static readonly TimeSpan OpeningTurn = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan HeldFrames = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MostOfFrames = TimeSpan.FromSeconds(8);

    // What all frames of the window take of the time, measured as a page's scripts are.
    private readonly ScriptPace _framesPace = new();
    private TimeSpan? _framesDue;

    // The frame the pointer is over, and the one a button went down in, which has the pointer until it is up.
    private PageFrame? _pointerFrame;
    private PageFrame? _pressFrame;

    private sealed class DisplayListPart
    {
        public DisplayList? List { get; set; }

        // Where its content box is in the page, before what transforms do to it.
        public DisplayRect Box { get; set; }

        public void Clear() => List = null;
    }

    private bool IsAnyBusy => IsBusy || (_current?.Frames.Exists(frame => frame.Page.IsAnyBusy) ?? false);

    // Whether a script of any page of the window waits in a message box.
    private bool IsTreeBusy => Root.IsAnyBusy;

    /// <summary>Gets whether images of the page or its frames are still decoded, or fonts of their text still read.</summary>
    public bool IsDecoding
    {
        get
        {
            CheckAccess();
            return _current is { } page
                && (page.Images.IsDecoding || page.Fonts.IsLoading || page.Frames.Exists(frame => frame.Page.IsDecoding));
        }
    }

    private DisplayList? WithFrames(DisplayList? frame)
    {
        if (_current is not { Frames.Count: > 0 } page)
            return frame;
        bool changed = UpdateFrames(page);
        if (!IsLive(page) || _frame is not { } own || frame is null && !changed)
            return null;
        return WithViews(page, own);
    }

    // What the frames show at the time, in the place of their boxes: of the page's view or its printed pages.
    private DisplayList WithViews(Load page, DisplayList list)
    {
        double pixels = _zoom * _deviceScale;
        return list.Rewrite(item =>
            item is not FrameItem box ? null
            : page.FrameOf(box.Element) is { View.List: { } view } ? ItemsOf(box, view, pixels)
            : []
        );
    }

    private static List<DisplayItem> ItemsOf(FrameItem box, DisplayList list, double pixels)
    {
        float x = (float)(Math.Round(box.Bounds.X * pixels) / pixels);
        float y = (float)(Math.Round(box.Bounds.Y * pixels) / pixels);
        var items = new List<DisplayItem>(list.Items.Count + 4)
        {
            new PushScrollItem(
                box.Element,
                box.Bounds,
                box.Radii,
                list.ScrollX,
                list.ScrollY,
                list.ScrollWidth,
                list.ScrollHeight
            )
            {
                UsesDarkScheme = list.UsesDarkScheme,
            },
            new PushTransformItem(box.Element, Matrix3x2.CreateTranslation(x, y)),
        };
        // The page around it shows through, unless the two are of different schemes (CSS Color Adjust 1 §2.4).
        bool hasCanvas = list.Items is [FillItem { Element: null }, ..] && list.UsesDarkScheme != box.UsesDarkScheme;
        items.AddRange(hasCanvas ? list.Items : list.Items.Skip(1));
        items.Add(PopItem.Instance);
        items.Add(PopItem.Instance);
        return items;
    }

    // Brings the frames up to date one after the other, for a part of the time; whether one shows something else now.
    private bool UpdateFrames(Load page)
    {
        TimeSpan start = _host.Now;
        bool counts = _place is null;
        if (counts && _framesPace.IsHeld(start) && start < _framesDue)
            return false;
        _framesDue = counts && _framesPace.IsHeld(start) ? start + HeldFrames : null;
        bool changed = false;
        TimeSpan turn = _options.Limits.LayoutTimeout / FrameTurn;
        PageFrame[] frames = [.. page.Frames];
        int first = page.NextFrame < frames.Length ? page.NextFrame : 0;
        page.NextFrame = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            int at = (first + i) % frames.Length;
            PageFrame frame = frames[at];
            if (frame.IsGone)
                continue;
            TimeSpan before = _host.Now;
            if (frame.IsDue && turn > OpeningTurn)
                turn = OpeningTurn;
            changed |= Refresh(page, frame);
            if (!IsLive(page))
                return false;
            TimeSpan now = _host.Now;
            if (counts)
            {
                frame.Used += now - before;
                _framesPace.Add(now, now - before, timedOut: false);
                if (_framesPace.Used(now) >= MostOfFrames && page.Frames.MaxBy(one => one.Used) is { } slowest)
                {
                    slowest.Used = TimeSpan.Zero;
                    Refuse(slowest, "It stopped: the frames of the page took more than their part of the time.");
                    changed = true;
                }
            }
            if (now - start > turn && i + 1 < frames.Length)
            {
                page.NextFrame = (at + 1) % frames.Length;
                _framesDue ??= now;
                break;
            }
        }
        return changed;
    }

    private bool Refresh(Load page, PageFrame frame)
    {
        if (_layoutStopped is null)
            Place(page, frame);
        if (frame is { IsDue: true, IsGone: false })
            Open(page, frame);
        if (IsLive(page) && frame is { OwesLoad: true, IsGone: false })
            TellLoaded(page, frame);
        if (!IsLive(page))
            return false;
        // Also of a page that shows nothing new: the frame would ask for a turn without end.
        if (RefuseFull(frame))
            return true;
        if (_layoutStopped is not null)
            return false;
        WebPage shown = frame.Shown;
        DisplayList? list = shown.Update();
        if (ReferenceEquals(shown, frame.Page) && shown.HasStopped && !frame.IsGone)
        {
            Refuse(frame, "It stopped: it took too long to lay out.");
            return true;
        }
        if (RefuseFull(frame))
            return true;
        if (list is null && (shown._current is not null || frame.View.List is null))
            return false;
        frame.View.List = list;
        return true;
    }

    // What a frame's scripts hold is free for the other frames once it is gone.
    private bool RefuseFull(PageFrame frame)
    {
        if (frame is not { IsGone: false, Page.FullEngine.StoppedBy.Message: var full })
            return false;
        Refuse(frame, $"It stopped: {full}.");
        return true;
    }

    // The page's engine when it was stopped for its memory.
    private ScriptEngine? FullEngine =>
        _current is { IsBlank: false, Scripting.Engine: var own } && own is { Realm.Heap.IsFull: true } engine ? engine : null;

    // A frame's page is about to run its scripts, which ask for its size, and the page around it has not come to it yet.
    private void PlaceOnce(PageFrame frame)
    {
        if (frame.IsPlaced || frame.IsGone || _current is not { } page || IsTreeBusy)
            return;
        LayOut(page);
        if (IsLive(page) && !frame.IsGone && _layoutStopped is null)
            Place(page, frame);
    }

    // Gives a frame the size of its content box and what else it has from the page.
    private void Place(Load page, PageFrame frame)
    {
        DisplayRect box = default;
        bool isNear = false;
        if (_layout is { } layout && layout.BoxOf(frame.Element) is { } laid && ContentOf(layout, frame.Element) is { } content)
        {
            box = content with { Width = MathF.Round(laid.ContentWidth), Height = MathF.Round(laid.ContentHeight) };
            isNear =
                box.X <= layout.ViewportWidth + LazyFrameMargin
                && box.Right >= -LazyFrameMargin
                && box.Y <= layout.ViewportHeight + LazyFrameMargin
                && box.Bottom >= -LazyFrameMargin;
        }
        frame.IsPlaced = true;
        if ((box.X, box.Y) != (frame.View.Box.X, frame.View.Box.Y))
            frame.Page.EditorMoved();
        frame.View.Box = box;
        frame.Shown.TakeFind(box is { Width: > 0, Height: > 0 } ? _find : null);
        frame.Shown.TakeView(this, Math.Max(box.Width, NoSize) * _zoom, Math.Max(box.Height, NoSize) * _zoom);
        if (frame.IsWaiting && isNear)
            Open(page, frame);
    }

    private void TakeView(WebPage around, double width, double height)
    {
        _selectionColor = around._selectionColor;
        if (
            (width, height, around._deviceScale, around._zoom) == (_viewWidth, _viewHeight, _deviceScale, _zoom)
            && (around._colorScheme, around._prefersReducedMotion) == (_colorScheme, _prefersReducedMotion)
        )
            return;
        bool wasUnsized = (_viewWidth < 1 || _viewHeight < 1) && width >= 1 && height >= 1;
        (_viewWidth, _viewHeight, _deviceScale, _zoom) = (width, height, around._deviceScale, around._zoom);
        (_colorScheme, _prefersReducedMotion) = (around._colorScheme, around._prefersReducedMotion);
        if (wasUnsized)
            ResumeUnsized();
        ApplyMedia();
    }

    // An element's content box, where the page would lay it without transforms.
    private static DisplayRect? ContentOf(DocumentLayout layout, HtmlElement element) =>
        layout.UntransformedBox(element) is { } border && layout.BoxOf(element) is { } box
            ? new DisplayRect(border.X + box.ContentLeft, border.Y + box.ContentTop, box.ContentWidth, box.ContentHeight)
            : null;

    private TimeSpan? WakeOfFrames(TimeSpan? next)
    {
        if (_current is not { Frames.Count: > 0 } page)
            return next;
        // Frames that had their part of the time wait, whatever they have to do.
        if (_framesDue is { } own)
            return next <= own ? next : own;
        if (page.Frames.Exists(frame => frame.IsDue || frame.OwesLoad || frame.Page.FullEngine is not null))
            return _host.Now;
        if (_layoutStopped is not null)
            return next;
        TimeSpan? due = null;
        foreach (PageFrame frame in page.Frames)
        {
            WebPage shown = frame.Shown;
            if (shown.NextWake is { } wake && !(due <= wake))
                due = wake;
            if (shown._current?.Images.NextFrameAt is { } image && !(due <= image))
                due = image;
        }
        return due is null || next <= due ? next : due;
    }

    // Input.

    // The frame that has the focus with the element that shows it.
    private PageFrame? FocusedFrame =>
        _focused is { } focused && _current?.FrameOf(focused) is { Notice: null } frame ? frame : null;

    // Whether keys come to this page or one in it: every page around it has its focus on the frame.
    private bool HasFocusPath => _place is not { } place || place.Owner._focused == place.Element && place.Owner.HasFocusPath;

    private static WebPointerEvent At(PageFrame frame, WebPointerEvent pointer, Vector2 local) =>
        pointer with
        {
            X = local.X - frame.View.Box.X,
            Y = local.Y - frame.View.Box.Y,
        };

    // The frame's part of the pointer: null when it is the page's own.
    private bool? PointInFrame(Load page, DisplayList list, WebPointerEvent pointer)
    {
        if (page.Frames.Count == 0 || _layout is not { } layout)
            return null;
        if (pointer.Action == WebPointerAction.Leave)
        {
            LeaveFrame();
            return null;
        }
        PageFrame? frame = _pressFrame;
        if (frame is null && _buttons == 0 && list.HitTest(pointer.X, pointer.Y, IsOutOfReach) is { } hit)
        {
            frame = page.FrameOf(hit);
            if (frame is { Notice: not null, View.List: null } || frame is not null && !IsInside(frame))
                frame = null;
        }
        if (!ReferenceEquals(frame, _pointerFrame))
        {
            LeaveFrame();
            if (frame is not null)
            {
                PointAt(page, frame.Element, pointer);
                if (!IsLive(page) || frame.IsGone)
                    return true;
                (_hit, _pointer) = (frame.Element, (pointer.X, pointer.Y));
            }
            _pointerFrame = frame;
        }
        if (frame is null)
            return null;
        if (pointer.Action == WebPointerAction.Down)
        {
            _pressFrame = frame;
            if (frame.Notice is null)
                FocusByPointer(frame.Element);
            if (!IsLive(page) || frame.IsGone)
                return true;
        }
        else if (pointer.Action is WebPointerAction.Up or WebPointerAction.Cancel)
            _pressFrame = null;
        _pointer = (pointer.X, pointer.Y);
        bool used = frame.Shown.DispatchPointer(At(frame, pointer, InBoxOf(frame.Element, pointer.X, pointer.Y)));
        if (!frame.IsGone)
            _cursor = frame.Shown._cursor;
        // What the frame does not scroll the page around it does.
        if (!used && pointer.Action == WebPointerAction.Wheel && (pointer.Modifiers & WebModifiers.Control) == 0 && IsLive(page))
            return Wheel(frame.Element, pointer.DeltaX, pointer.DeltaY);
        return used;

        bool IsInside(PageFrame one)
        {
            Vector2 local = InBoxOf(one.Element, pointer.X, pointer.Y);
            DisplayRect box = one.View.Box;
            return local.X >= box.X && local.X < box.Right && local.Y >= box.Y && local.Y < box.Bottom;
        }
    }

    private void LeaveFrame()
    {
        if (_pointerFrame is not { } frame)
            return;
        _pointerFrame = null;
        frame.Shown.DispatchPointer(new WebPointerEvent(WebPointerAction.Leave, 0, 0));
    }

    // Keys go to the frame that has the focus; Tab at its end goes on in the page around it, and so do the keys that scroll.
    private bool? KeyInFrame(WebKeyEvent key)
    {
        if (FocusedFrame is not { } frame)
            return null;
        if (frame.Page.DispatchKey(key))
            return true;
        if (_current is null)
            return true;
        bool shift = (key.Modifiers & WebModifiers.Shift) != 0;
        if ((key.Modifiers & ~WebModifiers.Shift) != WebModifiers.None)
            return false;
        return key.Key == "Tab" ? MoveFocus(shift) : ScrollKey(key.Key, shift);
    }

    // Tab came to an iframe: it goes on to what its page has first or, backwards, last.
    private void EnterFrame(bool backwards)
    {
        if (FocusedFrame is not { } frame)
            return;
        frame.Page._start = null;
        frame.Page.MoveFocus(backwards);
    }

    private void LoseFocus()
    {
        FocusedFrame?.Page.LoseFocus();
        Focus(null, visible: false, byKey: false);
    }

    // A script of the frame moves its focus: the window's follows it only when it is there already, or when the user acted in
    // the frame or it is of the page's own origin. No other frame takes the keys away from what the user types into.
    private void TakeFocus(Load page)
    {
        if (_place is not { } place || HasFocusPath || !(HasActivation || IsOfRootOrigin(page)))
            return;
        WebPage around = place.Owner;
        if (around._current is not { } shown || !around.IsFocusable(place.Element))
            return;
        around.Focus(place.Element, visible: false, byKey: false);
        if (around.IsLive(shown))
            around.TakeFocus(shown);
    }

    // The page that a field a host holds belongs to.
    private WebPage PageOf(FormFieldState field)
    {
        if (!IsCurrent(field))
            foreach (PageFrame frame in _current?.Frames ?? [])
                if (frame.Page.PageOf(field) is { } page && page.IsCurrent(field))
                    return page;
        return this;
    }

    // The host's editor lies over the page, so it is told again where the field is now.
    private void EditorMoved()
    {
        _editorStale = true;
        FocusedFrame?.Page.EditorMoved();
    }

    // A rectangle of a frame in the page; null when a transform turns or scales it.
    private DisplayRect? FromFrame(PageFrame frame, DisplayRect rect)
    {
        if (_layout is not { } layout)
            return null;
        Matrix3x2 matrix = TextPlaces.MatrixOf(layout, frame.Element);
        const float close = 1e-4f;
        if (
            Math.Abs(matrix.M11 - 1) > close
            || Math.Abs(matrix.M22 - 1) > close
            || Math.Abs(matrix.M12) > close
            || Math.Abs(matrix.M21) > close
        )
            return null;
        DisplayRect box = frame.View.Box;
        return rect with { X = rect.X + box.X + matrix.M31, Y = rect.Y + box.Y + matrix.M32 };
    }

    // The host's editor and lists over a field of a frame, in the coordinates of the page around it.
    private sealed class FrameEditor(PageFrame frame) : IFieldEditorHost
    {
        private IFieldEditorHost Outer => frame.Owner._options.FieldEditor!;

        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
        {
            DisplayRect? bounds = frame.Owner.FromFrame(frame, placement.Bounds);
            Outer.OpenEditor(
                field,
                placement with
                {
                    Bounds = bounds ?? placement.Bounds,
                    IsHidden = placement.IsHidden || !(bounds is { } seen && IsSeen(seen)),
                }
            );
        }

        // Elsewhere it would lie over what covers the frame or cuts it off, or over the page around it.
        private bool IsSeen(DisplayRect bounds) =>
            frame.Owner._frame is { } shown
            && bounds.X >= 0
            && bounds.Y >= 0
            && bounds.Right <= shown.Width
            && bounds.Bottom <= shown.Height
            && shown.ShowsWhole(frame.Element, bounds);

        public void CloseEditor(FormFieldState field) => Outer.CloseEditor(field);

        public bool ScrollEditor(FormFieldState field, float deltaX, float deltaY) => Outer.ScrollEditor(field, deltaX, deltaY);

        public void OpenOptions(FormFieldState field, DisplayRect bounds)
        {
            if (frame.Owner.FromFrame(frame, bounds) is { } there && IsSeen(there))
                Outer.OpenOptions(field, there);
        }
    }
}
