using System.Runtime.CompilerServices;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What the page does for its scripts: user activation (HTML §6.4), navigation and clicks they ask for, the state of the
// fields whose markup they change, scrolling elements, and the storage of each page file.
public sealed partial class WebPage
{
    // How long a click or a key press lets scripts navigate and write the clipboard.
    private static readonly TimeSpan ActivationLifetime = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, StorageArea> _storage = new(StringComparer.Ordinal);
    private TimeSpan? _activatedAt;
    private bool _usedPointer;

    // A script's click() is running: what it activates is the script's doing, not the user's.
    private bool _scriptedClick;

    private bool HasActivation => _activatedAt is { } at && _host.Now - at <= ActivationLifetime;

    // A trusted key press other than Escape or a modifier alone, a button going down or up.
    private void Activated(WebKeyEvent key)
    {
        if (key.Key is not ("Escape" or "Shift" or "Control" or "Alt" or "Meta" or "AltGraph" or "CapsLock" or "Fn"))
            _activatedAt = _host.Now;
        _usedPointer = false;
    }

    private void Activated(WebPointerEvent pointer)
    {
        if (pointer.Action is not (WebPointerAction.Down or WebPointerAction.Up))
            return;
        _activatedAt = _host.Now;
        _usedPointer = true;
    }

    // Leaving the page at a script's request needs activation; moving to a fragment of it does not.
    private void NavigateFromScript(Load page, string href)
    {
        if (LeavesPage(page, href) && !HasActivation)
        {
            page.Runtime.Add(
                PageIssueKind.Script,
                $"Navigation to {WebReference.Shown(href.Trim())} was refused: no click or key press led to it.",
                page.FileName
            );
            return;
        }
        Navigate(href, newWindow: false);
    }

    private static bool LeavesPage(Load page, string href)
    {
        string trimmed = href.Trim();
        int hash = trimmed.IndexOf('#');
        if (hash <= 0)
            return hash < 0;
        WebReference resolved = WebReference.Resolve(trimmed, page.BaseDirectory);
        return resolved.Kind != WebReferenceKind.Local
            || page.FileName is null
            || resolved.Location != Path.Combine(page.BaseDirectory, page.FileName);
    }

    private void ClickFromScript(HtmlElement element)
    {
        if (_scriptedClick)
            return;
        _scriptedClick = true;
        try
        {
            Activate(element, null, newWindow: false);
        }
        finally
        {
            _scriptedClick = false;
        }
    }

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
        Focus(element, visible: !_usedPointer, byKey: false);
        if (moved && scroll)
        {
            _scrollTarget = element;
            _scrollTargetIsFragment = false;
        }
    }

    // A script changed an attribute, or (attribute null) the children or the text of an element: what layout and the
    // fields read of the markup is read again.
    private void MarkupChanged(Load page, HtmlElement element, string? attribute)
    {
        if (attribute is null || !IsInert(attribute))
            _layoutDirty = true;
        if (attribute == "src" && element.LocalName is "img" or "input")
            page.Images.Request(element);
        HtmlElement? owner = element.LocalName is "option" or "optgroup" ? SelectOf(element) : element;
        if (owner is null || !_fields.TryGetValue(owner, out FormFieldState? field))
            return;
        // Another type or size can make another kind of field, which keeps what the user chose.
        if (attribute is "type" or "multiple" or "size" && ReferenceEquals(owner, element))
        {
            FormFieldState? next = FormFieldState.FromMarkup(element);
            if (next is not null && next.Kind == field.Kind)
                return;
            _fields.Remove(element);
            if (next is null)
                return;
            if (field.IsDirty && next.IsText && field.IsText)
            {
                next.SetText(field.Value);
                next.IsDirty = true;
            }
            next.IsFocused = field.IsFocused;
            _fields.Add(element, next);
            return;
        }
        field.MarkupChanged(attribute);
        _paintDirty = true;
    }

    // The focus, a press or a drag of an element that is no longer in the document ends without an event.
    private void DropRemoved()
    {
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
        if (IsGone(_dragging?.Element))
            _dragging = null;
        if (IsGone(_scrollTarget))
            _scrollTarget = null;
    }

    // Attributes that no box, field or image reads; those selectors read are the style engine's.
    private static bool IsInert(string attribute) =>
        attribute.StartsWith("data-", StringComparison.OrdinalIgnoreCase)
        || attribute.StartsWith("aria-", StringComparison.OrdinalIgnoreCase)
        || attribute.StartsWith("on", StringComparison.OrdinalIgnoreCase)
        || attribute.ToLowerInvariant() is "id" or "class" or "style" or "title" or "name" or "role" or "for" or "tabindex";

    private static HtmlElement? SelectOf(HtmlElement option)
    {
        HtmlElement? parent = option.ParentElement;
        if (parent is { LocalName: "optgroup" })
            parent = parent.ParentElement;
        return parent is { LocalName: "select" } ? parent : null;
    }

    // A script set a field's value, choice or checkedness: no event fires, and an open editor shows it.
    private void FieldSetByScript(FormFieldState field)
    {
        _paintDirty = true;
        if (_editorOpen == field)
        {
            CloseEditor();
            _editorWanted = true;
        }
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

    // Scrolls the containers of an element, the innermost first, and then the page, until it stands where asked.
    private void ScrollIntoView(DocumentLayout layout, HtmlElement element, string block, string inline)
    {
        for (HtmlElement? e = element.ParentElement; e is not null; e = e.ParentElement)
        {
            if (
                layout.ScrollerOf(e) is not { } box
                || ReferenceEquals(e, layout.Root?.Element)
                || layout.BorderBox(e) is not { } port
                || layout.BorderBox(element) is not { } target
            )
                continue;
            float left = port.X + box.Border.Left;
            float top = port.Y + box.Border.Top;
            ScrollElement(
                layout,
                e,
                box.ScrollX + Aligned(inline, target.X - left, target.Right - left, box.ClientWidth),
                box.ScrollY + Aligned(block, target.Y - top, target.Bottom - top, box.ClientHeight)
            );
        }
        if (layout.BorderBox(element) is not { } final)
            return;
        ScrollPage(
            layout,
            _scrollX + Aligned(inline, final.X, final.Right, layout.ViewportWidth),
            _scrollY + Aligned(block, final.Y, final.Bottom, layout.ViewportHeight)
        );
    }

    // How far to scroll a view of a length so that what stands from start to end in it is aligned.
    private static float Aligned(string where, float start, float end, float view) =>
        where switch
        {
            "start" => start,
            "end" => end - view,
            "center" => (start + end - view) / 2,
            _ => Nearest(start, end, view),
        };

    private bool ScrollElement(DocumentLayout layout, HtmlElement element, float x, float y)
    {
        if (layout.ScrollerOf(element) is not { } box)
            return false;
        layout.ScrollTo(element, x, y);
        _scrolled[element] = (box.ScrollX, box.ScrollY);
        _paintDirty = true;
        return true;
    }

    private void ScrollPage(DocumentLayout layout, float x, float y)
    {
        layout.ScrollTo(null, x, y);
        if (layout.ScrollX == _scrollX && layout.ScrollY == _scrollY)
            return;
        (_scrollX, _scrollY) = (layout.ScrollX, layout.ScrollY);
        _paintDirty = true;
    }

    // One area for each page file this page showed; markup loaded without a file has one for its own load.
    private StorageArea StorageOf(Load load)
    {
        if (load.FileName is null)
            return load.Storage ??= new StorageArea();
        string file = Path.Combine(load.BaseDirectory, load.FileName);
        if (!_storage.TryGetValue(file, out StorageArea? area))
            _storage[file] = area = new StorageArea();
        return area;
    }
}
