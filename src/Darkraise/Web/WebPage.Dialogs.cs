using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Dialogs (HTML §4.11.4): show and showModal, the focus they take and give back, Escape, and the modal one that keeps the
// rest of the page out of reach. Layout draws the modal dialogs over the page, each on its backdrop.
public sealed partial class WebPage
{
    // The dialogs a script opened, in order, with what had the focus before.
    private readonly List<(HtmlElement Element, HtmlElement? FocusedBefore, bool IsModal, long Order)> _dialogs = [];

    // How many dialogs and popovers were opened: a later one is over those before it.
    private long _opened;

    // Escape was refused once since the user last acted on the page: the next one closes the dialog, whatever it says.
    private bool _cancelSpent;

    // The modal dialog on top, or null.
    private HtmlElement? Modal
    {
        get
        {
            for (int i = _dialogs.Count - 1; i >= 0; i--)
                if (_dialogs[i].IsModal && _dialogs[i].Element.HasAttribute("open"))
                    return _dialogs[i].Element;
            return null;
        }
    }

    // The modal dialogs and the popovers that are open, the lowest first.
    private IEnumerable<HtmlElement> TopLayer
    {
        get
        {
            var modals = _dialogs.Where(dialog => dialog.IsModal && dialog.Element.HasAttribute("open"));
            return _popovers.Count == 0
                ? modals.Select(dialog => dialog.Element)
                : modals
                    .Select(dialog => (dialog.Element, dialog.Order))
                    .Concat(_popovers.Select(popover => (popover.Element, popover.Order)))
                    .OrderBy(open => open.Order)
                    .Select(open => open.Element);
        }
    }

    private bool IsModalNow(HtmlElement element) =>
        _dialogs.Count > 0 && _dialogs.Exists(dialog => dialog.IsModal && ReferenceEquals(dialog.Element, element));

    // Whether the pointer passes through an element and the focus over it (HTML §6.3): it is in an inert part of the page, or
    // outside the modal dialog on top, which the inert elements around it do not reach.
    private bool IsOutOfReach(HtmlElement element)
    {
        HtmlElement? modal = Modal;
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
        {
            if (e.HasAttribute("inert"))
                return true;
            if (ReferenceEquals(e, modal))
                return false;
        }
        return modal is not null;
    }

    private void ShowDialog(Load page, HtmlElement dialog, bool modal)
    {
        if (_popovers.Count > 0)
        {
            HidePopoversOver(page, NearestPopover(FlatTree.Parent(dialog)), onlyHints: false, focusBack: false);
            if (!IsLive(page) || dialog.HasAttribute("open"))
                return;
        }
        _dialogs.RemoveAll(open => ReferenceEquals(open.Element, dialog));
        _dialogs.Add((dialog, _focused, modal, ++_opened));
        DomBindings.SetAttribute(dialog, "open", "");
        LayOut(page);
        FocusInto(dialog);
    }

    private void FocusInto(HtmlElement dialog)
    {
        HtmlElement? first =
            FlatTree.Descendants(dialog).OfType<HtmlElement>().FirstOrDefault(e => e.HasAttribute("autofocus") && IsFocusable(e))
            ?? FlatTree.Descendants(dialog).OfType<HtmlElement>().FirstOrDefault(IsFocusable);
        Focus(first ?? dialog, ShowsFocus, byKey: false);
    }

    private void CloseDialog(Load page, HtmlElement dialog, string? returnValue)
    {
        if (!dialog.HasAttribute("open"))
            return;
        if (returnValue is not null && page.Scripting?.Dom.Wrap(dialog).ObjectOrNull is DomNode wrapper)
            wrapper.ReturnValue = returnValue;
        int at = _dialogs.FindIndex(open => ReferenceEquals(open.Element, dialog));
        HtmlElement? before = at >= 0 ? _dialogs[at].FocusedBefore : null;
        bool givesFocusBack = at >= 0 && (_dialogs[at].IsModal || _focused is { } focused && Contains(dialog, focused));
        if (at >= 0)
            _dialogs.RemoveAt(at);
        dialog.RemoveAttribute("open");
        if (givesFocusBack)
        {
            LayOut(page);
            Focus(before is not null && IsFocusable(before) ? before : null, ShowsFocus, byKey: false);
        }
        if (IsLive(page))
            page.Scripting?.Dom.Queue(dialog, EventInterface.Event, "close");
    }

    // Escape closes the popover on top, or asks the modal dialog there to close (UX-10).
    private bool CancelTop(Load page)
    {
        HtmlElement? modal = Modal;
        if (
            _popovers.FindLast(open => open.Mode != PopoverMode.Manual) is { } popover
            && !_dialogs.Exists(open => ReferenceEquals(open.Element, modal) && open.Order > popover.Order)
        )
        {
            HidePopover(page, popover.Element, focusBack: true, null);
            return true;
        }
        if (modal is not { } dialog)
            return false;
        if (!Fire(page, dialog, EventInterface.Event, "cancel", bubbles: false, cancelable: !_cancelSpent))
            _cancelSpent = true;
        else if (IsLive(page) && ReferenceEquals(Modal, dialog))
            CloseDialog(page, dialog, "");
        return true;
    }

    private static HtmlElement? DialogAround(HtmlElement element)
    {
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
            if (e.LocalName == "dialog" && e.HasAttribute("open"))
                return e;
        return null;
    }
}
