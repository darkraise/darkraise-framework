using System.Runtime.CompilerServices;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What the page does for its scripts: user activation (HTML §6.4), messages and navigation they ask for, the state of the
// fields whose markup they change, scrolling elements, and the storage of each page file.
public sealed partial class WebPage
{
    // How long a click or a key press lets scripts navigate and write the clipboard.
    private static readonly TimeSpan ActivationLifetime = TimeSpan.FromSeconds(5);

    private static readonly CssProperty ScrollMarginTop = CssProperties.Find("scroll-margin-top")!;

    private readonly Dictionary<string, StorageArea> _storage = new(StringComparer.Ordinal);
    private TimeSpan? _activatedAt;

    // Where a script last asked to go: the page leaves once, when the script and the input it runs for have ended.
    private (Load Page, string Href, FormSubmission? Form)? _leaving;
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
        if (_alertsShown >= MaxAlerts)
        {
            page.Runtime.Add(
                PageIssueKind.Limit,
                $"The page showed {MaxAlerts} messages in a row: the rest are left out.",
                page.FileName
            );
            return cancelled;
        }
        _alertsShown++;
        TimeSpan start = _host.Now;
        T answer = message();
        _engine?.Exclude(_host.Now - start);
        return answer;
    }

    private bool HasActivation => _activatedAt is { } at && _host.Now - at <= ActivationLifetime;

    // A trusted key press other than Escape or a modifier alone, a button going down or up.
    private void Activated(Load page, WebKeyEvent key)
    {
        if (!key.IsRepeat)
            _downloadSpent = false;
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
            _downloadSpent = false;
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
    }

    // Leaving the page at a script's request needs activation, and uses it up; moving to a fragment of it does not.
    private void NavigateFromScript(Load page, string href, HtmlElement? link = null)
    {
        if (WebReference.ScriptOf(href) is not null || !LeavesPage(page, href))
        {
            Navigate(href, newWindow: false, link);
            ScrollNow(page);
            return;
        }
        if (!MayLeave(page, href))
            return;
        _leaving = (page, href, null);
        if (!IsBusy)
            Leave();
    }

    private bool MayLeave(Load page, string href)
    {
        if (HasActivation)
            return true;
        page.Runtime.Add(
            PageIssueKind.Script,
            $"Navigation to {WebReference.Shown(href.Trim())} was refused: no click or key press led to it.",
            page.FileName
        );
        return false;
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
        if (_inputs > 0)
            return;
        AskHost();
        if (_leaving is not { } leaving)
            return;
        _leaving = null;
        if (!IsLive(leaving.Page))
            return;
        _activatedAt = null;
        if (leaving.Form is { } form)
            Follow(leaving.Page, form);
        else
            Navigate(leaving.Href, newWindow: false);
    }

    // What a script scrolled to is there when its call returns, so that a scroll it asks for next goes from there.
    private void ScrollNow(Load page)
    {
        if (!IsLive(page) || _scrollTarget is null)
            return;
        LayOut(page);
        ApplyPendingScroll();
    }

    private static bool LeavesPage(Load page, string href)
    {
        string trimmed = href.Trim();
        int hash = trimmed.IndexOf('#');
        if (hash <= 0)
            return hash < 0;
        WebReference resolved = ResolveLink(page, trimmed);
        return resolved.Kind != WebReferenceKind.Local || resolved.Location != page.FilePath;
    }

    // Where an address leads that a link or a script gives; without a path it is the page's own.
    private static WebReference ResolveLink(Load page, string address) =>
        address.Length > 0 && address[0] is not ('?' or '#') ? WebReference.Resolve(address, page.BaseDirectory)
        : page.FilePath is { } file ? new WebReference(WebReferenceKind.Local, file, null)
        : new WebReference(WebReferenceKind.Refused, "about:blank", null);

    private void FocusFromScript(Load page, HtmlElement? element, bool scroll)
    {
        LayOut(page);
        if (element is null)
        {
            Focus(null, visible: false, byKey: false);
            return;
        }
        if (!IsFocusable(element))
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
            : [.. page.Document.DescendantElements().Where(e => e.HasAttribute("autofocus"))];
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

    private void ReadMarkup(Load page, HtmlElement element, string? attribute)
    {
        if (attribute is null)
            _layoutDirty = true;
        if (attribute is "checked" or "name" or "type" or "form")
            RadioCame(element);
        if (attribute == "src" && element.LocalName is "img" or "input")
            page.Images.Ask(element, again: true);
        if (attribute == "popover")
            PopoverModeChanged(page, element);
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
        static bool IsGone(HtmlElement? element) => element is not null && DomBindings.RootOf(element) is not HtmlDocument;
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
    // scroll-margin-top over it.
    private void ScrollIntoView(DocumentLayout layout, HtmlElement element, string block, string inline, ScrollBehavior behavior)
    {
        float margin =
            _current?.Styles.StyleOf(element) is { } style && style.Get(ScrollMarginTop) is CssNumeric numeric
                ? (float)numeric.Resolve(style.Lengths, 0)
                : 0;
        ScrollIntoView(layout, element.ParentElement, () => layout.BorderBox(element), block, inline, margin, behavior);
    }

    // The same for what stands in an element, by its box in the viewport.
    private void ScrollIntoView(
        DocumentLayout layout,
        HtmlElement? holder,
        Func<LayoutRect?> box,
        string block,
        string inline,
        float margin,
        ScrollBehavior behavior
    )
    {
        // What is to glide is scrolled first, so that the boxes around it know where it ends.
        List<(HtmlElement? Element, (float X, float Y) From)>? glides = null;
        for (HtmlElement? e = holder; e is not null; e = e.ParentElement)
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
            Scroll(
                e,
                scroller.ScrollX + Aligned(inline, target.X - left, target.Right - left, scroller.ClientWidth),
                scroller.ScrollY + Aligned(block, target.Y - margin - top, target.Bottom - top, scroller.ClientHeight)
            );
        }
        if (box() is { } final)
            Scroll(
                null,
                _scrollX + Aligned(inline, final.X, final.Right, layout.ViewportWidth),
                _scrollY + Aligned(block, final.Y - margin, final.Bottom, layout.ViewportHeight)
            );
        foreach ((HtmlElement? element, (float X, float Y) from) in glides ?? [])
            GlideFrom(layout, element, from);

        void Scroll(HtmlElement? element, float x, float y)
        {
            if (IsSmooth(element, behavior))
                (glides ??= []).Add((element, OffsetOf(layout, element)));
            else
                StopGlide(element);
            ScrollBox(layout, element, x, y);
        }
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

    // One area for each page file this page showed; markup loaded without a file has one for its own load.
    private StorageArea StorageOf(Load load)
    {
        if (load.FilePath is not { } file)
            return load.Storage ??= new StorageArea();
        if (!_storage.TryGetValue(file, out StorageArea? area))
            _storage[file] = area = new StorageArea();
        return area;
    }
}
