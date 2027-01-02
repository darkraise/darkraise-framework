using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Selection, zoom and the viewport, fragments, form fields, focus and the input a host dispatches (D11, D14).
public sealed partial class WebPage
{
    private double _viewWidth;
    private double _viewHeight;
    private double _deviceScale = 1;
    private double _zoom = 1;
    private CssColorScheme _colorScheme;
    private bool _prefersReducedMotion;

    // Kept as long as the element is: a script can make fields without end, and drop them.
    private ConditionalWeakTable<HtmlElement, FormFieldState> _fields = [];
    private Dictionary<HtmlElement, (float X, float Y)> _scrolled = new(ReferenceEqualityComparer.Instance);

    // Radio buttons that the markup or their place made checked, and not a click or a script: before anything reads what is
    // checked, the last one of a group unchecks the others.
    private readonly List<HtmlElement> _checkedRadios = [];
    private RadioGroups? _radios;
    private long _radiosVersion;
    private TextSelection? _selection;
    private HtmlElement? _focused;
    private HtmlElement? _pressed;

    // The select the button went down on, which opens its options when the button comes up on it.
    private FormFieldState? _pressedSelect;
    private FormFieldState? _pressedField;
    private bool _selecting;

    // Where a press on a link would begin a selection, until it becomes a drag.
    private TextPlace? _linkPlace;
    private (float X, float Y) _pressedAt;
    private bool _selectionMoved;
    private FormFieldState? _dragging;
    private string _dragStart = "";

    // Where the pointer last had a range's thumb.
    private float? _draggedTo;
    private HtmlElement? _scrollTarget;
    private bool _scrollTargetIsFragment;

    // Where Tab goes on from, and the element pressed last, around which the keys scroll while nothing has the focus.
    private FocusStart? _start;
    private HtmlElement? _pressedLast;

    // The elements with autofocus that scripts put into the document since the last update, and whether one took the focus or
    // came too late: a document gives it once.
    private const int MaxAutofocusing = 256;

    private readonly List<HtmlElement> _autofocusing = [];
    private bool _autofocusSpent;
    private string _cursor = "default";

    /// <summary>
    /// Raised when a link leaves the page, or with a <see cref="WebPageOptions.Network"/> a form that is sent; the host decides
    /// what to open.
    /// </summary>
    public event EventHandler<WebNavigationEventArgs>? NavigationRequested;

    // Raised for the input and change events of the page's fields, whether scripts listen or not, for tests.
    internal event Action<HtmlElement, string>? EventDispatched;

    /// <summary>Gets or sets the zoom, from 0.25 to 5: the viewport in CSS pixels is the view's size divided by it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">When set outside 0.25 to 5.</exception>
    /// <exception cref="InvalidOperationException">Used off the owner thread.</exception>
    public double Zoom
    {
        get
        {
            CheckAccess();
            return _zoom;
        }
        set => SetZoom(value, 0, 0);
    }

    /// <summary>Gets or sets the colour scheme <c>prefers-color-scheme</c> reads; a change restyles the page.</summary>
    /// <exception cref="InvalidOperationException">Used off the owner thread.</exception>
    public CssColorScheme ColorScheme
    {
        get
        {
            CheckAccess();
            return _colorScheme;
        }
        set
        {
            CheckAccess();
            if (_colorScheme == value)
                return;
            _colorScheme = value;
            ApplyMedia();
        }
    }

    /// <summary>
    /// Gets or sets whether <c>prefers-reduced-motion</c> reads <c>reduce</c>; a change restyles the page.
    /// </summary>
    /// <exception cref="InvalidOperationException">Used off the owner thread.</exception>
    public bool PrefersReducedMotion
    {
        get
        {
            CheckAccess();
            return _prefersReducedMotion;
        }
        set
        {
            CheckAccess();
            if (_prefersReducedMotion == value)
                return;
            _prefersReducedMotion = value;
            if (_current is { } page)
                SetMotion(page);
            ApplyMedia();
        }
    }

    /// <summary>Gets the selected text as plain text, with a line break between blocks; empty when nothing is selected.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public string SelectedText
    {
        get
        {
            CheckAccess();
            string text = FocusedFrame?.Page.SelectedText ?? "";
            return text.Length > 0 ? text : OwnSelectedText;
        }
    }

    // Without the frames', which the scripts of the page may not read.
    private string OwnSelectedText => _selection?.Text() ?? "";

    /// <summary>
    /// Gets or sets the selection highlight where the page's <c>::selection</c> sets no background, as after a theme
    /// switch of the host. It starts as <see cref="WebPageOptions.SelectionColor"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Used off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public DisplayColor SelectionColor
    {
        get
        {
            CheckAccess();
            return _selectionColor;
        }
        set
        {
            CheckAccess();
            if (value == _selectionColor)
                return;
            _selectionColor = value;
            _paintDirty = true;
        }
    }

    /// <summary>
    /// Gets the CSS cursor for the pointer's last position: the element's <c>cursor</c>, or for <c>auto</c>
    /// <c>pointer</c> over a link, <c>text</c> over text and <c>default</c> elsewhere.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public string Cursor
    {
        get
        {
            CheckAccess();
            return _cursor;
        }
    }

    /// <summary>
    /// Gets the text to show beside the pointer: the <c>title</c> attribute of the nearest element under it that has one, or
    /// the <c>title</c> child of an SVG element; null when there is none, or an empty one.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public string? HoveredTitle
    {
        get
        {
            CheckAccess();
            if (_pointerFrame is { } frame)
                return frame.Shown.HoveredTitle;
            for (HtmlElement? at = _pointer is null || _overIsGone ? null : _over; at is not null; at = FlatTree.Parent(at))
                if (TitleOf(at) is { } title)
                    return string.IsNullOrWhiteSpace(title) ? null : title;
            return null;
        }
    }

    private static string? TitleOf(HtmlElement element)
    {
        if (!element.IsSvg)
            return element.GetAttributeValue("title");
        for (HtmlNode? node = element.FirstChild; node is not null; node = node.NextSibling)
            if (node is HtmlElement { IsSvg: true, LocalName: "title" } title)
                return string.Join(' ', title.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return null;
    }

    /// <summary>Gets the element that has the page's focus, or null.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public HtmlElement? FocusedElement
    {
        get
        {
            CheckAccess();
            return _focused;
        }
    }

    /// <summary>Gets the focused form field, or null when the focus is elsewhere or nowhere.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public FormFieldState? FocusedField
    {
        get
        {
            CheckAccess();
            return FocusedFrame is { } frame ? frame.Page.FocusedField : OwnField;
        }
    }

    private FormFieldState? OwnField => _focused is null ? null : FieldOf(_focused);

    /// <summary>
    /// Gets the text field that the last press of the primary button acts on, or null when a script cancelled that press, the
    /// field is disabled or the press was elsewhere. A host that edits the field in a control of its own places the caret
    /// there and selects by the pointer only while this is that field.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public FormFieldState? PressedField
    {
        get
        {
            CheckAccess();
            return _pressFrame is { } frame ? frame.Shown.PressedField : _pressedField;
        }
    }

    // The environment the loaded document is styled in: the view divided by the zoom, the device pixels of a CSS pixel, and
    // what the user prefers.
    private CssMedia Media =>
        new()
        {
            ViewportWidth = _viewWidth / _zoom,
            ViewportHeight = _viewHeight / _zoom,
            DevicePixelRatio = _zoom * _deviceScale,
            Zoom = _zoom,
            ColorScheme = _colorScheme,
            PrefersReducedMotion = _prefersReducedMotion,
            CanHover = _options.Media.CanHover,
            IsPrint = _options.Media.IsPrint,
        };

    /// <summary>Sets the size of the view the page is shown in and its device scale; a change lays the page out again.</summary>
    /// <param name="width">The view's width in device-independent pixels.</param>
    /// <param name="height">The view's height in device-independent pixels.</param>
    /// <param name="deviceScale">
    /// Device pixels per device-independent pixel: with the zoom, the page's <c>devicePixelRatio</c>, which images are
    /// decoded for and lines are whole pixels of.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value is not positive and finite.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void SetViewport(double width, double height, double deviceScale = 1)
    {
        CheckAccess();
        Positive(width, nameof(width));
        Positive(height, nameof(height));
        Positive(deviceScale, nameof(deviceScale));
        if (width == _viewWidth && height == _viewHeight && deviceScale == _deviceScale)
            return;
        bool wasUnsized = (_viewWidth <= 1 || _viewHeight <= 1) && width > 1 && height > 1;
        (_viewWidth, _viewHeight, _deviceScale) = (width, height, deviceScale);
        if (wasUnsized && _frame is null or { Width: <= 1 } or { Height: <= 1 })
            ResumeUnsized();
        ApplyMedia();
    }

    /// <summary>Zooms about a point of the viewport, keeping the document under it in place (UX-6).</summary>
    /// <param name="zoom">The new zoom, from 0.25 to 5.</param>
    /// <param name="anchorX">The point's x in CSS pixels at the current zoom.</param>
    /// <param name="anchorY">The point's y in CSS pixels at the current zoom.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="zoom"/> is outside 0.25 to 5.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void SetZoom(double zoom, float anchorX, float anchorY)
    {
        CheckAccess();
        if (!(zoom >= WebZoom.Minimum && zoom <= WebZoom.Maximum))
            throw new ArgumentOutOfRangeException(nameof(zoom), zoom, "The zoom must be from 0.25 to 5.");
        if (zoom == _zoom)
            return;
        float ratio = (float)(_zoom / zoom);
        _scrollX += anchorX - anchorX * ratio;
        _scrollY += anchorY - anchorY * ratio;
        _zoom = zoom;
        ApplyMedia();
    }

    private static void Positive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(name, value, "The value must be positive and finite.");
    }

    // The new environment restyles the page, and its links are asked for again: a sheet whose media first matches
    // now is read (the loop the load ran).
    private void ApplyMedia()
    {
        _layoutDirty = true;
        if (_loading is { Document: not null, Styles: not null } loading)
        {
            loading.Styles.Media = Media;
            loading.Images?.MediaChanged();
        }
        if (_current is { } current)
        {
            current.Styles.Media = Media;
            current.Images.MediaChanged();
            LoadSheets(current);
        }
    }

    /// <summary>Gets where the first element matching a selector is, as the latest layout placed it.</summary>
    /// <param name="selectors">A selector list.</param>
    /// <returns>Its border box in CSS pixels from the viewport's top left, or null when nothing matches or has a box.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public DisplayRect? BoxOf(string selectors)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(selectors);
        if (_current is not { } page || page.Document.QuerySelector(selectors) is not { } element)
            return null;
        return _layout?.BorderBox(element) is { } box ? new DisplayRect(box.X, box.Y, box.Width, box.Height) : null;
    }

    // More than anything shows of it. A host and the history ask for it often, and a page can make it as long as its memory lasts.
    private const int MaxTitle = 4096;
    private const int MaxTitleRead = 16 * MaxTitle;

    /// <summary>
    /// Gets the loaded document's title: its first <c>title</c> element's text, white space collapsed, and its first 4,096
    /// characters alone; empty without one.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public string Title
    {
        get
        {
            CheckAccess();
            if (_current?.Document.QuerySelector("title") is not { } title)
                return "";
            var line = new StringBuilder();
            int read = 0;
            bool isBetween = false;
            foreach (HtmlTextNode text in title.Descendants().OfType<HtmlTextNode>())
            {
                foreach (char letter in text.InnerText)
                {
                    if (read++ == MaxTitleRead || line.Length == MaxTitle)
                        return Whole(line);
                    if (letter is ' ' or '\t' or '\n' or '\r' or '\f')
                    {
                        isBetween = line.Length > 0;
                        continue;
                    }
                    if (isBetween)
                        line.Append(' ');
                    isBetween = false;
                    line.Append(letter);
                }
            }
            return line.ToString();

            static string Whole(StringBuilder line) =>
                line.Length > 0 && char.IsHighSurrogate(line[^1]) ? line.ToString(0, line.Length - 1) : line.ToString();
        }
    }

    /// <summary>
    /// Scrolls the page, or the first scroll container or text area matching a selector, to an offset, as <c>scrollTo</c>
    /// does with <c>behavior: 'instant'</c>; the next <see cref="Update"/> paints it.
    /// </summary>
    /// <param name="selectors">A selector list naming a scroll container or a text area, or null for the page.</param>
    /// <param name="x">CSS pixels from the left of the scrollable area, clamped to it.</param>
    /// <param name="y">CSS pixels from the top of the scrollable area, clamped to it.</param>
    /// <returns>Whether it scrolled there: false when no page is laid out, an offset is not finite, nothing matches, or the match does not scroll.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool ScrollTo(string? selectors, float x, float y)
    {
        CheckAccess();
        if (_layout is null || _current is not { } page || !float.IsFinite(x) || !float.IsFinite(y))
            return false;
        if (selectors is null)
        {
            StopGlide(null);
            _layout.ScrollTo(null, x, y);
            (_scrollX, _scrollY) = (_layout.ScrollX, _layout.ScrollY);
            _paintDirty = true;
            return true;
        }
        if (page.Document.QuerySelector(selectors) is not { } element)
            return false;
        StopGlide(element);
        return ScrollElement(_layout, element, x, y);
    }

    /// <summary>
    /// Moves the focus to the first element matching a selector as the keyboard does: it shows <c>:focus-visible</c>, a text
    /// field's caret stands at its end, and the next <see cref="Update"/> scrolls it into view.
    /// </summary>
    /// <param name="selectors">A selector list.</param>
    /// <returns>Whether the focus moved there: false when the match cannot take focus or nothing matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool FocusElement(string selectors)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(selectors);
        if (_current is not { } page || page.Document.QuerySelector(selectors) is not { } element || !IsFocusable(element))
            return false;
        if (!Hold(() => FocusFromHost(element)))
            FocusFromHost(element);
        return true;
    }

    private void FocusFromHost(HtmlElement element)
    {
        bool again = element == _focused;
        Focus(element, visible: true, byKey: true, caretAtEnd: true);
        if (!again || OwnField is not { IsText: true } field)
            return;
        SetFieldSelection(field, field.Value.Length, field.Value.Length);
        RevealCaret(field);
        AskEditor(field);
        _editorStale |= _editorOpen == field;
    }

    /// <summary>
    /// Scrolls to a fragment's target as following a <c>#fragment</c> link does: the element with that id, else the
    /// first <c>a</c> with that name, its top less its <c>scroll-margin-top</c> at the top of the viewport and of each scroll
    /// container it is in, and makes it the <c>:target</c>. It takes the focus when it can, and otherwise the focused element
    /// loses it. An empty fragment, or <c>top</c> naming no element, scrolls the page to the top. With any other name nothing
    /// is the <c>:target</c> any more.
    /// </summary>
    /// <param name="fragment">The fragment, without the <c>#</c>; percent-escapes are decoded.</param>
    /// <returns>Whether the page scrolls: false when nothing has that name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fragment"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool ScrollToFragment(string fragment)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(fragment);
        if (_current is not { } page)
            return false;
        if (!Hold(() => MoveToFragment(page, fragment, isReplacing: false)))
            return MoveToFragment(page, fragment, isReplacing: false);
        string name = Uri.UnescapeDataString(fragment);
        return FragmentTarget(page, name) is not null || NamesTop(name);
    }

    private static HtmlElement? FragmentTarget(Load page, string name) =>
        name.Length == 0
            ? null
            : page.Document.GetElementById(name)
                ?? page.Document.QuerySelectorAll("a[name]").FirstOrDefault(a => a.GetAttributeValue("name") == name);

    private static bool NamesTop(string name) => name.Length == 0 || name.Equals("top", StringComparison.OrdinalIgnoreCase);

    private bool MoveToFragment(Load page, string fragment, bool isReplacing)
    {
        _restoring = null;
        if (page.Scripting?.Dom is not { } dom)
        {
            string hash = "#" + fragment;
            if (hash != page.Identity.Hash)
            {
                if (!isReplacing)
                    PushEntry(page);
                page.Entry.Hash = page.Identity.Hash = hash;
                HistoryMoved();
            }
            return ShowFragment(page, fragment);
        }
        if (!dom.MoveTo("#" + fragment, isReplacing))
            return false;
        bool found = ShowFragment(page, fragment);
        dom.Moved();
        return found;
    }

    // HTML §6.10: what hides a fragment's target until it is found shows it: a closed details, and hidden="until-found".
    private static void Reveal(Load page, HtmlElement target)
    {
        List<HtmlElement> hiding = [];
        for (HtmlElement? at = target, inner = null; at is not null; (inner, at) = (at, FlatTree.Parent(at)))
            if (
                IsHiddenUntilFound(at)
                || at.LocalName == "details" && !at.HasAttribute("open") && inner is not null && !IsSummary(inner)
            )
                hiding.Add(at);
        foreach (HtmlElement element in hiding)
            if (!IsHiddenUntilFound(element))
                element.SetAttribute("open", "");
            else
            {
                page.Scripting?.Dom?.Fire(element, EventInterface.Event, "beforematch", bubbles: true, cancelable: false);
                element.RemoveAttribute("hidden");
            }

        static bool IsHiddenUntilFound(HtmlElement element) =>
            "until-found".Equals(element.GetAttributeValue("hidden"), StringComparison.OrdinalIgnoreCase);
    }

    private bool ShowFragment(Load page, string fragment)
    {
        string name = Uri.UnescapeDataString(fragment);
        HtmlElement? target = FragmentTarget(page, name);
        if (target is not null)
            Reveal(page, target);
        if (!IsLive(page))
            return false;
        page.Styles.SetTarget(target);
        if (target is null && !NamesTop(name))
            return false;
        _start = target is null ? null : new FocusStart(target);
        if (target is null)
        {
            _scrollTarget = null;
            if (_layout is { } layout)
                ScrollBox(layout, null, 0, 0, ScrollBehavior.Auto);
            else
                (_scrollX, _scrollY) = (0, 0);
            _paintDirty = true;
            return true;
        }
        _scrollTarget = target;
        _scrollTargetIsFragment = true;
        _paintDirty = true;
        // :target may be what shows it.
        LayOut(page);
        Focus(IsFocusable(target) ? target : null, ShowsFocus, byKey: false);
        return true;
    }

    // A fragment's target goes to the top; a focused element is scrolled into view where it is out of it. Whether there was one.
    private bool ApplyPendingScroll()
    {
        if (_scrollTarget is not { } target || _layout is not { } layout)
            return false;
        _scrollTarget = null;
        ScrollIntoView(
            layout,
            target,
            _scrollTargetIsFragment ? "start" : "shown",
            _scrollTargetIsFragment ? "nearest" : "touched",
            ScrollBehavior.Auto
        );
        _fragmentAt =
            _scrollTargetIsFragment && !IsGliding && _current is { HasEnded: false } ? (target, _scrollX, _scrollY) : null;
        return true;
    }

    // The least that shows it; what is longer than the view is brought in by its nearer end, and left where it covers it.
    private static float Nearest(float start, float end, float view) =>
        start < 0 ? Math.Min(0, Math.Max(start, end - view))
        : end > view ? Math.Min(end - view, start)
        : 0;

    // After a new layout: the page's and each scroll container's offsets as they were, clamped to the new sizes.
    private void RestoreScrolling()
    {
        if (_scrollX == 0 && _scrollY == 0 && _scrolled.Count == 0)
            return;
        _layout!.MoveTo(null, _scrollX, _scrollY);
        (_scrollX, _scrollY) = (_layout.ScrollX, _layout.ScrollY);
        foreach ((HtmlElement element, (float x, float y)) in _scrolled.ToList())
        {
            if (_layout.ScrollerOf(element) is null)
            {
                if (!DomBindings.IsInPage(element))
                    _scrolled.Remove(element);
                continue;
            }
            _layout.MoveTo(element, x, y);
        }
        _layout.Moved();
    }

    private void ResetInteraction(Load load)
    {
        ClearInteraction();
        _find?.Forget();
        _selection = new TextSelection(load.Document, load.Styles, RunsScriptsOf(load)) { Moved = SelectionMoved };
        load.Styles.Context.IsChecked = IsCheckedNow;
        load.Styles.Context.IsIndeterminate = IsIndeterminateNow;
        load.Styles.Context.IsModal = IsModalNow;
        load.Styles.Context.IsPopoverOpen = _openPopovers.ContainsKey;
        load.Styles.Context.HasFieldState = HasFieldStateNow;
        SettleMarkup(load);
    }

    // Of the radio buttons of a group the last one checked stays so, and of the details of one name the first one open.
    private void SettleMarkup(Load load)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var closed = new List<HtmlElement>();
        foreach (HtmlElement element in FlatTree.ComposedDescendants(load.Document).OfType<HtmlElement>())
        {
            if (element.LocalName == "input" && element.HasAttribute("checked"))
                RadioCame(element);
            else if (NameOfOpen(element) is { } name && !names.Add(name))
                closed.Add(element);
        }
        foreach (HtmlElement details in closed)
            details.RemoveAttribute("open");
    }

    private static string? NameOfOpen(HtmlElement details) =>
        details.LocalName == "details"
        && details.HasAttribute("open")
        && details.GetAttributeValue("name") is { Length: > 0 } name
            ? name
            : null;

    // Of the details of one name in a tree one is open at most (HTML §4.11.1): the one that just opened.
    private static void DetailsOpened(HtmlElement details)
    {
        if (NameOfOpen(details) is not { } name)
            return;
        List<HtmlElement> others =
        [
            .. DomBindings.Elements(DomBindings.RootOf(details)).Where(e => e != details && NameOfOpen(e) == name),
        ];
        foreach (HtmlElement other in others)
            other.RemoveAttribute("open");
    }

    // Of the details that came to a tree open, or took another name there, those whose name an open one has are closed.
    private static void DetailsCame(IReadOnlyList<HtmlElement> came)
    {
        List<HtmlElement> named = [.. came.Where(details => NameOfOpen(details) is not null)];
        if (named.Count == 0)
            return;
        var newcomers = new HashSet<HtmlElement>(named, ReferenceEqualityComparer.Instance);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (HtmlElement element in DomBindings.Elements(DomBindings.RootOf(named[0])))
            if (NameOfOpen(element) is { } name && !newcomers.Contains(element))
                names.Add(name);
        foreach (HtmlElement details in named)
            if (!names.Add(NameOfOpen(details)!))
                details.RemoveAttribute("open");
    }

    private void ClearInteraction()
    {
        _fields = [];
        _checkedRadios.Clear();
        _radios = null;
        _formControls = null;
        _groupStates.Clear();
        _activatedAt = null;
        _alertsShown = 0;
        ClearRequests();
        ClearEvents();
        _scrolled = new(ReferenceEqualityComparer.Instance);
        StopGlides();
        _selection = null;
        _focused = null;
        _pressed = null;
        _pressedSelect = null;
        _pressedField = null;
        _selecting = false;
        _linkPlace = null;
        _dragging = null;
        _scrollTarget = null;
        _start = null;
        _pressedLast = null;
        _autofocusing.Clear();
        _autofocusSpent = false;
        _editorWanted = false;
        _cursor = "default";
    }

    // :checked as the fields hold it: a checkbox's or radio's checkedness, an option's being chosen. A checkbox that shows
    // neither is not :checked.
    private bool IsCheckedNow(HtmlElement element)
    {
        if (element.LocalName == "option")
        {
            if (SelectOptions.SelectOf(element) is { } select)
                FieldOf(select);
            return OptionState.IsSelected(element);
        }
        return FieldOf(element) is { IsChecked: true } field && !(field.Kind == FormFieldKind.CheckBox && field.IsIndeterminate);
    }

    // A checkbox that shows a dash, or a radio button of a group in which none is chosen.
    private bool IsIndeterminateNow(HtmlElement element) =>
        FieldOf(element) switch
        {
            { Kind: FormFieldKind.CheckBox } field => field.IsIndeterminate,
            { Kind: FormFieldKind.Radio } field => !StateOfGroup(field).HasChecked,
            _ => false,
        };

    /// <summary>Gets a form field's state, made from its markup the first time it is asked for.</summary>
    /// <param name="element">An element of the loaded document.</param>
    /// <returns>The state, or null when the element is not a form field (a button, a hidden input) or nothing is loaded.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public FormFieldState? FieldOf(HtmlElement element)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(element);
        if (_current is null)
            return null;
        SettleRadios();
        if (_fields.TryGetValue(element, out FormFieldState? field))
            return field;
        field = FormFieldState.FromMarkup(element);
        if (field is not null)
            _fields.Add(element, field);
        return field;
    }

    /// <summary>Gets the state of the first form field matching a selector.</summary>
    /// <param name="selectors">A selector list.</param>
    /// <returns>The state, or null when nothing matches or the match is not a form field.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public FormFieldState? FieldOf(string selectors)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(selectors);
        return _current?.Document.QuerySelector(selectors) is { } element ? FieldOf(element) : null;
    }

    /// <summary>
    /// Sets a field's value as the user's edit (the host's field editor reports through it): the value is sanitized for
    /// its kind, what it adds past <c>maxlength</c> or that a number field does not take is left out (the editor is then given
    /// the field's value again), a text field's caret goes to the end, and <c>input</c> fires when it changed; <c>change</c> fires with it
    /// for a range or a select, and for a text field when it loses focus or Enter commits it. A field of a page no longer
    /// loaded is left alone.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The new value; for a select, the value of the option to choose.</param>
    /// <param name="caret">
    /// Where the user's caret stands in the host's editor after the edit, in UTF-16 units of the value; null for a value
    /// that does not come from the editor, which then takes it over.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void SetFieldValue(FormFieldState field, string value, int? caret = null)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        if (PageOf(field) is var owner && !ReferenceEquals(owner, this))
        {
            owner.SetFieldValue(field, value, caret);
            return;
        }
        if (!Hold(() => EditField(field, value, caret)))
            EditField(field, value, caret);
    }

    // Whether a field is the loaded document's: a host can hold one longer than its page lives, whose scripts nothing would
    // keep to their time any more.
    private bool IsCurrent(FormFieldState field) =>
        _current is { } page && ReferenceEquals(field.Element.OwnerDocument, page.Document);

    private void EditField(FormFieldState field, string value, int? caret)
    {
        if (!IsCurrent(field))
            return;
        switch (field.Kind)
        {
            case FormFieldKind.Select or FormFieldKind.ListBox:
                int index = field.OptionElements.ToList().FindIndex(option => FormFieldState.OptionValue(option) == value);
                if (index >= 0)
                    SetSelectedIndex(field, index);
                return;
            case FormFieldKind.Range:
                if (
                    double.TryParse(
                        value,
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out double number
                    )
                )
                    SetRange(field, number, change: true);
                return;
            case FormFieldKind.CheckBox or FormFieldKind.Radio:
                return;
        }
        string sanitized =
            field.Kind == FormFieldKind.TextArea ? FormFieldState.LineFeeds(value) : FormFieldState.StripNewlines(value);
        if (sanitized == field.Value)
            return;
        // The user edits in the host's editor, which knows its caret. What is taken back out of view stays there in browsers.
        if (caret is not null && !_editorUndoes)
            AskEditor(field);
        (string accepted, int? cut) = field.AcceptEdit(sanitized);
        _editorStale |= (caret is null || cut is not null) && _editorOpen == field;
        if (accepted == field.Value)
            return;
        field.Value = accepted;
        field.SelectionStart = field.SelectionEnd = Math.Clamp(cut ?? caret ?? accepted.Length, 0, accepted.Length);
        Changed(field, change: false, "insertText");
    }

    /// <summary>Sets a text field's selection, clamped to its value; the caret when start equals end.</summary>
    /// <param name="field">The field.</param>
    /// <param name="start">Where the selection starts, in UTF-16 units.</param>
    /// <param name="end">Where it ends.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void SetFieldSelection(FormFieldState field, int start, int end)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(field);
        if (PageOf(field) is var owner && !ReferenceEquals(owner, this))
        {
            owner.SetFieldSelection(field, start, end);
            return;
        }
        int length = field.Value.Length;
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, 0, length);
        (start, end) = start <= end ? (start, end) : (end, start);
        bool selects = start < end && (start, end) != (field.SelectionStart, field.SelectionEnd) && IsCurrent(field);
        (field.SelectionStart, field.SelectionEnd) = (start, end);
        if (selects)
            _current?.Scripting?.Dom.Queue(field.Element, EventInterface.Event, "select", bubbles: true);
    }

    /// <summary>
    /// Tells how far the host's editor scrolled a text area's text: the page shows the text there once the editor is gone, and
    /// its scripts read it as <c>scrollTop</c>.
    /// </summary>
    /// <param name="field">The text area; any other field, and one of an earlier page, is left alone.</param>
    /// <param name="y">How far down, in CSS pixels, clamped to the text.</param>
    /// <returns>The offset the page holds then, as a later <see cref="FieldEditorPlacement"/> of the field gives it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public float SetFieldScroll(FormFieldState field, float y)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(field);
        if (PageOf(field) is var owner && !ReferenceEquals(owner, this))
            return owner.SetFieldScroll(field, y);
        if (field.Kind != FormFieldKind.TextArea || !IsCurrent(field) || _layout is not { } layout)
            return 0;
        if (float.IsFinite(y))
            ScrollElement(layout, field.Element, 0, y);
        float now = layout.ScrollerOf(field.Element)?.ScrollY ?? 0;
        if (_editorOpen == field)
            _editorPlacement = _editorPlacement! with { ScrollY = now };
        return now;
    }

    // Scrolls a text area the least that shows the line its caret is on.
    private void RevealCaret(FormFieldState field)
    {
        if (field.Kind != FormFieldKind.TextArea || _layout is not { } layout || layout.ScrollerOf(field.Element) is not { } box)
            return;
        (float top, float bottom) = layout.LineAt(box, field.SelectionEnd);
        ScrollElement(layout, field.Element, 0, box.ScrollY + Nearest(top - box.ScrollY, bottom - box.ScrollY, box.ClientHeight));
    }

    /// <summary>Chooses a select's option, as choosing it in its popup does: <c>input</c> and <c>change</c> fire when it changed.</summary>
    /// <param name="field">A select of the loaded page; one of an earlier page is left alone.</param>
    /// <param name="index">The option's index among <see cref="FormFieldState.Options"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not an option's index.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void SetSelectedIndex(FormFieldState field, int index)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(field);
        if (PageOf(field) is var owner && !ReferenceEquals(owner, this))
        {
            owner.SetSelectedIndex(field, index);
            return;
        }
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, field.Options.Count);
        if (!Hold(() => Choose(field, index)))
            Choose(field, index);
    }

    private void Choose(FormFieldState field, int index)
    {
        if (!IsCurrent(field) || index >= field.OptionElements.Count || !field.Choose(index))
            return;
        _current?.Styles.CheckedStateChanged(field.Element);
        Changed(field, change: true);
    }

    /// <summary>
    /// Types text into the focused text field, replacing its selection; <c>input</c> fires. What passes the field's
    /// <c>maxlength</c>, and what a number field does not take, is left out.
    /// </summary>
    /// <param name="text">The text typed.</param>
    /// <returns>Whether a text field took it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool DispatchTextInput(string text)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(text);
        if (Hold(() => TypeAnywhere(text)))
            return true;
        return TypeAnywhere(text);
    }

    private bool TypeAnywhere(string text) => FocusedFrame is { } frame ? frame.Page.DispatchTextInput(text) : Type(text);

    private bool Type(string text)
    {
        if (_current is not { } page || !FixFocus(page))
            return false;
        if (_textBlocked || text.Length == 0 || OwnField is not { IsText: true, IsDisabled: false, IsReadOnly: false } field)
            return false;
        AskEditor(field);
        Insert(field, field.Kind == FormFieldKind.TextArea ? FormFieldState.LineFeeds(text) : FormFieldState.StripNewlines(text));
        return true;
    }

    // Puts what the field takes of a text the user enters in the place of the selection.
    private void Insert(FormFieldState field, string text, string inputType = "insertText")
    {
        int length = field.Value.Length;
        string accepted = field.Accept(text, Math.Min(field.SelectionEnd, length) - Math.Min(field.SelectionStart, length));
        if (accepted.Length > 0)
            Replace(field, accepted, inputType);
    }

    private void Replace(FormFieldState field, string text, string inputType = "insertText")
    {
        string value = field.Value;
        int start = Math.Min(field.SelectionStart, value.Length);
        int end = Math.Min(field.SelectionEnd, value.Length);
        field.Value = string.Concat(value.AsSpan(0, start), text, value.AsSpan(end));
        field.SelectionStart = field.SelectionEnd = start + text.Length;
        RevealCaret(field);
        _editorStale |= _editorOpen == field;
        Changed(field, change: false, inputType, text.Length > 0 ? text : null);
    }

    // A user change: input fires, change too for the fields that commit at once.
    private void Changed(FormFieldState field, bool change, string? inputType = null, string? data = null)
    {
        _paintDirty = true;
        field.IsDirty = field.IsUserEdited = true;
        FieldStatesChanged(field);
        Load? page = _current;
        EventDispatched?.Invoke(field.Element, "input");
        if (page?.Scripting is { Dom: { } dom })
        {
            if (inputType is null)
                dom.Fire(field.Element, EventInterface.Event, "input", bubbles: true, cancelable: false);
            else
                dom.Fire(
                    field.Element,
                    EventInterface.Input,
                    "input",
                    bubbles: true,
                    cancelable: false,
                    ("inputType", inputType),
                    ("data", data is null ? JsValue.Null : data)
                );
        }
        if (change && ReferenceEquals(_current, page))
            Commit(field);
    }

    private void Commit(FormFieldState field)
    {
        if (field.IsText && field.Value == field.CommittedValue)
            return;
        field.CommittedValue = field.Value;
        field.IsUserJudged = true;
        FieldStatesChanged(field);
        FireChange(field.Element);
    }

    private void FireChange(HtmlElement element)
    {
        EventDispatched?.Invoke(element, "change");
        if (_current is { } page)
            Fire(page, element, EventInterface.Event, "change");
    }

    private void SetChecked(FormFieldState field, bool value)
    {
        if (field.IsChecked == value)
            return;
        field.IsChecked = value;
        field.IsCheckedDirty = true;
        _groupStates.Clear();
        _current?.Styles.CheckedStateChanged(field.Element);
        FieldStatesChanged(field);
        _paintDirty = true;
    }

    private void SetIndeterminate(FormFieldState field, bool value)
    {
        if (field.IsIndeterminate == value)
            return;
        field.IsIndeterminate = value;
        _current?.Styles.CheckedStateChanged(field.Element);
        _paintDirty = true;
    }

    // A radio button's group, in its own tree whether the document holds it or not.
    private List<FormFieldState> Group(FormFieldState radio)
    {
        if (_current is null || !RadioGroups.IsGrouped(radio.Element))
            return [radio];
        IReadOnlyList<HtmlElement> group = RadiosOf(DomBindings.RootOf(radio.Element)).Of(radio.Element);
        return group.Count == 0 ? [radio] : [.. group.Select(e => FieldOf(e)!)];
    }

    // The radio buttons of a tree, found again once its elements, or what groups them, changed: the scripts' document tells.
    private RadioGroups RadiosOf(HtmlNode root)
    {
        if (_current?.Scripting?.Dom is not { NameVersion: var version })
            version = 0;
        if (_radios is not { } radios || !ReferenceEquals(radios.Root, root) || _radiosVersion != version)
        {
            (_radios, _radiosVersion) = (radios = new RadioGroups(root), version);
            _groupStates.Clear();
        }
        return radios;
    }

    private const int MaxWaitingRadios = 1024;

    private void RadioCame(HtmlElement element)
    {
        if (!RadioGroups.IsGrouped(element))
            return;
        if (_checkedRadios.Count >= MaxWaitingRadios)
            SettleRadios();
        _checkedRadios.Add(element);
    }

    private bool SettleRadios()
    {
        if (_checkedRadios.Count == 0)
            return false;
        HtmlElement[] came = [.. _checkedRadios];
        _checkedRadios.Clear();
        var trees = new Dictionary<HtmlNode, RadioGroups>(ReferenceEqualityComparer.Instance);
        var last = new Dictionary<IReadOnlyList<HtmlElement>, HtmlElement>(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement radio in came)
        {
            if (FieldOf(radio) is not { IsChecked: true })
                continue;
            HtmlNode root = DomBindings.RootOf(radio);
            if (!trees.TryGetValue(root, out RadioGroups? groups))
                trees[root] = groups = RadiosOf(root);
            if (groups.Of(radio) is { Count: > 1 } group)
                last[group] = radio;
        }
        foreach ((IReadOnlyList<HtmlElement> group, HtmlElement radio) in last)
        foreach (HtmlElement other in group)
            if (other != radio && FieldOf(other) is { IsChecked: true } field)
                SetChecked(field, false);
        return true;
    }

    private void SetRange(FormFieldState field, double value, bool change)
    {
        string text = FormFieldState.Format(field.Snap(value));
        if (text == field.Value)
            return;
        field.Value = text;
        Changed(field, change);
    }

    // What the field paints: its value or placeholder, its checkedness and its range position.
    private FieldPaint? PaintOf(HtmlElement element)
    {
        if (FieldOf(element) is not { } field)
            return null;
        string? text = null;
        bool placeholder = false;
        ComputedStyle? style = null;
        switch (field.Kind)
        {
            case FormFieldKind.TextField or FormFieldKind.TextArea when field.Value.Length > 0:
                text = field.IsPassword ? new string('\u2022', field.Value.Length) : field.Value;
                break;
            case FormFieldKind.TextField or FormFieldKind.TextArea when field.Placeholder is { Length: > 0 } hint:
                text = FormFieldState.StripNewlines(hint);
                placeholder = true;
                style = _current!.Styles.GetComputedStyle(element, "::placeholder");
                break;
            case FormFieldKind.Select when field.SelectedIndex >= 0:
                text = field.Options[field.SelectedIndex];
                break;
        }
        if (field.List is { } list)
            list.Selected = field.SelectedIndex;
        return new FieldPaint(
            text,
            placeholder,
            style,
            field.IsChecked,
            field.Kind == FormFieldKind.Range ? field.Fraction : 0,
            field.List,
            field.IsIndeterminate
        );
    }

    // Focus: the old element loses it (change fires first when its text changed), the new one takes it. A listener may move
    // the focus itself or take the page away, which ends this move.
    private void Focus(HtmlElement? element, bool visible, bool byKey, bool caretAtEnd = false)
    {
        if (_current is not { } page)
            return;
        if (element is not null)
            _start = new FocusStart(element);
        _pointerFocused &= !byKey;
        if (element == _focused)
        {
            page.Styles.SetFocused(element, visible || element is not null && page.Styles.Context.FocusVisible);
            return;
        }
        if (_focused is { } old && FieldOf(old) is { } left)
        {
            left.IsFocused = false;
            if (left.IsText)
                Commit(left);
            if (!IsLive(page) || _focused is not null && _focused != old)
                return;
            // A change listener that rendered its list anew took the old field away: the focus still goes where it was going.
            if (_focused is null && element is not null)
            {
                LayOut(page);
                if (!IsFocusable(element))
                    return;
            }
        }
        HtmlElement? from = _focused;
        if (from is not null)
        {
            _focused = null;
            _editorWanted = false;
            page.FrameOf(from)?.Page.LoseFocus();
            if (page.Scripting is not null)
            {
                page.Styles.SetFocused(null, visible: false);
                _paintDirty = true;
                FireFocus(page, from, "blur", element);
                if (IsLive(page) && _focused is null)
                    FireFocus(page, from, "focusout", element);
                if (!IsLive(page) || _focused is not null)
                    return;
                if (element is not null && !DomBindings.IsInPage(element))
                    element = null;
            }
        }
        _focused = element;
        _editorWanted = false;
        if (element is not null && FieldOf(element) is { } field)
        {
            field.IsFocused = true;
            field.CommittedValue = field.Value;
            if (field.IsText)
            {
                visible = true;
                _editorWanted = _editorAsked = !field.IsReadOnly;
                // A page has one selection, and the field's caret takes it.
                _selection?.Clear();
                // Tab selects a line of text, and goes back to a text area's caret.
                if (caretAtEnd)
                    field.SelectionStart = field.SelectionEnd = field.Value.Length;
                else if (byKey && field.Kind == FormFieldKind.TextField)
                    (field.SelectionStart, field.SelectionEnd) = (0, field.Value.Length);
                if (byKey)
                    RevealCaret(field);
            }
        }
        page.Styles.SetFocused(element, visible);
        if (byKey && element is not null)
        {
            _scrollTarget = element;
            _scrollTargetIsFragment = false;
        }
        _paintDirty = true;
        if (element is null)
            return;
        FireFocus(page, element, "focus", from);
        if (IsLive(page) && _focused == element)
            FireFocus(page, element, "focusin", from);
    }

    private static void FireFocus(Load page, HtmlElement target, string type, HtmlElement? related)
    {
        if (page.Scripting is { Dom: { } dom } && dom.Hears(target, type))
            dom.Fire(
                target,
                EventInterface.Focus,
                type,
                bubbles: type is "focusin" or "focusout",
                cancelable: false,
                ("relatedTarget", dom.Wrap(related))
            );
    }

    // What a new layout changes of the focus. Whether the page is still the one shown.
    private bool SettleFocus(Load page)
    {
        LayOut(page);
        Autofocus(page);
        if (!IsLive(page) || !FixFocus(page))
            return false;
        LayOut(page);
        return true;
    }

    // An element that was disabled or hidden, or made inert, loses the focus (HTML §6.6.3, the focus fixup): no key reaches it
    // any more. Whether the page is still the one shown.
    private bool FixFocus(Load page)
    {
        if (_focused is not { } focused)
            return true;
        LayOut(page);
        if (_layout is not null && _layoutStopped is null && !IsFocusable(focused))
            Focus(null, visible: false, byKey: false);
        return IsLive(page);
    }

    // Whether an element takes focus from a click (Tab also needs a tabindex of 0 or more).
    private bool IsFocusable(HtmlElement element)
    {
        if (_layout?.BorderBox(element) is null || _current?.Styles.StyleOf(element) is not { } style || !style.IsVisible())
            return false;
        if (IsDisabledControl(element) || IsOutOfReach(element) || element.ShadowRoot is { DelegatesFocus: true })
            return false;
        for (HtmlElement child = element; FlatTree.Parent(child) is { } parent; child = parent)
            if (
                parent.LocalName == "details" && !parent.HasAttribute("open") && !IsSummary(child)
                || _layout.HidesContentOf(parent)
            )
                return false;
        if (element.HasAttribute("tabindex") && TabIndex(element) is not null)
            return true;
        return element.LocalName switch
        {
            "a" or "area" => element.HasAttribute("href"),
            "button" or "select" or "textarea" => true,
            "input" => element.GetAttributeValue("type")?.Equals("hidden", StringComparison.OrdinalIgnoreCase) != true,
            "summary" => IsSummary(element),
            "dialog" => element.HasAttribute("open"),
            "iframe" => _current.FrameOf(element) is { Notice: null },
            _ => false,
        };
    }

    // HTML §4.10.2: the elements a label can label.
    private static bool IsSummary(HtmlElement element) =>
        element.LocalName == "summary"
        && element.ParentElement is { LocalName: "details" } details
        && details.Children.FirstOrDefault(c => c.LocalName == "summary") == element;

    private static int? TabIndex(HtmlElement element) => WholeNumber(element.GetAttributeValue("tabindex"));

    // An attribute's number. Its minus is the hyphen under every system language.
    internal static int? WholeNumber(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : null;

    // The sequential focus order (HTML §6.6.3): positive tabindex values first, ascending, then the rest in document
    // order; a radio group is one stop, its checked radio or else its first.
    private List<HtmlElement> TabOrder(HtmlDocument document, RadioGroups radios)
    {
        if (document.DocumentElement is not { } root)
            return [];
        var stops = new List<HtmlElement>();
        var chosen = new Dictionary<IReadOnlyList<HtmlElement>, HtmlElement>(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement element in FlatTree.Descendants(root).OfType<HtmlElement>())
        {
            if (
                (TabIndex(element) ?? 0) < 0
                || IsInUnreachedTree(element)
                || !IsFocusable(element)
                || element.LocalName == "dialog" && TabIndex(element) is null
            )
                continue;
            if (radios.Of(element) is { Count: > 0 } group)
            {
                if (!chosen.TryGetValue(group, out HtmlElement? stop))
                    chosen[group] = stop =
                        group.FirstOrDefault(e => FieldOf(e) is { IsChecked: true } && IsFocusable(e)) ?? element;
                if (stop != element)
                    continue;
            }
            stops.Add(element);
        }
        return [.. stops.Where(e => TabIndex(e) > 0).OrderBy(e => TabIndex(e)), .. stops.Where(e => (TabIndex(e) ?? 0) == 0)];
    }

    // Whether Tab passes over the shadow tree an element is in: a host of a negative tabindex takes it along (HTML §6.6.3).
    private static bool IsInUnreachedTree(HtmlElement element)
    {
        if (element.OwnerDocument is not { HasShadowTrees: true })
            return false;
        for (HtmlNode node = element; DomBindings.RootOf(node) is HtmlShadowRoot tree; node = tree.Host)
            if (TabIndex(tree.Host) < 0)
                return true;
        return false;
    }

    // Where a click or a script's focus() on an element goes: itself, or for a host that delegates it the first in its shadow
    // tree that takes it, unless the focus is there already.
    private HtmlElement? FocusTarget(HtmlElement element)
    {
        if (element.ShadowRoot is not { DelegatesFocus: true })
            return IsFocusable(element) ? element : null;
        for (HtmlNode? node = _focused; node is not null; node = FlatTree.ComposedParent(node))
            if (ReferenceEquals(node, element.ShadowRoot))
                return _focused;
        var inside = FlatTree.ComposedDescendants(element.ShadowRoot).OfType<HtmlElement>().ToList();
        return inside.Find(e => e.HasAttribute("autofocus") && IsFocusable(e)) ?? inside.Find(IsFocusable);
    }

    // Where Tab starts (HTML §6.6.3, the sequential focus navigation starting point): the node focused or pressed last or a
    // fragment names, or once that is gone the place where it stood, in a parent, after a sibling or first.
    private readonly record struct FocusStart(HtmlNode? Node, HtmlNode? Parent = null, HtmlNode? Previous = null)
    {
        public FocusStart AfterRemoval(HtmlNode parent, HtmlNode? previous) =>
            !DomBindings.IsInPage(Node ?? Parent!) ? new FocusStart(null, parent, previous)
            : Previous is not null && !ReferenceEquals(Previous.ParentNode, Parent) ? this with { Previous = previous }
            : this;
    }

    private void NodeRemoved(HtmlNode parent, HtmlNode? previous)
    {
        DropRemoved(parent as HtmlElement);
        _selection?.NodeRemoved(parent, previous);
        _start = _start?.AfterRemoval(parent, previous);
        if (_pressedLast is not null && !DomBindings.IsInPage(_pressedLast))
            _pressedLast = parent as HtmlElement;
    }

    private bool MoveFocus(bool backwards)
    {
        if (_current?.Document is not { } document)
            return false;
        RadioGroups radios = RadiosOf(document);
        List<HtmlElement> order = TabOrder(document, radios);
        FocusStart? start = _start ?? (_focused is null ? null : new FocusStart(_focused));
        var from = start?.Node as HtmlElement;
        int at = from is null ? -1 : order.IndexOf(from);
        if (at < 0 && from is not null && radios.Of(from) is { Count: > 0 } group)
            at = order.FindIndex(e => ReferenceEquals(radios.Of(e), group));
        int next =
            start is null ? (backwards ? order.Count - 1 : 0)
            : at < 0 ? StopBeside(document, start.Value, order, backwards)
            : backwards ? at - 1
            : at + 1;
        if (next < 0 || next >= order.Count)
        {
            Focus(null, false, byKey: true);
            if (_focused is null)
                _start = null;
            return false;
        }
        Focus(order[next], visible: true, byKey: true);
        EnterFrame(backwards);
        return true;
    }

    // The stop before or after, in document order, a place that is none itself; -1 for none.
    private static int StopBeside(HtmlDocument document, FocusStart start, List<HtmlElement> order, bool backwards)
    {
        // The place where a node stood is right after the last node before it, which can be a stop.
        HtmlNode last = start.Node ?? start.Previous ?? start.Parent!;
        if (start.Previous is not null)
            while (FlatTree.LastChild(last) is { } inner)
                last = inner;
        var stops = new HashSet<HtmlElement>(order);
        HtmlElement? before = null;
        bool passed = false;
        foreach (HtmlNode node in document.DocumentElement is { } root ? FlatTree.Descendants(root).Prepend(root) : [])
        {
            bool isLast = ReferenceEquals(node, last);
            if (node is HtmlElement e && stops.Contains(e) && !(isLast && start.Node is not null))
            {
                if (passed)
                    return order.IndexOf(e);
                before = e;
            }
            if (isLast && backwards)
                break;
            passed |= isLast;
        }
        return backwards && before is not null ? order.IndexOf(before) : -1;
    }

    /// <summary>
    /// Handles a key: Tab and Shift+Tab move the focus (false when it leaves the page), the focused control takes its
    /// keys (UX-9), Enter activates a focused link, button or summary, Ctrl+Enter asks for a focused link in a new
    /// window (UX-4), Ctrl+A selects, and the rest scroll (UX-2). The page's scripts hear it first and can refuse it. A host
    /// passes every key here before it acts on one itself, a letter and a lone modifier included.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>
    /// Whether the page used the key, or a script refused it: a host then does nothing with it itself, and drops the
    /// character it types. False for a character typed into a text field, whose text comes through
    /// <see cref="DispatchTextInput"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool DispatchKey(WebKeyEvent key)
    {
        CheckAccess();
        if (key.Key is null)
            return false;
        if (Hold(() => PressKey(key)))
            return true;
        return Handle(() => PressKey(key));
    }

    /// <summary>Handles a key's release, which the page's scripts hear as <c>keyup</c>.</summary>
    /// <param name="key">The key.</param>
    /// <returns>Whether a script cancelled the event.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool DispatchKeyUp(WebKeyEvent key)
    {
        CheckAccess();
        if (key.Key is null)
            return false;
        if (Hold(() => ReleaseKey(key)))
            return true;
        return ReleaseKey(key);
    }

    private bool ReleaseKey(WebKeyEvent key)
    {
        if (FocusedFrame is { } frame)
            return frame.Page.DispatchKeyUp(key);
        _textBlocked = _editorUndoes = false;
        return _current is { } page && (!FixFocus(page) || !FireKey(page, "keyup", key));
    }

    private bool PressKey(WebKeyEvent key)
    {
        if (_current is not { } page)
            return false;
        if (KeyInFrame(key) is { } used)
            return used;
        Activated(page, key);
        if (!FixFocus(page))
            return true;
        _textBlocked = !FireKey(page, "keydown", key);
        if (_textBlocked || !IsLive(page))
            return true;
        bool shift = (key.Modifiers & WebModifiers.Shift) != 0;
        bool control = (key.Modifiers & WebModifiers.Control) != 0;
        _editorUndoes = false;
        if (_editorOpen is { } edited && edited.Element == _focused)
        {
            if (IsEditorHidden)
            {
                _editorUndoes = control && key.KeyCode is 'Z' or 'Y';
                if (Edits(edited, key))
                    AskEditor(edited);
            }
            // A line has no use for the keys that turn the page.
            if (key is { Key: "PageUp" or "PageDown", Modifiers: WebModifiers.None } && edited.Kind == FormFieldKind.TextField)
                return ScrollKey(key.Key, shift);
            return EditorKey(page, edited, key.Key, shift, control);
        }
        if (key.Key == "Tab" && !control)
            return MoveFocus(shift);
        FormFieldState? field = OwnField;
        if (field is not null && Edits(field, key) && OpenEditorForKey(page, field))
            return EditorKey(page, field, key.Key, shift, control);
        if (control && key.Key is "a" or "A")
        {
            if (field is { IsText: true })
                SetFieldSelection(field, 0, field.Value.Length);
            else if (page.Document.Body is { } body)
            {
                _selection!.SelectAll(body);
                _paintDirty = true;
            }
            return true;
        }
        if (control)
            return key.Key == "Enter" && _focused is { LocalName: "a" or "area" } link && ClickByKey(page, link, key, true);
        // A character typed into a text field comes as text (DispatchTextInput): the page has no use for its key.
        if (field is { IsText: true } && IsCharacter(key.Key))
            return false;
        if (field is { IsDisabled: false } && FieldKey(page, field, key))
            return true;
        if (_focused is { } focused && ClickByKey(page, focused, key, newWindow: false))
            return true;
        return key.Key == "Escape" && CancelTop(page) || ScrollKey(key.Key, shift);
    }

    // Whether a key of the keyboard edits a text field, which the host's editor then does. Undo and redo are not known to: the
    // editor tells of what it took back, and one that opens anew has nothing to take back. A key a host makes up has no code,
    // and no editor would hear of it.
    private static bool Edits(FormFieldState field, WebKeyEvent key)
    {
        if (key.KeyCode is not { } code || field is not { IsText: true, IsReadOnly: false, IsDisabled: false })
            return false;
        WebModifiers held = key.Modifiers & ~WebModifiers.Shift;
        if (IsCharacter(key.Key) && held == WebModifiers.None)
            return true;
        if (held is not (WebModifiers.None or WebModifiers.Control))
            return false;
        return key.Key switch
        {
            "Backspace" or "Delete" or "Home" or "End" => true,
            "Insert" => key.Modifiers == WebModifiers.Shift,
            "ArrowLeft" or "ArrowRight" or "ArrowUp" or "ArrowDown" => true,
            "Enter" or "PageUp" or "PageDown" => held == WebModifiers.None && field.Kind == FormFieldKind.TextArea,
            _ => held == WebModifiers.Control && code is 'V' or 'X',
        };
    }

    // A key pressed in the host's editor: the editor types, deletes and moves the caret; what leaves the field is the page's.
    private bool EditorKey(Load page, FormFieldState field, string key, bool shift, bool control)
    {
        switch (key)
        {
            case "Tab" when !control:
                return MoveFocus(shift);
            case "Enter" when !control && field.Kind == FormFieldKind.TextField:
                Commit(field);
                if (IsLive(page))
                    SubmitFrom(page, field);
                return true;
            case "Escape":
                return CancelTop(page);
            case "ArrowUp" or "ArrowDown" when field.IsNumber:
                StepNumber(field, up: key == "ArrowUp");
                return true;
            default:
                return false;
        }
    }

    private void StepNumber(FormFieldState field, bool up)
    {
        if (field.IsReadOnly || field.Stepped(up ? 1 : -1) is not { } value || value == field.Value)
            return;
        field.Value = value;
        field.SelectionStart = field.SelectionEnd = value.Length;
        _editorStale |= _editorOpen == field;
        Changed(field, change: true);
    }

    // Enter clicks a focused link, Enter and Space a button or a summary (browsers wait for Space to come up).
    private bool ClickByKey(Load page, HtmlElement focused, WebKeyEvent key, bool newWindow)
    {
        bool isLink = focused.LocalName is "a" or "area" && focused.HasAttribute("href");
        if (key.Key != "Enter" && (key.Key != " " || isLink) || !isLink && !IsSummary(focused) && !IsButton(focused))
            return false;
        if ((!key.IsRepeat || key.Key == "Enter") && !IsDisabledControl(focused))
            Click(page, focused, new ClickSource(null, NewWindow: newWindow));
        return true;
    }

    private bool FieldKey(Load page, FormFieldState field, WebKeyEvent press)
    {
        string key = press.Key;
        switch (field.Kind)
        {
            case FormFieldKind.TextField when key is "ArrowUp" or "ArrowDown" && field.IsNumber:
                StepNumber(field, up: key == "ArrowUp");
                return true;
            case FormFieldKind.TextField or FormFieldKind.TextArea when field.IsReadOnly && key is "PageUp" or "PageDown":
                return false;
            case FormFieldKind.TextField
            or FormFieldKind.Color
                when key == "Enter" && (field.Kind == FormFieldKind.Color || TypedFields.IsFile(field.Element)):
                Click(page, field.Element, new ClickSource(null));
                return true;
            case FormFieldKind.TextField or FormFieldKind.TextArea:
                TextKey(field, key);
                if (key == "Enter" && field.Kind == FormFieldKind.TextField && IsLive(page))
                    SubmitFrom(page, field);
                return key != "Escape";
            case FormFieldKind.CheckBox
            or FormFieldKind.Radio
            or FormFieldKind.Range
            or FormFieldKind.ListBox when key == "Enter":
                SubmitFrom(page, field);
                return true;
            case FormFieldKind.CheckBox or FormFieldKind.Radio when key == " ":
                // A checked radio button hears nothing, as in Chrome.
                if (!press.IsRepeat && !(field.Kind == FormFieldKind.Radio && field.IsChecked))
                    Click(page, field.Element, new ClickSource(null));
                return true;
            case FormFieldKind.Radio when key is "ArrowUp" or "ArrowLeft" or "ArrowDown" or "ArrowRight":
                List<FormFieldState> group = [.. Group(field).Where(r => IsFocusable(r.Element))];
                int at = group.IndexOf(field);
                int step = key is "ArrowDown" or "ArrowRight" ? 1 : -1;
                FormFieldState next = group[((at + step) % group.Count + group.Count) % group.Count];
                Focus(next.Element, visible: true, byKey: true);
                if (IsLive(page) && !next.IsChecked)
                    Click(page, next.Element, new ClickSource(null));
                return true;
            case FormFieldKind.Range:
                double span = field.Maximum - field.Minimum;
                double leap = Math.Max(field.Step, span / 10);
                double? target = key switch
                {
                    "ArrowRight" or "ArrowUp" => field.RangeValue + (field.Step > 0 ? field.Step : span / 100),
                    "ArrowLeft" or "ArrowDown" => field.RangeValue - (field.Step > 0 ? field.Step : span / 100),
                    "PageUp" => field.RangeValue + leap,
                    "PageDown" => field.RangeValue - leap,
                    "Home" => field.Minimum,
                    "End" => field.Maximum,
                    _ => null,
                };
                if (target is not { } value)
                    return false;
                SetRange(field, value, change: true);
                return true;
            case FormFieldKind.Select
            or FormFieldKind.ListBox
                when IsCharacter(key)
                    && (press.Modifiers & (WebModifiers.Alt | WebModifiers.Meta)) == 0
                    && (key != " " || field.IsTypedInto(_host.Now)):
                if (field.OptionTyped(key, _host.Now) is { } typed)
                    SetSelectedIndex(field, typed);
                return true;
            case FormFieldKind.Select when key is "Enter" or " " || key is "ArrowUp" or "ArrowDown" && IsAlt(press):
                if (!press.IsRepeat)
                    OpenOptions(field);
                return true;
            case FormFieldKind.Select or FormFieldKind.ListBox when field.OptionAt(key) is { } option:
                if (option >= 0)
                    SetSelectedIndex(field, option);
                return true;
        }
        return false;
    }

    private static bool IsAlt(WebKeyEvent key) => (key.Modifiers & WebModifiers.Alt) != 0;

    private void OpenOptions(FormFieldState select)
    {
        if (
            _options.FieldEditor is { } host
            && _frame?.Items.OfType<FormFieldItem>().FirstOrDefault(item => item.Element == select.Element) is { } item
        )
            host.OpenOptions(select, ShownBounds(select.Element, item.Bounds));
    }

    // The keys a text field takes when no host editor does: deleting, moving the caret, Enter.
    private void TextKey(FormFieldState field, string key)
    {
        int start = field.SelectionStart;
        int end = field.SelectionEnd;
        int length = field.Value.Length;
        if (field.IsReadOnly && key is "Backspace" or "Delete" or "Enter")
            return;
        switch (key)
        {
            case "Backspace" when start == end && start > 0:
                field.SelectionStart = Before(field.Value, start);
                Replace(field, "", "deleteContentBackward");
                break;
            case "Delete" when start == end && end < length:
                field.SelectionEnd = After(field.Value, end);
                Replace(field, "", "deleteContentForward");
                break;
            case "Backspace" or "Delete" when start != end:
                Replace(field, "", key == "Delete" ? "deleteContentForward" : "deleteContentBackward");
                break;
            case "ArrowLeft":
                int before = start == end ? Before(field.Value, start) : start;
                MoveCaret(field, before);
                break;
            case "ArrowRight":
                int after = start == end ? After(field.Value, end) : end;
                MoveCaret(field, after);
                break;
            case "Home":
                MoveCaret(field, 0);
                break;
            case "End":
                MoveCaret(field, length);
                break;
            case "Enter" when field.Kind == FormFieldKind.TextArea:
                Insert(field, "\n", "insertLineBreak");
                break;
            case "Enter":
                Commit(field);
                break;
        }
    }

    private void MoveCaret(FormFieldState field, int place)
    {
        SetFieldSelection(field, place, place);
        RevealCaret(field);
    }

    // The place one character before or after another, which a surrogate pair is too.
    private static int Before(string value, int index) => index - (index > 1 && char.IsSurrogatePair(value, index - 2) ? 2 : 1);

    private static int After(string value, int index) =>
        index + (index + 1 < value.Length && char.IsSurrogatePair(value, index) ? 2 : 1);

    // Whether a key's DOM name is the character it types.
    private static bool IsCharacter(string key) => key.Length == 1 || key.Length == 2 && char.IsSurrogatePair(key, 0);

    private bool ScrollKey(string key, bool shift)
    {
        Func<ScrollRange, (float X, float Y)>? by = key switch
        {
            "ArrowDown" => static _ => (0, 40),
            "ArrowUp" => static _ => (0, -40),
            "ArrowRight" => static _ => (40, 0),
            "ArrowLeft" => static _ => (-40, 0),
            "PageUp" => static range => (0, -range.Page),
            " " when shift => static range => (0, -range.Page),
            "PageDown" or " " => static range => (0, range.Page),
            "Home" => static range => (0, -range.Y),
            "End" => static range => (0, range.MaxY - range.Y),
            _ => null,
        };
        return by is not null && ScrollFrom(_focused ?? _pressedLast, by);
    }

    // How far the page or a scroll container is scrolled, how far it can be, and the height it shows.
    private readonly record struct ScrollRange(float X, float Y, float MaxX, float MaxY, float Height)
    {
        public float Page => MathF.Floor(Height * 0.875f);

        // An offset without what the overflow of an axis does not let the user scroll: hidden scrolls by script alone, and a
        // scroll container's visible axis counts as auto (CSS Overflow 3 §3.1).
        public static (float X, float Y) Allowed((float X, float Y) by, ComputedStyle? style) =>
            (
                style?.GetPropertyValue("overflow-x") is "hidden" or "clip" ? 0 : by.X,
                style?.GetPropertyValue("overflow-y") is "hidden" or "clip" ? 0 : by.Y
            );

        public bool Moves((float X, float Y) by) =>
            by.Y > 0 && Y < MaxY || by.Y < 0 && Y > 0 || by.X > 0 && X < MaxX || by.X < 0 && X > 0;
    }

    // Scrolls the innermost scroll container or text area around an element that can move that way, else the page: by the
    // step, where there is one. Whether one can.
    private bool ScrollFrom(HtmlElement? from, Func<ScrollRange, (float X, float Y)> by, (float X, float Y)? step = null)
    {
        if (_layout is not { } layout || _current is not { } page)
            return false;
        for (HtmlElement? e = from; e is not null; e = FlatTree.Parent(e))
        {
            if (layout.ScrollerOf(e) is not { } box)
                continue;
            (float width, float height) = layout.ScrollSizeOf(box);
            var range = new ScrollRange(
                box.ScrollX,
                box.ScrollY,
                layout.ScrollLimit(width, box.ClientWidth),
                layout.ScrollLimit(height, box.ClientHeight),
                box.ClientHeight
            );
            ComputedStyle? style = page.Styles.StyleOf(e);
            (float X, float Y) move = ScrollRange.Allowed(by(range), style);
            if (!range.Moves(move))
                continue;
            (float X, float Y) way = step is { } own ? ScrollRange.Allowed(own, style) : move;
            return ScrollElement(layout, e, box.ScrollX + way.X, box.ScrollY + way.Y);
        }
        var whole = new ScrollRange(
            _scrollX,
            _scrollY,
            layout.ScrollLimit(layout.ScrollWidth, layout.ViewportWidth),
            layout.ScrollLimit(layout.ScrollHeight, layout.ViewportHeight),
            layout.ViewportHeight
        );
        ComputedStyle? viewport = ViewportStyle(page);
        (float X, float Y) all = ScrollRange.Allowed(by(whole), viewport);
        if (!whole.Moves(all))
            return false;
        (float x, float y) = step is { } given ? ScrollRange.Allowed(given, viewport) : all;
        ScrollBy(x, y);
        return true;
    }

    // The style whose overflow is the page's (CSS Overflow 3 §3.3): the root's, or where that is visible the body's.
    private static ComputedStyle? ViewportStyle(Load page)
    {
        ComputedStyle? root = page.Document.DocumentElement is { } element ? page.Styles.StyleOf(element) : null;
        bool isVisible = root?.GetPropertyValue("overflow-x") == "visible" && root.GetPropertyValue("overflow-y") == "visible";
        return isVisible && page.Document.Body is { } body ? page.Styles.StyleOf(body) : root;
    }

    // A javascript: link's code is a task of its own: at once for the user's click, among the page's tasks for a script's, so that
    // a link that clicks itself leaves the page time to paint and to hear its input.
    private void RunLink(Load page, string address, HtmlElement? link)
    {
        if (page.Scripting is not { } scripting)
            return;
        if (IsBusy)
            scripting.Dom.QueueLink(address, link);
        else
            scripting.RunLink(address, link);
    }

    /// <summary>
    /// Handles a pointer event: hover and the cursor, focus, text selection by drag and by double and triple click,
    /// a range's thumb, the activation of what was clicked (UX-4, UX-5, UX-9), and the wheel, which scrolls the innermost
    /// scroll container or text area under the pointer that can move, else the page (UX-1). With Ctrl held the wheel scrolls nothing: the
    /// page's listeners hear it, and the host zooms when the answer is false.
    /// </summary>
    /// <param name="pointer">The event.</param>
    /// <returns>Whether the page changed.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public bool DispatchPointer(WebPointerEvent pointer)
    {
        CheckAccess();
        if (!float.IsFinite(pointer.X) || !float.IsFinite(pointer.Y))
            return false;
        // Here too, because a press that waits for a script acts on nothing yet.
        if (pointer is { Action: WebPointerAction.Down, Button: WebPointerButton.Primary })
            _pressedField = null;
        if (Hold(() => Point(pointer), isMove: pointer.Action == WebPointerAction.Move))
            return true;
        return Handle(() => Point(pointer));
    }

    private bool Point(WebPointerEvent pointer)
    {
        if (_current is not { } page || _frame is not { } shown)
            return false;
        if (FrameAt(page, shown, pointer.X, pointer.Y) is not { } frame)
            return true;
        if (PointInFrame(page, frame, pointer) is { } used)
            return used;
        Activated(pointer);
        if (pointer.Action is WebPointerAction.Move or WebPointerAction.Down or WebPointerAction.Up)
            SettleCapture(page, pointer);
        if (!IsLive(page))
            return true;
        HtmlElement? hit = frame.HitTest(pointer.X, pointer.Y, IsOutOfReach);
        _hit = hit;
        _target = _capture ?? hit ?? (Modal is null ? page.Document.DocumentElement : null);
        switch (pointer.Action)
        {
            case WebPointerAction.Move:
                PointAt(page, _capture ?? hit, pointer);
                if (IsLive(page))
                    FirePointer(page, _target, "pointermove", pointer);
                if (IsLive(page) && !_mouseBlocked)
                    FirePointer(page, _target, "mousemove", pointer);
                if (!IsLive(page))
                    return true;
                _pointer = (pointer.X, pointer.Y);
                _cursor = CursorAt(hit, pointer.X, pointer.Y);
                if (_dragging is { } range)
                    DragRange(range, pointer);
                // On a link a press that moves a little is still a click.
                else if (
                    _selecting
                    && (_linkPlace is null || IsDrag(pointer))
                    && PlaceAt(page, hit ?? Modal, pointer.X, pointer.Y) is { } place
                )
                {
                    if (_linkPlace is { } pressed)
                        _selection!.Begin(pressed, clicks: 1);
                    _linkPlace = null;
                    _selection!.Extend(place);
                    _selectionMoved |= !_selection.IsEmpty;
                    _paintDirty = true;
                }
                return true;
            case WebPointerAction.Leave:
                PointAt(page, null, pointer with { X = _pointer?.X ?? 0, Y = _pointer?.Y ?? 0 });
                _pointer = null;
                _cursor = "default";
                return true;
            case WebPointerAction.Wheel:
                // With Ctrl the wheel zooms, which is the host's.
                return !FirePointer(page, _target, "wheel", pointer)
                    || !IsLive(page)
                    || (pointer.Modifiers & WebModifiers.Control) == 0 && Wheel(_hit, pointer.DeltaX, pointer.DeltaY);
            case WebPointerAction.Down:
                return Press(page, frame, pointer);
            case WebPointerAction.Up:
                return Release(page, pointer);
            case WebPointerAction.Cancel:
                return CancelPress(page);
        }
        return false;
    }

    // Windows' distance, in pixels of the view: a press that moves less is still a click.
    private const double DragDistance = 4;

    private bool IsDrag(WebPointerEvent pointer) =>
        Math.Abs(pointer.X - _pressedAt.X) * _zoom >= DragDistance || Math.Abs(pointer.Y - _pressedAt.Y) * _zoom >= DragDistance;

    private bool Press(Load page, DisplayList frame, WebPointerEvent pointer)
    {
        // A press on what the last move did not reach (a touch, a page that changed) comes with that move.
        if (!ReferenceEquals(_over, _capture ?? _hit))
            PointAt(page, _capture ?? _hit, pointer with { Action = WebPointerAction.Move });
        if (!IsLive(page))
            return true;
        _pointer = (pointer.X, pointer.Y);
        _buttons |= ButtonMask(pointer.Button);
        _pressCount = pointer.ClickCount;
        // What was pressed and is replaced by one of these listeners is not clicked, but for a capture: what held it is still
        // active, and hears and does what comes next.
        _pressed = _hit;
        _pressedSelect = null;
        _selectionMoved = false;
        if (pointer.Button == WebPointerButton.Primary)
        {
            _pressedField = null;
            SetActive(page, _hit);
        }
        _pressedPopover = ClickedPopover(page, _hit);
        bool goes = FirePointer(page, _target, "pointerdown", pointer);
        if (!IsLive(page))
            return true;
        // Cancelling pointerdown keeps the mouse's events back until the button is up, and what the press would do.
        _mouseBlocked = !goes;
        if (goes && !InDisabledControl(_target))
            goes = FirePointer(page, _target, "mousedown", pointer, detail: _pressCount);
        if (!IsLive(page))
            return true;
        _pressed = _capture ?? _pressed;
        if (pointer.Button != WebPointerButton.Primary)
            return false;
        if (!goes)
            return true;
        HtmlElement? hit = _hit;
        _pressedLast = hit;
        // A press on a disabled control moves the focus as one beside it does, and nothing else.
        bool disabled = InDisabledControl(hit);
        FormFieldState? field = hit is null || disabled ? null : FieldOf(hit);
        if (field is { Kind: FormFieldKind.Select })
            _pressedSelect = field;
        if (field is { Kind: FormFieldKind.Range })
        {
            _dragging = field;
            _dragStart = field.Value;
            _draggedTo = null;
            // The thumb stays where it is taken hold of.
            Vector2 at = InBoxOf(field.Element, pointer.X, pointer.Y);
            if (
                RangeItem(field) is { } item
                && FormFieldItem.RangeThumb(item.Bounds, field.Fraction, item.IsRightToLeft).Contains(at.X, at.Y)
            )
                _draggedTo = at.X;
            DragRange(field, pointer);
            if (!IsLive(page))
                return true;
        }
        HtmlElement? focusable = null;
        for (HtmlElement? e = hit; e is not null && focusable is null; e = FlatTree.Parent(e))
            focusable = FocusTarget(e);
        if (focusable is null && hit is not null)
            _start = new FocusStart((HtmlNode?)TextUnder(hit, pointer.X, pointer.Y) ?? hit);
        (int, int) selected = (field?.SelectionStart ?? 0, field?.SelectionEnd ?? 0);
        int asked = field?.SelectionsAsked ?? 0;
        FocusByPointer(focusable);
        if (focusable is not null && FieldOf(focusable) is { IsText: true, IsReadOnly: false })
            _editorWanted = _editorAsked = true;
        _pressedAt = (pointer.X, pointer.Y);
        if (!IsLive(page) || field is { Kind: FormFieldKind.Range })
            return true;
        if (field is { IsText: true })
        {
            _pressedField = field;
            // Text a focus listener selected stays, a caret it placed gives way to the press. The host's editor places its
            // caret itself.
            bool selects =
                field.SelectionStart != field.SelectionEnd
                && (asked != field.SelectionsAsked || selected != (field.SelectionStart, field.SelectionEnd));
            if ((field != _editorOpen || IsEditorHidden) && !selects)
            {
                PlaceCaret(field, frame, pointer.X, pointer.Y);
                _editorStale |= _editorOpen == field;
            }
        }
        if (field is { List: not null })
            ChooseRow(field, frame, pointer.X, pointer.Y);
        // Its events may have had the host take the page away.
        if (!IsLive(page))
            return true;
        PressText(page, hit, pointer);
        return true;
    }

    // Begins or extends the selection where the button went down.
    private void PressText(Load page, HtmlElement? hit, WebPointerEvent pointer)
    {
        TextSelection selection = _selection!;
        _selecting = false;
        _linkPlace = null;
        bool extends = (pointer.Modifiers & WebModifiers.Shift) != 0;
        bool onLink = hit?.Closest("a[href]") is not null;
        // These presses leave the selection as it is.
        if (
            hit is not null
            && (KeepsSelection(hit) || !selection.IsSelectable(hit) || onLink && (extends || pointer.ClickCount > 1))
        )
            return;
        if (hit is not null && FieldOf(hit) is { IsText: true })
        {
            selection.Clear();
            _paintDirty = true;
            return;
        }
        TextPlace? found = hit is null && Modal is not null ? null : PlaceAt(page, hit, pointer.X, pointer.Y);
        // Neither does one on a link, until it becomes a drag: the page has no dragging of links, whose text it selects.
        if (onLink)
        {
            _linkPlace = found;
            _selecting = found is not null;
            return;
        }
        _paintDirty = true;
        if (found is not { } place)
        {
            selection.Clear();
            return;
        }
        // The second press of a double click with Shift keeps what the first one extended to.
        if (extends && (pointer.ClickCount == 1 ? selection.IsStarted : pointer.ClickCount == 2 && !selection.IsEmpty))
            selection.Extend(place);
        else
            selection.Begin(place, pointer.ClickCount);
        _selecting = selection.IsStarted;
    }

    // Whether a press on an element is none on the page's text: a control's, which takes the selection only with the focus,
    // a button's content or an image's. A text field that is disabled takes it without the focus.
    private bool KeepsSelection(HtmlElement hit) =>
        FieldOf(hit) is { } field
            ? !field.IsText || !InDisabledControl(hit)
            : IsButton(hit)
                || hit.Closest("button") is not null
                || _layout?.BoxOf(hit) is { Replaced: ReplacedKind.Image or ReplacedKind.Embedded or ReplacedKind.Audio };

    // The place in the text for a point where the hit test gave an element, or none: beside everything the page draws.
    private TextPlace? PlaceAt(Load page, HtmlElement? hit, float x, float y) =>
        _layout is { } layout
        && (hit ?? page.Document.DocumentElement) is { } element
        && TextPlaces.At(layout, element, x, y) is { } place
        && DomBindings.IsInPage(place.At.Node)
            ? place
            : null;

    // The hit element's own text under the pointer.
    private HtmlTextNode? TextUnder(HtmlElement hit, float x, float y) =>
        _layout is { } layout ? TextPlaces.Over(layout, hit, x, y)?.At.Node as HtmlTextNode : null;

    // A point of the viewport where an element's boxes and what is painted of them count from.
    private Vector2 InBoxOf(HtmlElement element, float x, float y) =>
        _layout is { } layout ? TextPlaces.ToLocal(layout, element, x, y) : new Vector2(x, y);

    // Puts a text field's caret at the edge of a character nearest to a point.
    private void PlaceCaret(FormFieldState field, DisplayList frame, float pointerX, float pointerY)
    {
        Vector2 pointer = InBoxOf(field.Element, pointerX, pointerY);
        (float x, float y) = (pointer.X, pointer.Y);
        List<TextRunItem> runs = [.. frame.Items.OfType<TextRunItem>().Where(run => run.Element == field.Element)];
        (int start, int length) = (0, field.Value.Length);
        if (field.Kind == FormFieldKind.TextArea)
        {
            if (
                _layout is not { } layout
                || layout.ScrollerOf(field.Element) is not { } box
                || frame.Items.OfType<FormFieldItem>().FirstOrDefault(item => item.Element == field.Element) is not { } area
            )
                return;
            FieldLines lines = layout.LinesOf(box, field.Value);
            if (lines.LineHeight <= 0)
                return;
            float first = area.Bounds.Y - box.ScrollY;
            int line = Math.Max(0, (int)MathF.Floor((y - first) / lines.LineHeight));
            if (lines[line] is null)
                line = lines.Count - 1;
            (start, length) = lines[line] ?? (0, 0);
            float top = first + line * lines.LineHeight;
            runs.RemoveAll(run => run.Baseline <= top || run.Baseline > top + lines.LineHeight);
        }
        // An empty line has no run, and neither has an empty field but for its placeholder's.
        int place = start;
        if (field.Value.Length > 0 && runs.Count > 0)
        {
            // The parts of a line in both directions stand from the left.
            TextRunItem shown = runs.FindLast(run => run.X <= x) ?? runs[0];
            int unit = TextSelection.UnitAt(shown, x);
            place =
                shown.Offsets is not { } offsets ? start + unit
                : unit < offsets.Length ? offsets[unit]
                : runs.Count > 1 ? offsets[^1] + Characters.LengthAt(field.Value, offsets[^1])
                : start + length;
        }
        place = TextSelection.CharacterStart(field.Value, place);
        SetFieldSelection(field, place, place);
    }

    // The option of a list box's row under the pointer.
    private void ChooseRow(FormFieldState field, DisplayList frame, float x, float pointerY)
    {
        float y = InBoxOf(field.Element, x, pointerY).Y;
        if (
            field.List is not { RowHeight: > 0 } list
            || frame.Items.OfType<FormFieldItem>().FirstOrDefault(item => item.Element == field.Element) is not { } item
        )
            return;
        int option = list.Top + (int)MathF.Floor((y - item.Bounds.Y) / list.RowHeight);
        if (option >= list.Top && option < list.Labels.Count && !list.Disabled[option])
            SetSelectedIndex(field, option);
    }

    private bool Release(Load page, WebPointerEvent pointer)
    {
        HtmlElement? captured = _capture;
        _buttons &= ~ButtonMask(pointer.Button);
        SetActive(page, null);
        DismissPopovers(page);
        if (!IsLive(page))
            return true;
        FirePointer(page, _target, "pointerup", pointer);
        if (IsLive(page) && !_mouseBlocked && !InDisabledControl(_target))
            FirePointer(page, _target, "mouseup", pointer, detail: _pressCount);
        if (!IsLive(page))
            return true;
        _mouseBlocked = false;
        if (_buttons == 0)
        {
            _capture = null;
            SettleCapture(page, pointer);
            if (!IsLive(page))
                return true;
        }
        HtmlElement? pressed = _pressed;
        FormFieldState? select = _pressedSelect;
        _pressed = null;
        _pressedSelect = null;
        _selecting = false;
        if (_dragging is { } range)
        {
            _dragging = null;
            DragRange(range, pointer);
            if (IsLive(page) && range.Value != _dragStart)
                FireChange(range.Element);
            if (!IsLive(page))
                return true;
        }
        HtmlElement? clicked = pressed is null ? null : CommonAncestor(pressed, captured ?? _hit);
        if (InDisabledControl(clicked) || clicked is null)
            return true;
        switch (pointer.Button)
        {
            case WebPointerButton.Middle:
                if (clicked.Closest("a[href], area[href]") is { } link && !Downloads(page, link, byScript: false))
                    FollowLink(page, link, newWindow: true);
                break;
            case WebPointerButton.Secondary:
                if (FirePointer(page, clicked, "contextmenu", pointer) && IsLive(page))
                    AskForMenu(page, clicked);
                break;
            case WebPointerButton.Primary:
                var source = new ClickSource(
                    pointer,
                    _pressCount,
                    NewWindow: (pointer.Modifiers & WebModifiers.Control) != 0,
                    OnText: _selection!.IsSelectable(clicked)
                );
                // A drag that selected text of a link tells of its click and does not follow the link.
                Click(page, clicked, source, !_selectionMoved || clicked.Closest("a[href], area[href]") is null);
                if (_pressCount == 2 && IsLive(page))
                    FirePointer(page, clicked, "dblclick", pointer, detail: 2);
                if (select is not null && clicked == select.Element && IsLive(page) && _focused == clicked)
                    OpenOptions(select);
                break;
        }
        return true;
    }

    // The buttons are taken as up: what the press began stays where it got to, and nothing is clicked.
    private bool CancelPress(Load page)
    {
        if (_buttons == 0)
            return false;
        HtmlElement? target = _capture ?? _over ?? page.Document.DocumentElement;
        var pointer = new WebPointerEvent(WebPointerAction.Cancel, _pointer?.X ?? 0, _pointer?.Y ?? 0);
        _buttons = 0;
        FirePointer(page, target, "pointercancel", pointer);
        if (!IsLive(page))
            return true;
        _capture = null;
        SettleCapture(page, pointer);
        if (!IsLive(page))
            return true;
        _mouseBlocked = false;
        _pressed = null;
        _pressedSelect = null;
        _selecting = false;
        SetActive(page, null);
        if (_dragging is { } range)
        {
            _dragging = null;
            if (range.Value != _dragStart)
                FireChange(range.Element);
        }
        return true;
    }

    // Where a press and a release at two elements click: the nearest element that holds both.
    private static HtmlElement? CommonAncestor(HtmlElement pressed, HtmlElement? released)
    {
        if (released is null || ReferenceEquals(pressed, released))
            return released;
        var holders = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        for (HtmlElement? e = pressed; e is not null; e = FlatTree.Parent(e))
            holders.Add(e);
        HtmlElement? common = released;
        while (common is not null && !holders.Contains(common))
            common = FlatTree.Parent(common);
        return common;
    }

    private static bool Contains(HtmlElement ancestor, HtmlElement element)
    {
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
            if (e == ancestor)
                return true;
        return false;
    }

    private void DragRange(FormFieldState range, WebPointerEvent pointer)
    {
        float x = InBoxOf(range.Element, pointer.X, pointer.Y).X;
        if (x == _draggedTo || RangeItem(range) is not { } item)
            return;
        _draggedTo = x;
        SetRange(
            range,
            range.Minimum + FormFieldItem.RangeValueAt(item.Bounds, x, item.IsRightToLeft) * (range.Maximum - range.Minimum),
            change: false
        );
    }

    private FormFieldItem? RangeItem(FormFieldState range) =>
        _frame?.Items.OfType<FormFieldItem>().FirstOrDefault(item => item.Element == range.Element);

    private string CursorAt(HtmlElement? hit, float x, float y)
    {
        if (hit is null || _current?.Styles.StyleOf(hit) is not { } style)
            return "default";
        string cursor = style.GetPropertyValue("cursor");
        if (cursor != "auto")
            return cursor.Split(',')[^1].Trim();
        if (hit.Closest("a[href], area[href]") is not null)
            return "pointer";
        return TextUnder(hit, x, y) is not null ? "text" : "default";
    }

    private bool Wheel(HtmlElement? hit, float dx, float dy)
    {
        if (!float.IsFinite(dx) || !float.IsFinite(dy))
            return false;
        if (_editorOpen is { } open && open.Element == hit && _options.FieldEditor?.ScrollEditor(open, dx, dy) == true)
            return true;
        double ratio = _zoom * _deviceScale;
        (double x, double y) = (_wheelRest.X + dx * ratio, _wheelRest.Y + dy * ratio);
        (double wholeX, double wholeY) = (Math.Floor(x + 0.5), Math.Floor(y + 0.5));
        if (!ScrollFrom(hit, _ => (dx, dy), ((float)(wholeX / ratio), (float)(wholeY / ratio))))
            return false;
        _wheelRest = (x - wholeX, y - wholeY);
        return true;
    }

    // The part of a device pixel the wheel has turned and not scrolled yet: the steps of a touchpad can be smaller than one.
    private (double X, double Y) _wheelRest;

    // The part of the viewport that shows a rectangle among an element's boxes.
    private DisplayRect ShownBounds(HtmlElement element, DisplayRect bounds)
    {
        if (_layout is not { } layout)
            return bounds;
        Matrix3x2 matrix = TextPlaces.MatrixOf(layout, element);
        Vector2 topLeft = Vector2.Transform(new Vector2(bounds.X, bounds.Y), matrix);
        Vector2 topRight = Vector2.Transform(new Vector2(bounds.Right, bounds.Y), matrix);
        Vector2 bottomLeft = Vector2.Transform(new Vector2(bounds.X, bounds.Bottom), matrix);
        Vector2 bottomRight = topRight + bottomLeft - topLeft;
        Vector2 from = Vector2.Min(Vector2.Min(topLeft, topRight), Vector2.Min(bottomLeft, bottomRight));
        Vector2 to = Vector2.Max(Vector2.Max(topLeft, topRight), Vector2.Max(bottomLeft, bottomRight));
        return new DisplayRect(from.X, from.Y, to.X - from.X, to.Y - from.Y);
    }
}
