using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What the page tells its scripts (D11): pointer and key events, clicks with what they activate, forms, and the offsets
// scroll events come from. And what waits while a script runs (D10): input, and a load that would replace the page.
public sealed partial class WebPage
{
    // The engine of the document loaded last: a load completes between tasks, so no other can be running.
    private ScriptEngine? _engine;

    // What waits for the running script to end: input, with the page it was made on and when, and (no page) a finished load.
    private readonly record struct Held(Load? Page, Action Run, bool IsMove, TimeSpan At);

    private readonly LinkedList<Held> _held = new();
    private bool _heldPosted;

    // When the held input that runs now was made.
    private TimeSpan? _inputAt;

    // The pointer's last place in the view, the element told of it, the buttons down, the element that captured it for the
    // events to come, and the one that was told so and has not lost it yet.
    private (float X, float Y)? _pointer;
    private HtmlElement? _over;

    // It holds what was, which a script took out: nothing hears that the pointer left that, as in Chrome.
    private bool _overIsGone;

    // What the pointer event under way goes to and what is under the pointer: once a listener took one of them out of the
    // document, what held it, where the events still to come go.
    private HtmlElement? _target;
    private HtmlElement? _hit;
    private int _buttons;
    private int _pressCount;
    private bool _mouseBlocked;
    private HtmlElement? _capture;
    private HtmlElement? _captured;

    // A key whose keydown a script cancelled types no text.
    private bool _textBlocked;

    private HtmlElement? _submitting;

    // The offsets the last scroll events told of.
    private (float X, float Y) _toldScroll;
    private readonly Dictionary<HtmlElement, (float X, float Y)> _toldScrolls = new(ReferenceEqualityComparer.Instance);

    // A script is running: it waits in the host's message box, or it called the host, which now calls the page.
    private bool IsBusy => _engine is { IsBusy: true };

    // Whether an input has to wait for the running script to end. What waited comes first.
    private bool Hold(Action action, bool isMove = false)
    {
        if (!IsBusy)
        {
            RunHeld();
            return false;
        }
        // Input on a page that is gone by now is nobody's.
        if (_current is not { } page)
            return true;
        var held = new Held(page, action, isMove, _host.Now);
        if (isMove && _held.Last is { Value.IsMove: true } last)
            last.Value = held;
        else
            _held.AddLast(held);
        return true;
    }

    private bool HoldLoad(Action complete)
    {
        if (IsBusy)
            _held.AddLast(new Held(null, complete, IsMove: false, TimeSpan.Zero));
        else
            RunHeld();
        return _held.Count > 0;
    }

    private void PostHeld()
    {
        if (_heldPosted || _held.Count == 0)
            return;
        _heldPosted = true;
        _host.Post(() =>
        {
            _heldPosted = false;
            RunHeld();
        });
    }

    // Input whose page was replaced or taken away while it waited is dropped: the next page is not what the user acted on.
    private void RunHeld()
    {
        while (!_disposed && !IsBusy && Environment.CurrentManagedThreadId == _ownerThread && _held.First is { } next)
        {
            _held.RemoveFirst();
            (Load? page, Action run, _, TimeSpan at) = next.Value;
            if (page is not null && !IsLive(page))
                continue;
            _inputAt = page is null ? null : at;
            try
            {
                if (page is null)
                    run();
                else
                    Handle(() =>
                    {
                        run();
                        return true;
                    });
            }
            finally
            {
                _inputAt = null;
            }
        }
    }

    private bool IsLive(Load page) => ReferenceEquals(_current, page);

    private static bool Fire(
        Load page,
        HtmlNode? target,
        EventInterface kind,
        string type,
        bool bubbles = true,
        bool cancelable = false
    ) => page.Scripting?.Dom.Fire(target, kind, type, bubbles, cancelable) ?? true;

    private bool FirePointer(
        Load page,
        HtmlNode? target,
        string type,
        in WebPointerEvent pointer,
        HtmlElement? related = null,
        bool bubbles = true,
        int detail = 0
    )
    {
        if (target is null || page.Scripting is not { Dom: { } dom } || !dom.Hears(target, type))
            return true;
        bool tellsOfCapture = type is "gotpointercapture" or "lostpointercapture";
        bool isPointer =
            tellsOfCapture || type is "click" or "contextmenu" || type.StartsWith("pointer", StringComparison.Ordinal);
        EventInterface kind =
            isPointer ? EventInterface.Pointer
            : type == "wheel" ? EventInterface.Wheel
            : EventInterface.Mouse;
        DomEvent e = dom.Make(kind, type, bubbles, cancelable: bubbles && !tellsOfCapture && type != "pointercancel");
        SetModifiers(e, pointer.Modifiers);
        bool isMove = pointer.Action is WebPointerAction.Move or WebPointerAction.Leave;
        (string, JsValue)[] values =
        [
            ("clientX", pointer.X),
            ("clientY", pointer.Y),
            ("screenX", pointer.X),
            ("screenY", pointer.Y),
            ("button", isMove ? (tellsOfCapture || type == "pointermove" ? -1 : 0) : ButtonNumber(pointer.Button)),
            ("buttons", _buttons),
            ("detail", detail),
            ("relatedTarget", dom.Wrap(related)),
        ];
        foreach ((string name, JsValue value) in values)
            e.Set(name, value);
        if (isMove && _pointer is { } from)
        {
            e.Set("movementX", pointer.X - from.X);
            e.Set("movementY", pointer.Y - from.Y);
        }
        if (isPointer)
        {
            e.Set("pointerId", DomBindings.PointerId);
            e.Set("pointerType", "mouse");
            e.Set("isPrimary", type != "click");
            e.Set("pressure", _buttons != 0 ? 0.5 : 0);
        }
        else if (type == "wheel")
        {
            e.Set("deltaX", pointer.DeltaX);
            e.Set("deltaY", pointer.DeltaY);
        }
        return dom.Dispatch(e, target);
    }

    private static int ButtonNumber(WebPointerButton button) =>
        button switch
        {
            WebPointerButton.Middle => 1,
            WebPointerButton.Secondary => 2,
            _ => 0,
        };

    private static int ButtonMask(WebPointerButton button) =>
        button switch
        {
            WebPointerButton.Primary => 1,
            WebPointerButton.Secondary => 2,
            WebPointerButton.Middle => 4,
            _ => 0,
        };

    private static void SetModifiers(DomEvent e, WebModifiers modifiers)
    {
        e.Set("ctrlKey", (modifiers & WebModifiers.Control) != 0);
        e.Set("shiftKey", (modifiers & WebModifiers.Shift) != 0);
        e.Set("altKey", (modifiers & WebModifiers.Alt) != 0);
        e.Set("metaKey", (modifiers & WebModifiers.Meta) != 0);
    }

    // Before an event of the pointer, the element that no longer captures it is told, and then the one that does now (Pointer
    // Events 3 §4.1.3.2): what a script asks for counts from the next event on.
    private void SettleCapture(Load page, in WebPointerEvent pointer)
    {
        if (ReferenceEquals(_captured, _capture))
            return;
        if (_captured is { } lost)
        {
            _captured = null;
            bool isGone = DomBindings.RootOf(lost) is not HtmlDocument;
            FirePointer(page, isGone ? page.Document : lost, "lostpointercapture", pointer);
        }
        if (!IsLive(page) || _capture is not { } got)
            return;
        _captured = got;
        FirePointer(page, got, "gotpointercapture", pointer);
    }

    // Moves :hover and tells the elements the pointer left and reached, as Chrome orders it: the pointer events before the
    // mouse's, each leaving from the inside out and entering from the outside in.
    private void PointAt(Load page, HtmlElement? now, in WebPointerEvent pointer)
    {
        page.Styles.SetHovered(now, ControlsAround(now));
        HtmlElement? old = _over;
        bool isGone = _overIsGone;
        _overIsGone = false;
        if (ReferenceEquals(old, now) && !isGone)
            return;
        _over = now;
        if (page.Scripting is not { Dom: { } dom })
            return;
        foreach (string device in (ReadOnlySpan<string>)["pointer", "mouse"])
        {
            if (old is not null)
            {
                if (!isGone)
                    FirePointer(page, old, device + "out", pointer, now);
                if (dom.Hears(old, device + "leave"))
                    foreach (HtmlElement left in Outside(old, now))
                        FirePointer(page, left, device + "leave", pointer, now, bubbles: false);
            }
            if (now is not null)
            {
                FirePointer(page, now, device + "over", pointer, old);
                if (dom.Hears(now, device + "enter"))
                    foreach (HtmlElement entered in Enumerable.Reverse(Outside(now, old)))
                        FirePointer(page, entered, device + "enter", pointer, old, bubbles: false);
            }
        }
    }

    private static void SetActive(Load page, HtmlElement? element) => page.Styles.SetActive(element, ControlsAround(element));

    // No page has a use for more labels around one element, and each is searched for its control.
    private const int MaxLabels = 8;

    // The controls of the labels around an element, which are hovered and active with them.
    private static HtmlElement[] ControlsAround(HtmlElement? element)
    {
        List<HtmlElement>? controls = null;
        int labels = 0;
        for (HtmlElement? e = element; e is not null && labels < MaxLabels; e = e.ParentElement)
        {
            if (e.LocalName != "label")
                continue;
            labels++;
            if (DomBindings.ControlOf(e) is { } control)
                (controls ??= []).Add(control);
        }
        return controls is null ? [] : [.. controls];
    }

    // An element and its ancestors, the innermost first, up to the first that also holds the other one.
    private static List<HtmlElement> Outside(HtmlElement element, HtmlElement? other)
    {
        var holders = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        for (HtmlElement? e = other; e is not null; e = e.ParentElement)
            holders.Add(e);
        var outside = new List<HtmlElement>();
        for (HtmlElement? e = element; e is not null && !holders.Contains(e); e = e.ParentElement)
            outside.Add(e);
        return outside;
    }

    // The page moved or changed under a pointer that stands still: what is there now is hovered, before the frame is shown.
    // Whether the layout is out of date by it.
    private bool FollowPointer(Load page, DisplayList frame)
    {
        if (_pointer is not { } at || _capture is not null)
            return false;
        HtmlElement? hit = frame.HitTest(at.X, at.Y, IsOutOfReach);
        if (ReferenceEquals(hit, _over) && !_overIsGone)
            return false;
        _cursor = CursorAt(hit, at.X, at.Y);
        PointAt(page, hit, new WebPointerEvent(WebPointerAction.Move, at.X, at.Y));
        return IsLive(page) && IsLayoutStale(page);
    }

    private bool FireKey(Load page, string type, in WebKeyEvent key)
    {
        HtmlElement? target = _focused ?? page.Document.Body ?? page.Document.DocumentElement;
        if (page.Scripting is not { Dom: { } dom } || !dom.Hears(target, type))
            return true;
        DomEvent e = dom.Make(EventInterface.Keyboard, type, bubbles: true, cancelable: true);
        SetModifiers(e, key.Modifiers);
        e.Set("key", key.Key);
        e.Set("code", key.Code ?? WebKeyEvent.CodeOf(key.Key));
        e.Set("keyCode", key.KeyCode ?? WebKeyEvent.LegacyCodeOf(key.Key));
        e.Set("repeat", key.IsRepeat);
        return dom.Dispatch(e, target);
    }

    // Clicks.

    // Where a click comes from: the pointer event it follows (none for a key or a script) and which of a double or triple
    // click it is, whether a script made it, whether a link opens in a new window, whether a label passed it on, and whether
    // the user clicked where text can be selected.
    private readonly record struct ClickSource(
        WebPointerEvent? Pointer,
        int Detail = 0,
        bool ByScript = false,
        bool NewWindow = false,
        bool ViaLabel = false,
        bool OnText = false
    );

    // What a click is about to activate, with the checkedness it changed beforehand.
    private sealed class ClickActivation(HtmlElement element)
    {
        public HtmlElement Element { get; } = element;

        public FormFieldState? Field { get; init; }

        public bool Changed { get; set; }

        public bool WasChecked { get; set; }

        public bool WasIndeterminate { get; init; }

        public FormFieldState? Unchecked { get; set; }
    }

    // The user's click, or one that stands for it (a key, a label's).
    private bool Click(Load page, HtmlElement target, ClickSource source, bool activates = true) =>
        Click(page, target, () => FireClick(page, target, source), source, activates);

    private bool FireClick(Load page, HtmlElement target, ClickSource source)
    {
        if (source.Pointer is { } pointer)
            return FirePointer(page, target, "click", pointer, detail: source.Detail);
        if (page.Scripting is not { Dom: { } dom } || !dom.Hears(target, "click"))
            return true;
        DomEvent e = dom.Make(EventInterface.Pointer, "click", bubbles: true, cancelable: true);
        e.Set("pointerId", -1);
        return dom.Dispatch(e, target);
    }

    // A click: a checkbox or radio button changes first, so that the event's listeners see it, and changes back when one
    // cancels the event; whatever else the nearest element that can be activated does follows the event (DOM §2.9).
    private bool Click(Load page, HtmlElement target, Func<bool> dispatch, ClickSource source, bool activates = true)
    {
        ClickActivation? activation = activates ? BeforeClick(target, source.ViaLabel) : null;
        bool goes = dispatch();
        if (activation is null || !IsLive(page))
            return goes;
        if (goes)
            Activate(page, activation, source);
        else
            Undo(activation);
        return goes;
    }

    // A click a label passed on goes to no further label: a page can chain any number of them. Neither does one on what the
    // user acts on in the label itself.
    private ClickActivation? BeforeClick(HtmlElement target, bool viaLabel)
    {
        for (HtmlElement? e = target; e is not null; e = e.ParentElement)
        {
            viaLabel |=
                e.LocalName is "details" or "iframe" or "embed" or "object"
                || e.LocalName is "video" or "audio" && e.HasAttribute("controls");
            if (e.LocalName is "a" or "area" && e.HasAttribute("href"))
                return new ClickActivation(e);
            if (IsDisabledControl(e))
                return null;
            if (FieldOf(e) is { } field)
            {
                var activation = new ClickActivation(e)
                {
                    Field = field,
                    WasChecked = field.IsChecked,
                    WasIndeterminate = field.IsIndeterminate,
                };
                if (field.Kind == FormFieldKind.CheckBox || field.Kind == FormFieldKind.Radio && !field.IsChecked)
                {
                    if (field.Kind == FormFieldKind.CheckBox)
                        SetIndeterminate(field, false);
                    else
                        foreach (FormFieldState other in Group(field))
                            if (other != field && other.IsChecked)
                            {
                                activation.Unchecked = other;
                                SetChecked(other, false);
                            }
                    SetChecked(field, !field.IsChecked);
                    activation.Changed = true;
                }
                return activation;
            }
            if (e.LocalName == "label")
                return viaLabel ? null : new ClickActivation(e);
            if (IsSummary(e) || IsButton(e))
                return new ClickActivation(e);
        }
        return null;
    }

    private void Undo(ClickActivation activation)
    {
        if (!activation.Changed)
            return;
        SetChecked(activation.Field!, activation.WasChecked);
        SetIndeterminate(activation.Field!, activation.WasIndeterminate);
        if (activation.Unchecked is { } other)
            SetChecked(other, true);
    }

    private static bool IsButton(HtmlElement e) =>
        e.LocalName == "button" || e.LocalName == "input" && ReplacedLayout.ButtonLabel(e) is not null;

    private static bool IsDisabledControl(HtmlElement e) => FormStates.CanBeDisabled(e) && FormStates.IsDisabled(e);

    // Whether an element is a disabled control or in one, which the mouse neither presses nor clicks. Of a disabled fieldset
    // only the controls are.
    private static bool InDisabledControl(HtmlElement? element)
    {
        for (HtmlElement? e = element; e is not null; e = e.ParentElement)
            if (e.LocalName != "fieldset" && IsDisabledControl(e))
                return true;
        return false;
    }

    // An element's activation behaviour: a link navigates, a checkbox or radio button tells of its change, a summary toggles
    // its details, a label clicks its control, a button submits or resets its form.
    private void Activate(Load page, ClickActivation activation, ClickSource source)
    {
        HtmlElement e = activation.Element;
        if (activation.Field is { } field)
        {
            if (activation.Changed)
                Changed(field, change: true);
        }
        else if (e.LocalName is "a" or "area")
        {
            string href = e.GetAttributeValue("href") ?? "";
            if (Downloads(page, e, source.ByScript))
                return;
            if (source.ByScript)
                NavigateFromScript(page, href, link: e);
            else
                Navigate(href, source.NewWindow || OpensWindow(page, e), e);
        }
        else if (IsSummary(e))
        {
            HtmlElement details = e.ParentElement!;
            if (details.HasAttribute("open"))
                details.RemoveAttribute("open");
            else
            {
                details.SetAttribute("open", "");
                // The page hears of attributes through its scripts' document only.
                if (page.Scripting is null)
                    DetailsOpened(details);
            }
        }
        else if (e.LocalName == "label")
            ActivateLabel(page, e, source);
        else if (IsButton(e))
        {
            string type = e.LocalName == "button" ? DomBindings.ButtonType(e) : DomBindings.InputType(e);
            if (DomBindings.FormOf(e) is not { } form || type == "button")
                Invoke(page, e);
            else if (type == "reset")
                Reset(page, form);
            // A button of a command that does not say it submits does neither.
            else if (e.HasAttribute("type") || !e.HasAttribute("commandfor") && !e.HasAttribute("command"))
                Submit(page, form, e, source.ByScript);
        }
    }

    private void ActivateLabel(Load page, HtmlElement label, ClickSource source)
    {
        if (DomBindings.ControlOf(label) is not { } control)
            return;
        // As in Chrome: text selected in the label keeps the focus from the control, which would take the selection. After a
        // drag or a Shift click the control hears of no click either; those of a double click reach it.
        bool selected =
            source.OnText
            && (
                _selection is { IsEmpty: false } selection && selection.IsSelectable(label)
                || FocusedField is { IsText: true } field && field.SelectionStart != field.SelectionEnd
            );
        if (selected && source.Detail <= 1)
            return;
        if (!selected && IsFocusable(control))
            FocusByPointer(control);
        if (IsLive(page) && !IsDisabledControl(control))
            Click(page, control, source with { ViaLabel = true });
    }

    // Forms.

    // Submits a form to its scripts: it is not sent (D11), which is reported unless one of them took the event.
    private void Submit(Load page, HtmlElement form, HtmlElement? submitter, bool byScript)
    {
        if (ReferenceEquals(_submitting, form))
            return;
        HtmlElement? outer = _submitting;
        _submitting = form;
        try
        {
            if (!MaySubmit(page, form, submitter))
                return;
            if (page.Scripting is { Dom: { } dom })
            {
                JsValue by = dom.Wrap(submitter);
                if (!dom.Fire(form, EventInterface.Submit, "submit", bubbles: true, cancelable: true, ("submitter", by)))
                    return;
            }
        }
        finally
        {
            _submitting = outer;
        }
        if (!IsLive(page))
            return;
        string method = submitter?.GetAttributeValue("formmethod") ?? form.GetAttributeValue("method") ?? "";
        if (method.Equals("dialog", StringComparison.OrdinalIgnoreCase) && DialogAround(form) is { } dialog)
        {
            CloseDialog(page, dialog, submitter?.GetAttributeValue("value"));
            return;
        }
        HtmlSourcePosition at = (submitter ?? form).SourcePosition;
        if (byScript)
            page.Runtime.Add(PageIssueKind.Html, ReportClassification.FormNotSent, page.LocationOf(at));
        else
            page.Add(at, PageIssueSeverity.NotShown, PageIssueKind.Html, ReportClassification.FormNotSent);
    }

    // Enter in a field clicks the form's first submit button; in a text field it also submits a form that has none and no
    // other text field.
    private void SubmitFrom(Load page, FormFieldState field)
    {
        if (DomBindings.FormOf(field.Element) is not { } form)
            return;
        int fields = 0;
        foreach (HtmlElement control in DomBindings.Controls(form).Cast<HtmlElement>())
        {
            string type =
                control.LocalName == "button" ? DomBindings.ButtonType(control)
                : control.LocalName == "input" ? DomBindings.InputType(control)
                : "";
            if (type == "submit")
            {
                if (!IsDisabledControl(control))
                    Click(page, control, new ClickSource(null));
                return;
            }
            if (control.LocalName == "input" && FieldOf(control) is { IsText: true })
                fields++;
        }
        if (field.IsText && fields <= 1)
            Submit(page, form, null, byScript: false);
    }

    private void Reset(Load page, HtmlElement form)
    {
        if (!Fire(page, form, EventInterface.Event, "reset", cancelable: true) || !IsLive(page))
            return;
        List<HtmlElement> controls = ControlsIn(form);
        foreach (HtmlElement control in controls)
            if (FieldOf(control) is { } field)
            {
                field.Reset();
                if (field.IsChecked)
                    RadioCame(control);
                page.Styles.CheckedStateChanged(control);
                FieldSetByScript(field, compares: false);
            }
            else if (control.LocalName == "output" && page.Scripting is { Dom: { } dom })
                dom.ResetOutput(control);
        CompareStates(page, controls);
    }

    // Scroll events.

    private bool HasScrolled =>
        _layout is not null
        && (_toldScroll != (_scrollX, _scrollY) || _scrolled.Any(s => _toldScrolls.GetValueOrDefault(s.Key) != s.Value));

    private List<HtmlElement?> TakeScrolled()
    {
        var scrolled = new List<HtmlElement?>();
        if (_layout is null)
            return scrolled;
        if (_toldScroll != (_scrollX, _scrollY))
        {
            _toldScroll = (_scrollX, _scrollY);
            scrolled.Add(null);
        }
        foreach ((HtmlElement element, (float X, float Y) offset) in _scrolled)
            if (_toldScrolls.GetValueOrDefault(element) != offset)
            {
                _toldScrolls[element] = offset;
                scrolled.Add(element);
            }
        if (_toldScrolls.Count > _scrolled.Count)
            foreach (HtmlElement gone in _toldScrolls.Keys.Where(element => !_scrolled.ContainsKey(element)).ToList())
                _toldScrolls.Remove(gone);
        return scrolled;
    }

    private void ClearEvents()
    {
        _pointer = null;
        _over = null;
        _overIsGone = false;
        _target = null;
        _hit = null;
        _buttons = 0;
        _mouseBlocked = false;
        _capture = null;
        _captured = null;
        _textBlocked = false;
        _toldScroll = default;
        _toldScrolls.Clear();
        _dialogs.Clear();
        _popovers.Clear();
        _openPopovers.Clear();
        _pressedPopover = null;
        _cancelSpent = false;
    }
}
