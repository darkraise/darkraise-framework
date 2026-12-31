using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Popovers (HTML §6.12) and the buttons that open and close them and dialogs. An auto popover closes those it does not
// stand in, a hint only other hints, and both close on Escape and a click outside; a manual one is a script's alone.
public sealed partial class WebPage
{
    // Every layout and hit test looks through the open ones.
    private const int MaxPopovers = 1000;

    private enum PopoverMode
    {
        Auto,
        Hint,
        Manual,
    }

    // Parent is the popover this one stands in, by the tree or by the button that opened it.
    private sealed record Popover(
        HtmlElement Element,
        PopoverMode Declared,
        PopoverMode Mode,
        Popover? Parent,
        HtmlElement? FocusedBefore,
        long Order
    );

    // The open popovers, in the order they opened.
    private readonly List<Popover> _popovers = [];
    private readonly Dictionary<HtmlElement, Popover> _openPopovers = new(ReferenceEqualityComparer.Instance);

    // Those whose beforetoggle event is being dispatched.
    private readonly HashSet<HtmlElement> _togglingPopovers = new(ReferenceEqualityComparer.Instance);
    private Popover? _pressedPopover;

    private static PopoverMode? ModeOf(HtmlElement element) =>
        element.GetAttributeValue("popover") is not { } mode ? null
        : mode.Length == 0 || mode.Equals("auto", StringComparison.OrdinalIgnoreCase) ? PopoverMode.Auto
        : mode.Equals("hint", StringComparison.OrdinalIgnoreCase) ? PopoverMode.Hint
        : PopoverMode.Manual;

    private bool CanShow(Load page, HtmlElement element, PopoverMode mode) =>
        IsLive(page)
        && ModeOf(element) == mode
        && !_openPopovers.ContainsKey(element)
        && !(element.LocalName == "dialog" && element.HasAttribute("open"))
        && DomBindings.IsInPage(element);

    private void ShowPopover(Load page, HtmlElement element, HtmlElement? source)
    {
        if (ModeOf(element) is not { } declared || !CanShow(page, element, declared) || !_togglingPopovers.Add(element))
            return;
        try
        {
            if (!BeforeToggle(page, element, opens: true, source) || !CanShow(page, element, declared))
                return;
            PopoverMode mode = declared;
            Popover? parent = null;
            HtmlElement? before = null;
            if (mode != PopoverMode.Manual)
            {
                parent = Upper(NearestPopover(FlatTree.Parent(element)), NearestPopover(source));
                if (parent?.Mode == PopoverMode.Hint)
                    mode = PopoverMode.Hint;
                HidePopoversOver(page, parent, mode == PopoverMode.Hint, focusBack: false);
                if (!CanShow(page, element, declared))
                    return;
                if (parent is not null && !IsOpen(parent))
                    parent = null;
                if (!_popovers.Exists(open => open.Mode != PopoverMode.Manual))
                    before = _focused;
            }
            if (_popovers.Count >= MaxPopovers)
            {
                page.Runtime.Add(
                    PageIssueKind.Limit,
                    $"The page opened more than {MaxPopovers} popovers: the others stay closed.",
                    page.FileName
                );
                return;
            }
            var popover = new Popover(element, declared, mode, parent, before, ++_opened);
            _popovers.Add(popover);
            _openPopovers.Add(element, popover);
        }
        finally
        {
            _togglingPopovers.Remove(element);
        }
        PopoverChanged(page, element);
        if (element.LocalName == "dialog")
        {
            LayOut(page);
            FocusInto(element);
        }
        // A layout for each of many popovers that a script opens at once is what makes it slow.
        else if (
            FlatTree
                .Descendants(element)
                .OfType<HtmlElement>()
                .Prepend(element)
                .Where(e => e.HasAttribute("autofocus"))
                .ToList() is
            { Count: > 0 } asking
        )
        {
            LayOut(page);
            if (asking.Find(IsFocusable) is { } wanted)
                Focus(wanted, ShowsFocus, byKey: false);
        }
        if (IsLive(page))
            page.Scripting?.Dom.QueueToggle(element, wasOpen: false, isOpen: true, source);
    }

    private void HidePopover(Load page, HtmlElement element, bool focusBack, HtmlElement? source)
    {
        if (!_openPopovers.TryGetValue(element, out Popover? popover))
            return;
        if (popover.Mode != PopoverMode.Manual)
            HidePopoversOver(page, popover, popover.Mode == PopoverMode.Hint, focusBack);
        Hide(page, popover, focusBack, source);
    }

    // Closes the popovers that a click or another popover closes, the last one first, but for one and those it stands in.
    private void HidePopoversOver(Load page, Popover? kept, bool onlyHints, bool focusBack)
    {
        if (!_popovers.Exists(open => open.Mode != PopoverMode.Manual))
            return;
        var staying = new HashSet<Popover>(ReferenceEqualityComparer.Instance);
        for (Popover? open = kept; open is not null; open = open.Parent)
            staying.Add(open);
        Popover[] others = [.. _popovers];
        foreach (Popover open in others.Reverse())
        {
            if (!IsLive(page))
                return;
            if (open.Mode != PopoverMode.Manual && (!onlyHints || open.Mode == PopoverMode.Hint) && !staying.Contains(open))
                Hide(page, open, focusBack, null);
        }
    }

    private void Hide(Load page, Popover popover, bool focusBack, HtmlElement? source)
    {
        HtmlElement element = popover.Element;
        if (!IsOpen(popover))
            return;
        if (_togglingPopovers.Add(element))
        {
            try
            {
                BeforeToggle(page, element, opens: false, source);
            }
            finally
            {
                _togglingPopovers.Remove(element);
            }
        }
        if (!IsLive(page) || !IsOpen(popover))
            return;
        Drop(popover);
        PopoverChanged(page, element);
        page.Scripting?.Dom.QueueToggle(element, wasOpen: true, isOpen: false, source);
        if (!focusBack || popover.FocusedBefore is not { } before || _focused is not { } focused || !Contains(element, focused))
            return;
        LayOut(page);
        Focus(IsFocusable(before) ? before : null, ShowsFocus, byKey: false);
    }

    private bool IsOpen(Popover popover) =>
        _openPopovers.TryGetValue(popover.Element, out Popover? open) && ReferenceEquals(open, popover);

    private void Drop(Popover popover)
    {
        _popovers.Remove(popover);
        _openPopovers.Remove(popover.Element);
    }

    private void PopoverChanged(Load page, HtmlElement element)
    {
        page.Styles.PopoverStateChanged(element);
        _layoutDirty = true;
    }

    private static bool BeforeToggle(Load page, HtmlElement element, bool opens, HtmlElement? source) =>
        page.Scripting?.Dom is not { } dom
        || dom.Fire(
            element,
            EventInterface.Toggle,
            "beforetoggle",
            bubbles: false,
            cancelable: opens,
            ("oldState", DomBindings.ToggleState(!opens)),
            ("newState", DomBindings.ToggleState(opens)),
            ("source", dom.Wrap(source))
        );

    // Popovers taken out of the document close without an event, and so do those that stand in them.
    private void DropPopovers(Func<HtmlElement?, bool> isGone)
    {
        foreach (Popover popover in _popovers.ToArray())
        {
            if (!isGone(popover.Element) && (popover.Parent is null || IsOpen(popover.Parent)))
                continue;
            Drop(popover);
            if (_current is { } page)
                PopoverChanged(page, popover.Element);
        }
    }

    // An open popover given another kind, or none, closes.
    private void PopoverModeChanged(Load page, HtmlElement element)
    {
        if (!_openPopovers.TryGetValue(element, out Popover? popover) || ModeOf(element) == popover.Declared)
            return;
        Drop(popover);
        PopoverChanged(page, element);
        page.Scripting?.Dom.QueueToggle(element, wasOpen: true, isOpen: false, null);
    }

    // The open popover an element stands in, other than a manual one.
    private Popover? NearestPopover(HtmlElement? element)
    {
        if (_popovers.Count == 0)
            return null;
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
            if (_openPopovers.TryGetValue(e, out Popover? popover) && popover.Mode != PopoverMode.Manual)
                return popover;
        return null;
    }

    private static Popover? Upper(Popover? first, Popover? second) =>
        first is null || second is not null && second.Order > first.Order ? second : first;

    // The popover a press is for: the one under the pointer, or the one that the button there opened.
    private Popover? ClickedPopover(Load page, HtmlElement? hit)
    {
        if (_popovers.Count == 0)
            return null;
        Popover? invoked = null;
        for (HtmlElement? e = hit; e is not null && invoked is null; e = FlatTree.Parent(e))
            if (
                IsButton(e)
                && (TargetOf(page, e, "commandfor") ?? TargetOf(page, e, "popovertarget")) is { } target
                && _openPopovers.TryGetValue(target, out Popover? popover)
                && popover.Mode != PopoverMode.Manual
            )
                invoked = popover;
        return Upper(NearestPopover(hit), invoked);
    }

    // A press that began and ended outside the popovers closes them, before its own events.
    private void DismissPopovers(Load page)
    {
        Popover? pressed = _pressedPopover;
        _pressedPopover = null;
        if (_popovers.Count > 0 && ClickedPopover(page, _hit) is var clicked && ReferenceEquals(clicked, pressed))
            HidePopoversOver(page, clicked, onlyHints: false, focusBack: false);
    }

    private static HtmlElement? TargetOf(Load page, HtmlElement button, string attribute)
    {
        if (page.Scripting?.Dom is { } dom)
            return dom.TargetOf(button, attribute);
        return button.GetAttributeValue(attribute) is { Length: > 0 } id ? DomBindings.NamedBeside(button, id) : null;
    }

    // What a button that sends no form does: its command, or else its popover (HTML §4.10.6).
    private void Invoke(Load page, HtmlElement button)
    {
        if (button.LocalName == "button" && TargetOf(page, button, "commandfor") is { } commanded)
        {
            if (DomBindings.CommandOf(button) is { Length: > 0 } command)
                Command(page, button, commanded, command);
            return;
        }
        if (TargetOf(page, button, "popovertarget") is not { } target)
            return;
        bool isOpen = _openPopovers.ContainsKey(target);
        string action = DomBindings.PopoverActionOf(button);
        if (isOpen && action != "show")
            HidePopover(page, target, focusBack: true, button);
        else if (!isOpen && action != "hide")
            ShowPopover(page, target, button);
    }

    private void Command(Load page, HtmlElement button, HtmlElement target, string command)
    {
        bool isCustom = command.StartsWith("--", StringComparison.Ordinal);
        bool isPopover = command.EndsWith("-popover", StringComparison.Ordinal);
        if (!isCustom && (isPopover ? ModeOf(target) is null : target.LocalName != "dialog"))
            return;
        if (
            page.Scripting?.Dom is { } dom
                && !dom.Fire(
                    target,
                    EventInterface.Command,
                    "command",
                    bubbles: false,
                    cancelable: true,
                    ("source", dom.Wrap(button)),
                    ("command", command)
                )
            || !IsLive(page)
        )
            return;
        bool isOpen = _openPopovers.ContainsKey(target);
        switch (command)
        {
            case "show-popover" or "toggle-popover" when !isOpen:
                ShowPopover(page, target, button);
                break;
            case "hide-popover" or "toggle-popover" when isOpen:
                HidePopover(page, target, focusBack: true, button);
                break;
            case "show-modal" when !isOpen && !target.HasAttribute("open") && DomBindings.IsInPage(target):
                ShowDialog(page, target, modal: true);
                break;
            case "close":
                CloseDialog(page, target, button.GetAttributeValue("value"));
                break;
            case "request-close" when target.HasAttribute("open"):
                if (Fire(page, target, EventInterface.Event, "cancel", bubbles: false, cancelable: true) && IsLive(page))
                    CloseDialog(page, target, button.GetAttributeValue("value"));
                break;
        }
    }
}
