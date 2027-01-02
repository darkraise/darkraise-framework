using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What the page does for its scripts: user activation (HTML §6.4), messages and navigation they ask for, the state of the
// fields whose markup they change, and scrolling elements.
public sealed partial class WebPage
{
    // How long a click or a key press lets scripts navigate and write the clipboard.
    private static readonly TimeSpan ActivationLifetime = TimeSpan.FromSeconds(5);

    private static readonly CssProperty[] ScrollMargins = Sides("scroll-margin-");
    private static readonly CssProperty[] ScrollPaddings = Sides("scroll-padding-");

    private static CssProperty[] Sides(string name) =>
        [
            CssProperties.Find(name + "top")!,
            CssProperties.Find(name + "right")!,
            CssProperties.Find(name + "bottom")!,
            CssProperties.Find(name + "left")!,
        ];

    private TimeSpan? _activatedAt;

    // Where a script last asked to go: the page leaves once, when the script and the input it runs for have ended.
    private Departure? _leaving;
    private int _inputs;

    // As in Chrome, the focus shows unless the pointer was the last to give it and no key was pressed since.
    private bool _pointerFocused;
    private bool _keyPressed;

    private bool ShowsFocus => !_pointerFocused || _keyPressed;

    // How many messages a page shows before the user acts on it again: closing one is not acting on the page.
    private const int MaxAlerts = 10;

    private int _alertsShown;

    // The script waits until the user closes the message. The host's message box may run a message loop: what reaches the
    // page from there waits for the script to end (Hold), and the time counts against nobody.
    private T Show<T>(Load page, Func<T> message, T cancelled)
    {
        if (_isLeaving || Root._isAsked)
            return cancelled;
        if (RefusalOfMessage(page) is { } reason)
        {
            page.Runtime.Add(PageIssueKind.Script, $"A message of the page was not shown: {reason}.", page.FileName);
            return cancelled;
        }
        if (Root._alertsShown >= MaxAlerts)
        {
            page.Runtime.Add(
                PageIssueKind.Limit,
                $"The page showed {MaxAlerts} messages in a row: the rest are left out.",
                page.FileName
            );
            return cancelled;
        }
        Root._alertsShown++;
        TimeSpan start = _host.Now;
        T answer = Ask(message, cancelled);
        _engine?.Exclude(_host.Now - start);
        return answer;
    }

    private bool HasActivation => _activatedAt is { } at && _host.Now - at <= ActivationLifetime;

    // A trusted key press other than Escape or a modifier alone, a button going down or up.
    private void Activated(Load page, WebKeyEvent key)
    {
        if (!key.IsRepeat)
            Act = new UserAct();
        if (key.Key is not ("Escape" or "Shift" or "Control" or "Alt" or "Meta" or "AltGraph" or "CapsLock" or "Fn"))
            Activate();
        // The keys of a shortcut do not count.
        if (key.Key is "Control" or "Alt" or "Meta" or "AltGraph" || (key.Modifiers & ~WebModifiers.Shift) != WebModifiers.None)
            return;
        _keyPressed = true;
        if (_focused is { } focused)
            page.Styles.SetFocused(focused, visible: true);
    }

    private void Activated(WebPointerEvent pointer)
    {
        if (pointer.Action is WebPointerAction.Down)
            Act = new UserAct();
        if (pointer.Action is WebPointerAction.Down or WebPointerAction.Up)
            Activate();
    }

    private void FocusByPointer(HtmlElement? element)
    {
        if (element != _focused)
        {
            _keyPressed = false;
            _pointerFocused |= element is not null;
        }
        Focus(element, visible: false, byKey: false);
    }

    private void Activate()
    {
        _activatedAt = _inputAt ?? _host.Now;
        _alertsShown = 0;
        _printAsked = false;
        _cancelSpent = false;
        _place?.Owner.Activate();
        if (_current is not { } page)
            return;
        page.WasActivated = true;
        if (_history.SetSkipped(page.Entry.Document, false))
            HistoryMoved();
    }

    // Runs an input to its end: what it activates may lead elsewhere than its listeners asked, and the last one counts.
    private bool Handle(Func<bool> input)
    {
        bool result;
        _inputs++;
        try
        {
            result = input();
        }
        finally
        {
            _inputs--;
        }
        Leave();
        return result;
    }

    private void Leave()
    {
        if (_inputs > 0 || _isLeaving)
            return;
        AskHost();
        TellHistory();
        if (_leaving is not { } leaving)
            return;
        _leaving = null;
        if (!IsLive(leaving.Page) || !leaving.IsUsers && IsUserLeaving)
            return;
        bool isUsers = leaving.IsUsers || HasActivation;
        SpendActivation();
        Leave(leaving.To, isUsers);
    }

    // What a script scrolled to is there when its call returns, so that a scroll it asks for next goes from there.
    private void ScrollNow(Load page)
    {
        if (!IsLive(page) || _scrollTarget is null)
            return;
        LayOut(page);
        ApplyPendingScroll();
    }

    private void FocusFromScript(Load page, HtmlElement? element, bool scroll)
    {
        LayOut(page);
        if (element is null)
        {
            Focus(null, visible: false, byKey: false);
            return;
        }
        if (FocusTarget(element) is not { } target)
            return;
        element = target;
        TakeFocus(page);
        if (!IsLive(page) || !IsFocusable(element))
            return;
        bool moved = element != _focused;
        Focus(element, ShowsFocus, byKey: false);
        if (!moved || !scroll || !IsLive(page) || _focused != element)
            return;
        if (FieldOf(element) is { IsText: true } field)
            RevealCaret(field);
        _scrollTarget = element;
        _scrollTargetIsFragment = false;
        ScrollNow(page);
    }

    // Once the page is laid out, and again when scripts put more elements that ask for it there, unless something has the
    // focus or a fragment names where the page starts (HTML §6.6.7).
    private void Autofocus(Load page)
    {
        if (page.IsAutofocused && _autofocusing.Count == 0)
            return;
        List<HtmlElement> asking = page.IsAutofocused
            ? [.. _autofocusing]
            : [.. FlatTree.ComposedDescendants(page.Document).OfType<HtmlElement>().Where(e => e.HasAttribute("autofocus"))];
        page.IsAutofocused = true;
        _autofocusing.Clear();
        if (_autofocusSpent || asking.Count == 0 || page.Styles.Context.Target is not null)
            return;
        HtmlElement? element = _focused is null ? asking.Find(IsFocusable) : null;
        _autofocusSpent = _focused is not null || element is not null;
        if (element is not null)
            FocusFromScript(page, element, scroll: true);
    }

    private void AutofocusCame(Load page, HtmlElement element)
    {
        if (page.IsAutofocused && !_autofocusSpent && _autofocusing.Count < MaxAutofocusing)
            _autofocusing.Add(element);
    }

    // A script changed an attribute, or (attribute null) the children or the text of an element: what the fields read of the
    // markup is read again. What a layout reads of the attributes is the style engine's to tell.
    private void MarkupChanged(Load page, HtmlElement element, string? attribute)
    {
        ReadMarkup(page, element, attribute);
        if (attribute is "class" or "style" or "id")
            return;
        _groupStates.Clear();
        if (!page.Styles.ReadsFieldStates)
            return;
        if (element.LocalName is "button" or "fieldset" || attribute == "type")
            ControlChanged(page, element);
        HtmlElement? owner = element.LocalName is "option" or "optgroup" ? SelectOptions.SelectOf(element) : element;
        if (owner is not null && FieldOf(owner) is { } field)
            FieldStatesChanged(field);
    }

    private static void ImageChoiceChanged(Load page, HtmlElement element)
    {
        if (element.LocalName == "source" && element.ParentNode is HtmlElement { LocalName: "picture" } picture)
            element = picture.ChildNodes.OfType<HtmlElement>().FirstOrDefault(child => child.LocalName == "img") ?? element;
        if (element.LocalName == "img")
            page.Images.Ask(element, again: true);
    }

    private void ReadMarkup(Load page, HtmlElement element, string? attribute)
    {
        if (attribute is null)
            _layoutDirty = true;
        if (attribute is "checked" or "name" or "type" or "form")
            RadioCame(element);
        if (attribute == "src" && element.LocalName is "img" or "input")
            page.Images.Ask(element, again: true);
        else if (HasNetwork && attribute == "loading")
            page.Images.Ask(element, again: false);
        if (HasNetwork && attribute is "srcset" or "sizes" or "media" or "type" or "crossorigin")
            ImageChoiceChanged(page, element);
        if (attribute == "popover")
            PopoverModeChanged(page, element);
        if (IsFrame(element))
            FrameChanged(page, element, attribute);
        HtmlElement? owner = element.LocalName is "option" or "optgroup" ? SelectOptions.SelectOf(element) : element;
        if (owner is null || !_fields.TryGetValue(owner, out FormFieldState? field))
            return;
        // Another type or size can make another kind of field, which keeps what the user chose.
        if (
            ReferenceEquals(owner, element)
            && (
                field.IsSelect
                    ? attribute is not null && field.IsReshaped(attribute)
                    : attribute is "type" or "multiple" or "size"
            )
        )
        {
            if (field.IsSelect && attribute == "multiple")
                field.KeepFirst();
            FormFieldState? next = FormFieldState.FromMarkup(element);
            if (field.IsSelect)
                page.Styles.CheckedStateChanged(element);
            if (next is not null && next.Kind == field.Kind && !field.IsSelect)
            {
                field.MarkupChanged(attribute);
                return;
            }
            _fields.Remove(element);
            if (next is not null)
            {
                next.TakeOver(field);
                _fields.Add(element, next);
            }
            // A type whose value is its attribute keeps there what a script or the user put in the field (HTML
            // §4.10.5).
            if (
                field.IsDirty
                && !field.IsSelect
                && !field.IsCheckable
                && field.Value.Length > 0
                && next is null or { IsCheckable: true }
            )
                element.SetAttribute("value", field.Value);
            return;
        }
        field.MarkupChanged(attribute);
        _paintDirty = true;
    }

    // The focus, a press or a drag of an element that is no longer in the document ends without an event, and the pointer
    // is over what held it.
    private void DropRemoved(HtmlElement? parent)
    {
        if (IsGone(_over))
        {
            _over = parent;
            _overIsGone = true;
        }
        if (IsGone(_target))
            _target = parent;
        if (IsGone(_hit))
            _hit = parent;
        if (IsGone(_capture))
            _capture = null;
        if (_dialogs.Count > 0)
            _dialogs.RemoveAll(dialog => IsGone(dialog.Element));
        if (_popovers.Count > 0)
            DropPopovers(IsGone);
        DropFrames();
        static bool IsGone(HtmlElement? element) => element is not null && !DomBindings.IsInPage(element);
        if (IsGone(_focused))
        {
            if (_fields.TryGetValue(_focused!, out FormFieldState? field))
                field.IsFocused = false;
            _focused = null;
            _editorWanted = false;
        }
        if (IsGone(_pressed))
            _pressed = null;
        if (IsGone(_pressedSelect?.Element))
            _pressedSelect = null;
        if (IsGone(_pressedField?.Element))
            _pressedField = null;
        if (IsGone(_dragging?.Element))
            _dragging = null;
        if (IsGone(_scrollTarget))
            _scrollTarget = null;
    }

    // A script set a field's value, choice or checkedness: no event fires, and an open editor shows it.
    private void FieldSetByScript(FormFieldState field, bool compares = true)
    {
        field.IsUserEdited = false;
        if (compares)
            FieldStatesChanged(field);
        _paintDirty = true;
        if (_editorOpen == field)
            _editorStale = true;
    }

    private void SetCheckedByScript(FormFieldState field, bool value)
    {
        if (value && field.Kind == FormFieldKind.Radio)
            foreach (FormFieldState other in Group(field))
                if (other != field)
                    SetChecked(other, false);
        SetChecked(field, value);
        field.IsCheckedDirty = true;
    }

    // Scrolls the containers of an element, the innermost first, and then the page, until it stands where asked, its
    // scroll-margin around it and clear of the scroll-padding of each.
    private void ScrollIntoView(DocumentLayout layout, HtmlElement element, string block, string inline, ScrollBehavior behavior)
    {
        BoxEdges margin = EdgesOf(_current?.Styles.StyleOf(element), ScrollMargins, 0, 0);
        ScrollIntoView(layout, FlatTree.Parent(element), () => layout.BorderBox(element), block, inline, margin, behavior);
    }

    // The same for what stands in an element, by its box in the viewport.
    private void ScrollIntoView(
        DocumentLayout layout,
        HtmlElement? holder,
        Func<LayoutRect?> box,
        string block,
        string inline,
        BoxEdges margin,
        ScrollBehavior behavior
    )
    {
        // What is to glide is scrolled first, so that the boxes around it know where it ends.
        List<(HtmlElement? Element, (float X, float Y) From)>? glides = null;
        for (HtmlElement? e = holder; e is not null; e = FlatTree.Parent(e))
        {
            if (
                layout.ScrollerOf(e) is not { } scroller
                || ReferenceEquals(e, layout.Root?.Element)
                || layout.BorderBox(e) is not { } port
                || box() is not { } target
            )
                continue;
            float left = port.X + scroller.Border.Left;
            float top = port.Y + scroller.Border.Top;
            (float x, float y) = Way(target.Offset(-left, -top), scroller.Style, scroller.ClientWidth, scroller.ClientHeight);
            Scroll(e, scroller.ScrollX + x, scroller.ScrollY + y);
        }
        if (box() is { } final)
        {
            (float x, float y) = Way(final, layout.Root?.Style, layout.ViewportWidth, layout.ViewportHeight);
            Scroll(null, _scrollX + x, _scrollY + y);
        }
        foreach ((HtmlElement? element, (float X, float Y) from) in glides ?? [])
            GlideFrom(layout, element, from);

        // How far to scroll a view of a size so that what stands in it is aligned.
        (float X, float Y) Way(LayoutRect target, ComputedStyle? port, float width, float height)
        {
            BoxEdges padding = EdgesOf(port, ScrollPaddings, width, height);
            return (
                Aligned(
                    inline,
                    target.X - margin.Left - padding.Left,
                    target.Right + margin.Right - padding.Left,
                    Math.Max(0, width - padding.Horizontal)
                ),
                Aligned(
                    block,
                    target.Y - margin.Top - padding.Top,
                    target.Bottom + margin.Bottom - padding.Top,
                    Math.Max(0, height - padding.Vertical)
                )
            );
        }

        void Scroll(HtmlElement? element, float x, float y)
        {
            if (IsSmooth(element, behavior))
                (glides ??= []).Add((element, OffsetOf(layout, element)));
            else
                StopGlide(element);
            ScrollBox(layout, element, x, y);
        }
    }

    private static BoxEdges EdgesOf(ComputedStyle? style, CssProperty[] sides, float width, float height)
    {
        return style is null ? default : new(Edge(0, height), Edge(1, width), Edge(2, height), Edge(3, width));

        float Edge(int side, float basis) =>
            style.Get(sides[side]) is CssNumeric length ? (float)length.Resolve(style.Lengths, basis) : 0;
    }

    // How far to scroll a view of a length so that what stands from start to end in it is aligned.
    private static float Aligned(string where, float start, float end, float view) =>
        where switch
        {
            "start" => start,
            "end" => end - view,
            "center" => (start + end - view) / 2,
            // Where the focus goes: out of view to the middle, down also from the edge; sideways one that shows at all stays.
            "shown" or "touched" when end <= 0 || start >= view => (start + end - view) / 2,
            "touched" => 0,
            _ => Nearest(start, end, view),
        };

    private bool ScrollElement(DocumentLayout layout, HtmlElement element, float x, float y, bool places = true)
    {
        if (layout.ScrollerOf(element) is not { } box)
            return false;
        (float X, float Y) before = (box.ScrollX, box.ScrollY);
        if (places)
            layout.ScrollTo(element, x, y);
        else
            layout.MoveTo(element, x, y);
        (float X, float Y) now = (box.ScrollX, box.ScrollY);
        _scrolled[element] = now;
        _paintDirty |= now != before;
        _sought = null;
        HoldLists();
        return true;
    }

    // A text area whose text became shorter is scrolled to its new end.
    private void SettleAreas(DocumentLayout layout)
    {
        foreach (HtmlElement element in _scrolled.Keys.ToList())
            if (layout.ScrollerOf(element) is { Replaced: ReplacedKind.TextArea, ScrollY: > 0 } box)
                ScrollElement(layout, element, 0, box.ScrollY);
    }

    private void ScrollPage(DocumentLayout layout, float x, float y, bool places = true)
    {
        if (places)
            layout.ScrollTo(null, x, y);
        else
            layout.MoveTo(null, x, y);
        if (layout.ScrollX == _scrollX && layout.ScrollY == _scrollY)
            return;
        (_scrollX, _scrollY) = (layout.ScrollX, layout.ScrollY);
        _paintDirty = true;
    }
}
