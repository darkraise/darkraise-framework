using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Dialogs (HTML §4.11.4): show and showModal, the focus they take and give back, Escape, and the modal one that keeps the
// rest of the page out of reach. Layout draws the modal dialogs over the page, each on its backdrop.
public sealed partial class WebPage
{
    // The dialogs a script opened, in order, with what had the focus before.
    private readonly List<(HtmlElement Element, HtmlElement? FocusedBefore, bool IsModal)> _dialogs = [];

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

    // The modal dialogs that are open, the lowest first.
    private IEnumerable<HtmlElement> TopLayer =>
        _dialogs.Where(dialog => dialog.IsModal && dialog.Element.HasAttribute("open")).Select(dialog => dialog.Element);

    private bool IsModalNow(HtmlElement element) =>
        _dialogs.Count > 0 && _dialogs.Exists(dialog => dialog.IsModal && ReferenceEquals(dialog.Element, element));

    // Whether the pointer passes through an element and the focus over it (HTML §6.3): it is in an inert part of the page, or
    // outside the modal dialog on top, which the inert elements around it do not reach.
    private bool IsOutOfReach(HtmlElement element)
    {
        HtmlElement? modal = Modal;
        for (HtmlElement? e = element; e is not null; e = e.ParentElement)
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
        _dialogs.RemoveAll(open => ReferenceEquals(open.Element, dialog));
        _dialogs.Add((dialog, _focused, modal));
        DomBindings.SetAttribute(dialog, "open", "");
        LayOut(page);
        HtmlElement? first =
            dialog.DescendantElements().FirstOrDefault(e => e.HasAttribute("autofocus") && IsFocusable(e))
            ?? dialog.DescendantElements().FirstOrDefault(IsFocusable);
        Focus(first ?? dialog, visible: !_usedPointer, byKey: false);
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
            Focus(before is not null && IsFocusable(before) ? before : null, visible: !_usedPointer, byKey: false);
        }
        if (IsLive(page))
            page.Scripting?.Dom.Queue(dialog, EventInterface.Event, "close");
    }

    // Escape asks the modal dialog on top to close (UX-10).
    private bool CancelDialog(Load page)
    {
        if (Modal is not { } dialog)
            return false;
        if (!Fire(page, dialog, EventInterface.Event, "cancel", bubbles: false, cancelable: !_cancelSpent))
            _cancelSpent = true;
        else if (IsLive(page) && ReferenceEquals(Modal, dialog))
            CloseDialog(page, dialog, null);
        return true;
    }

    private static HtmlElement? DialogAround(HtmlElement element)
    {
        for (HtmlElement? e = element; e is not null; e = e.ParentElement)
            if (e.LocalName == "dialog" && e.HasAttribute("open"))
                return e;
        return null;
    }
}
