using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What scripts ask of the page's window: messages and questions to the user, another window, printing, what is at a point
// and the selection of its text.
public sealed partial class WebPage
{
    // What a script asked the host for, which hears of it once the script and the input it runs for have ended.
    private Departure? _opening;
    private Load? _printing;

    // Whether the page asked to be printed since the user last acted on it.
    private bool _printAsked;

    // The selectionchange event that waits tells of all the changes before it.
    private bool _selectionTold;

    // The frame a script looked for elements in while the one shown is out of date, and what it was painted from.
    private (DocumentLayout Layout, StyleVersions Styles, float X, float Y, DisplayList Frame)? _sought;

    // The page painted whole, for a pointer that a host puts far from the window, and the frame it goes with.
    private (DisplayList Of, DisplayList Whole)? _whole;

    /// <summary>
    /// Raised when the page's script asks to print it (<c>window.print</c>), at most once for each click or key press. The
    /// host decides what to do; without a listener nothing happens, and the report says so.
    /// </summary>
    public event EventHandler? PrintRequested;

    private void ClearRequests()
    {
        _opening = null;
        _printing = null;
        _printAsked = false;
        _selectionTold = false;
        _sought = null;
        _whole = null;
        HoldLists();
    }

    private static void Refuse(Load page, string message) => page.Runtime.Add(PageIssueKind.Script, message, page.FileName);

    private void OpenFromScript(Load page, string href, bool hidesReferrer)
    {
        string address = WebAddress.Unbroken(href);
        string shown = WebReference.Shown(address);
        if (address is "" or "about:blank" || WebReference.ScriptOf(href) is not null)
        {
            Refuse(page, $"window.open('{shown}') was refused: it names no page to open.");
            return;
        }
        if (!HasActivation)
        {
            Refuse(page, $"window.open('{shown}') was refused: no click or key press led to it.");
            return;
        }
        var terms = new LinkTerms(null, NewWindow: true, null, hidesReferrer ? ReferrerPolicy.None : null);
        if (page.Allows.HasFlag(SandboxAllows.Popups) is false)
            RefuseToLeave(page, href, Sandboxed);
        else if (WayTo(page, href, terms, NavigationMode.Push, isUsers: true) is { } to)
            LeaveLater(page, to);
    }

    private void PrintFromScript(Load page)
    {
        if (PrintRequested is null)
        {
            Refuse(page, "window.print() did nothing: the page's host does not print.");
            return;
        }
        if (!HasActivation || _printAsked)
        {
            Refuse(page, "window.print() was refused: a click or a key press prints the page once.");
            return;
        }
        if (Root._isAsked)
        {
            Refuse(page, "window.print() was refused: a question to the user is open.");
            return;
        }
        _printAsked = true;
        _printing = page;
        if (!IsBusy)
            Leave();
    }

    private void AskHost()
    {
        if (_printing is { } printed)
        {
            _printing = null;
            if (IsLive(printed))
                Ask(
                    () =>
                    {
                        PrintRequested?.Invoke(this, EventArgs.Empty);
                        return true;
                    },
                    refused: false
                );
        }
        if (_opening is { } opening)
        {
            _opening = null;
            if (IsLive(opening.Page))
                Leave(opening.To, isUsers: true);
        }
    }

    private void SelectionMoved()
    {
        _paintDirty = true;
        if (
            _selectionTold
            || _current is not { Scripting.Dom: { } dom, Document: { } document }
            || !dom.Hears(document, "selectionchange")
        )
            return;
        _selectionTold = true;
        dom.QueueWhile(
            () =>
            {
                _selectionTold = false;
                return true;
            },
            document,
            "selectionchange"
        );
    }

    private List<HtmlElement> ElementsAt(Load page, DocumentLayout layout, float x, float y)
    {
        var found = new List<HtmlElement>();
        if (x < 0 || y < 0 || x >= layout.ViewportWidth || y >= layout.ViewportHeight)
            return found;
        var seen = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        HtmlElement? root = page.Document.DocumentElement;
        foreach (HtmlElement element in FrameFor(page, layout)?.Hits(x, y, IsOutOfReach) ?? [])
            if (!ReferenceEquals(element, root) && seen.Add(element))
                found.Add(element);
        // Its backdrop covers the page.
        if (Modal is { } modal && seen.Add(modal))
            found.Add(modal);
        if (root is not null)
            found.Add(root);
        return found;
    }

    // The frame as it would be painted now. A script's time ends the painting, as it does a layout.
    private DisplayList? FrameFor(Load page, DocumentLayout layout)
    {
        if (!_paintDirty && _frame is { } shown)
            return shown;
        (float x, float y) = (layout.ScrollX, layout.ScrollY);
        if (
            _sought is { } last
            && ReferenceEquals(last.Layout, layout)
            && (last.Styles, last.X, last.Y) == (_laidOutStyles, x, y)
        )
            return last.Frame;
        _sought = null;
        DisplayList? frame = null;
        if (Bounded(page, _host.Now, () => frame = PaintList(page, layout, whole: false)) && frame is not null)
        {
            _sought = (layout, _laidOutStyles, x, y, frame);
            HoldLists();
        }
        return frame;
    }

    // What to look for elements in at a point: a frame leaves out what is far from the window. Null when that took too long,
    // which stops the page.
    private DisplayList? FrameAt(Load page, DisplayList frame, float x, float y)
    {
        if (
            PaintsWhole
            || _layoutStopped is not null
            || _layout is not { } layout
            || DisplayListBuilder.NearWindow(layout).Contains(x, y)
        )
            return frame;
        if (!_paintDirty && _whole is { } last && ReferenceEquals(last.Of, frame))
            return last.Whole;
        _whole = null;
        DisplayList? whole = null;
        TimeSpan start = _host.Now;
        if (!Bounded(page, start, () => whole = PaintList(page, layout, whole: true)) || whole is null)
            return null;
        if (whole.Cut == DisplayListCut.Time || _host.Now - start > _options.Limits.LayoutTimeout)
        {
            Stop(page, _host.Now - start);
            return null;
        }
        _whole = (frame, whole);
        HoldLists();
        return whole;
    }

    private sealed partial class PageScripting
    {
        // More than a message box shows.
        private const int MaxMessage = 4096;

        // What a prompt begins with and gives, in characters.
        private const int MaxPrompt = 65_536;

        private static string Shown(string message) =>
            message.Length <= MaxMessage ? message : string.Concat(Start(message, MaxMessage), "…");

        private static string Start(string text, int length) =>
            text.Length <= length ? text : text[..TextSelection.CharacterStart(text, length)];

        public void Alert(string message)
        {
            if (!IsShown)
                return;
            _page.Show(
                _load,
                () =>
                {
                    _page._host.ShowAlert(Shown(message));
                    return true;
                },
                cancelled: true
            );
        }

        public bool Confirm(string message) =>
            IsShown && _page.Show(_load, () => _page._host.ShowConfirm(Shown(message)), cancelled: false);

        public string? Prompt(string message, string defaultText) =>
            IsShown
            && _page.Show(_load, () => _page._host.ShowPrompt(Shown(message), Start(defaultText, MaxPrompt)), null) is { } text
                ? Start(text, MaxPrompt)
                : null;

        public void Open(string href, bool hidesReferrer)
        {
            if (IsShown)
                _page.OpenFromScript(_load, href, hidesReferrer);
        }

        public void Print()
        {
            if (IsShown)
                _page.PrintFromScript(_load);
        }

        public IReadOnlyList<HtmlElement> ElementsAt(float x, float y)
        {
            if (Layout() is not { } layout)
                return [];
            Engine.Realm.Interpreter.RequestCheck();
            List<HtmlElement> found = _page.ElementsAt(_load, layout, x, y);
            Heap.Allocate((long)found.Count * Heap.ValueBytes);
            return found;
        }

        public (TextAnchor Anchor, TextAnchor Focus)? Selection
        {
            get => IsShown ? _page._selection?.Ends : null;
            set
            {
                if (!IsShown || _page._selection is not { } selection)
                    return;
                // A page has one selection, and the focused field's goes when a script sets the page's.
                if (_page.OwnField is { IsText: true } focused && focused.SelectionStart != focused.SelectionEnd)
                {
                    focused.SelectionStart = focused.SelectionEnd = 0;
                    _page._paintDirty = true;
                    _page._editorStale |= _page._editorOpen == focused;
                }
                if (value is { } ends)
                    selection.Select(ends.Anchor, ends.Focus);
                else
                    selection.Clear();
            }
        }
    }
}
