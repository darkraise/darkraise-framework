using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Fonts;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// The page's scripts (D11): classic scripts and modules (WebPage.Modules.cs) found in the document, local files read with the
// sheets, run in document order once the load completes (deferred and async ones and modules after the others), or while the files of
// a page that appears early arrive (WebPage.DocumentScripts.cs), and the timers, events and animation frames they leave, run
// by Update, in the share of the time they may take (D10).
public sealed partial class WebPage
{
    /// <summary>
    /// Gets when the page's scripts next have timers, events or animation frames due, or its CSS animations a frame, on the host's clock
    /// (<see cref="IWebHost.Now"/>): the host calls <see cref="Update"/> then, which runs them. Null when none waits, and
    /// once the page stopped updating.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public TimeSpan? NextWake
    {
        get
        {
            CheckAccess();
            TimeSpan? next = WakeOfFrames(_refresh?.At);
            if (_loading?.ShowBy is { } shownBy && !(next <= shownBy))
                next = shownBy;
            if (_current is { HasEnded: false } arriving && IsAllThere(arriving))
                return _host.Now;
            if (_progressDue is { } told && !(next <= told))
                next = told;
            if (_layoutStopped is not null)
                return _stoppedUnpainted ? _host.Now : next;
            if (IsGliding)
                return _host.Now;
            if (_current is not null && _imagesDue is { } images && !(next <= images))
                next = images;
            if (_current?.Scripting?.Dom.NextWake is { } scripts && !(next <= scripts))
                next = scripts;
            if (_current?.Fonts.NextWake is { } fonts && !(next <= fonts))
                next = fonts;
            if (DueOf(_current?.Styles.Motion) is { } motion && !(next <= motion))
                next = motion;
            if (MemoryDue is { } memory && !(next <= memory))
                next = memory;
            return next;
        }
    }

    // The loaded page's DOM bindings and engine, for tests; null when it has no script.
    internal DomBindings? Dom => _current?.Scripting?.Dom;

    // A script of the document: its element, where its text starts and, for a file, the file.
    private sealed partial class PageScript(HtmlElement element, bool deferred, WebReference? file)
    {
        public HtmlElement Element { get; } = element;

        public bool Deferred { get; } = deferred;

        public WebReference? File { get; } = file;

        // What to run where that is not the text of the element.
        public string? Given { get; set; }

        public string Inline => Given ?? Element.InnerText;

        // A file's text once read, null when it could not be; an inserted module's, as it was then.
        public string? Text { get; set; }

        // Where the reading of an inserted script's file is.
        public bool IsAsked { get; set; }

        public bool IsRead { get; set; }

        // When it was read, among the page's scripts and what its requests got.
        public long Arrived { get; set; }

        // Where that was read from, after the redirects.
        public string? Answered { get; set; }

        // The hashes that its element gave when it was asked for.
        public string? Integrity { get; set; }

        // Its server lets the page read it.
        public bool IsReadable { get; set; }

        // Another origin had a part in the answer, be it only in the way to it.
        public bool IsOpaque { get; set; }

        // A script of the web runs as soon as it is read: one with async, and an inserted one before those that a script put
        // there earlier.
        public bool IsAsync { get; init; }

        // Its place among the markup's links, styles and scripts.
        public int Order { get; init; }

        // A long one is read into code off the owner thread.
        public bool IsCompiling { get; set; }

        // It stands in markup that was written into a document, and what it writes goes in behind it.
        public bool IsWritten { get; set; }

        public ScriptCode? Code { get; set; }

        public bool IsReady => (File is null && !IsModule || IsRead) && !IsCompiling;
    }

    private static void ScanScript(Load load, HtmlElement script, HtmlSourcePosition location, bool runs, int? order = null)
    {
        int place = order ?? load.OrderOf(script);
        string type = (script.GetAttributeValue("type") ?? "").Trim();
        if (!ReportClassification.ScriptTypes.Contains(type))
            return;
        if (!runs)
        {
            load.Add(location, PageIssueSeverity.NotShown, PageIssueKind.Script, ReportClassification.ScriptNotRun);
            return;
        }
        bool isAsync = script.HasAttribute("async");
        if (type.Equals("module", StringComparison.OrdinalIgnoreCase))
        {
            load.Scripts.Add(
                new PageScript(script, deferred: true, null)
                {
                    IsModule = true,
                    IsAsync = isAsync,
                    Order = place,
                }
            );
            return;
        }
        if (type.Equals("importmap", StringComparison.OrdinalIgnoreCase))
        {
            load.Scripts.Add(new PageScript(script, deferred: false, null) { IsImportMap = true, Order = place });
            return;
        }
        if (script.HasAttribute("nomodule"))
            return;
        if (script.GetAttributeValue("src") is not { } src)
        {
            load.Scripts.Add(new PageScript(script, deferred: false, null) { Order = place });
            return;
        }
        // On a page that has all its files async runs as defer (D11).
        bool deferred = script.HasAttribute("defer") || isAsync;
        WebReference resolved = load.Identity.Resolve(src);
        if (!resolved.IsLoadable)
        {
            (PageIssueKind kind, string message) = ReportClassification.Unloaded("script", src, resolved, null);
            // There is no end to those that scripts write.
            if (order is null)
                load.Add(location, PageIssueSeverity.NotShown, kind, message);
            else
                load.Runtime.Add(kind, RuntimeIssues.Cut(message), load.FileName);
            // Its element hears of it in its turn.
            if (load.IsEarly)
                load.Scripts.Add(
                    new PageScript(script, deferred, resolved)
                    {
                        IsRead = true,
                        IsAsync = isAsync,
                        Order = place,
                    }
                );
            return;
        }
        load.Scripts.Add(new PageScript(script, deferred, resolved) { IsAsync = isAsync, Order = place });
    }

    // Reads the scripts' files in the background; the load completes once they are read, or before when it appears early.
    private void LoadScripts(Load load)
    {
        if (load.IsEarly)
        {
            foreach (PageScript script in load.Scripts)
                if (script is { File: null, IsModule: false, IsImportMap: false })
                    Compile(load, script, script.Inline);
            AskForModules(load);
        }
        List<PageScript> files = [.. load.Scripts.Where(script => script is { File: not null, IsRead: false })];
        if (files.Count == 0)
        {
            load.ScriptsRead = true;
            return;
        }
        int pending = files.Count;
        foreach (PageScript script in files)
            ReadScript(
                load,
                script,
                file =>
                {
                    if (RefusalOf(script, file) is { } reason)
                    {
                        (PageIssueKind kind, string message) = ReportClassification.Unloaded(
                            "script",
                            script.Element.GetAttributeValue("src") ?? "",
                            script.File!.Value,
                            reason,
                            file.Failure
                        );
                        load.Add(script.Element.SourcePosition, PageIssueSeverity.NotShown, kind, message);
                    }
                    if (--pending == 0)
                    {
                        load.ScriptsRead = true;
                        TryComplete(load);
                    }
                }
            );
    }

    private void ReadScript(Load load, PageScript script, Action<PageFile> done)
    {
        Encoding encoding = PageText.EncodingOf(script.Element.GetAttributeValue("charset")) ?? load.Document.Encoding;
        script.Integrity = script.Element.GetAttributeValue("integrity");
        CorsFetch? cors = CorsOf(load, script.Element, script.File!.Value.Location);
        script.IsReadable = cors is not null;
        load.Files.Read(
            script.File!.Value,
            NetworkDestination.Script,
            file => (File: file, Text: RefusalOf(script, file) is null ? file.Text(encoding) : null),
            read =>
            {
                if (!Continue(load))
                    return;
                script.Text = read.Text;
                script.IsRead = true;
                script.Arrived = load.NextArrival();
                (script.Answered, script.IsOpaque) = (read.File.Location, read.File.IsOpaque);
                if (script.Text is { } text)
                    Compile(load, script, text);
                done(read.File);
            },
            ReferrerPolicies.OfElement(script.Element),
            cors: cors,
            gate: load.Identity.Guard?.ScriptGateOf(script.Element)
        );
    }

    private static string? RefusalOf(PageScript script, PageFile file) =>
        file.RefusalAsScript ?? file.RefusalByIntegrity(script.Integrity);

    // Runs the document's scripts, the classic ones in order and then the deferred ones, each followed by its
    // microtask checkpoint.
    private void RunScripts(Load load)
    {
        if (
            !RunsScriptsOf(load)
            || load is { IsBlank: false, HasHandlers: false, Scripts.Count: 0 } && !_options.KeepsScriptEngine
        )
            return;
        var scripting = new PageScripting(this, load);
        load.Scripting = scripting;
        if (load.IsBlank)
        {
            scripting.Dom.BeginBlank();
            return;
        }
        foreach ((ViolationText text, HtmlElement? element) in load.Unheard)
            scripting.Dom.QueueViolation(text, element);
        load.Unheard.Clear();
        scripting.Dom.DetailsMade(load.Document);
        if (load.IsEarly)
        {
            scripting.Begin();
            return;
        }
        scripting.PreloadNamed();
        PageScript[] scripts = [.. load.Scripts];
        load.Scripts.Clear();
        foreach (PageScript script in scripts.Where(script => !script.Deferred || script.IsModule))
            if (!scripting.Prepare(script))
                scripting.RunWriting(script);
        scripting.Dom.SetReady("interactive");
        if (Array.Exists(scripts, script => !script.IsReady && script.IsModule))
        {
            scripting.RunWhenReady([.. scripts.Where(script => script.Deferred)]);
            return;
        }
        foreach (PageScript script in scripts.Where(script => script.Deferred))
            if (script.IsModule)
                scripting.RunAndTell(script);
            else
                scripting.Run(script);
        scripting.Loaded();
    }

    // More native stack than a layout takes at the depth boxes are laid out to: 0.8 MiB for nested inline-flex boxes in a
    // debug build.
    private const int LayoutStack = 1024 * 1024;

    private bool IsLayoutStale(Load page) =>
        _layoutDirty || page.Styles.IsDirty || page.Styles.Versions != _laidOutStyles || page.Fonts.HasMoved;

    // Lays the page out when it changed, as Update does before painting; a script that scrolls asks for it. Returns
    // whether it did: never again once a layout took too long.
    private bool LayOut(Load page)
    {
        SettleRadios();
        TakeImages();
        if (_layoutStopped is not null || !IsLayoutStale(page))
            return false;
        // Scripts ask for it from inside their own calls.
        if (IsBusy && !NativeStack.Has(LayoutStack))
            throw JsException.Range("Maximum call stack size exceeded");
        (HtmlElement, float)? anchor = FindAnchor(page);
        TimeSpan start = _host.Now;
        bool isLater = _layout is not null;
        StyleImpact made = StyleImpact.None;
        if (!Bounded(page, start, () => made = Refresh(page)))
        {
            if (_layout is not null)
                return false;
            LayOutPart(page, isLater);
            return _layout is not null;
        }
        TimeSpan end = _host.Now;
        TimeSpan spent = end - start;
        _lastLayout = (end, spent);
        Settle(page, made);
        KeepAnchor(anchor);
        if (spent > _options.Limits.LayoutTimeout)
        {
            Stop(page, spent);
            _stoppedUnpainted = true;
        }
        page.Scripting?.LaidOut(end, spent);
        ReadSheets(page);
        page.Fonts.LoadAsked();
        return made != StyleImpact.None;
    }

    // Brings the layout up to date with what the changes since ask for, and tells what that was.
    private StyleImpact Refresh(Load page)
    {
        if (!_layoutDirty && _layout is { } layout)
        {
            page.Styles.Update();
            StyleVersions now = page.Styles.Versions;
            bool movesOverflow = now.Overflow != _laidOutStyles.Overflow;
            bool movesFonts = page.Fonts.HasMoved;
            if (now == _laidOutStyles && !movesFonts)
                return StyleImpact.None;
            if (!movesFonts && now.Layout == _laidOutStyles.Layout && layout.Restyle(movesOverflow, new LayoutBudget(_meter)))
                return movesOverflow ? StyleImpact.Overflow : StyleImpact.Paint;
        }
        _layout = RunLayout(page, new LayoutBudget(_meter, room: page.RoomForLayout(_place is null)), _layout, keeps: true);
        page.HoldLayout(_layout.HeldBytes);
        NoteCut(page, _layout.IsCut);
        return StyleImpact.Layout;
    }

    private DocumentLayout RunLayout(Load page, LayoutBudget budget, DocumentLayout? last = null, bool keeps = false)
    {
        CssMedia media = Media;
        return DocumentLayout.Run(
            page.Document,
            page.Styles,
            page.Fonts.Measurer,
            _options.LineBreaker,
            (float)media.ViewportWidth,
            (float)media.ViewportHeight,
            page.Images.SizeOf,
            _options.Limits.MaxBoxLayouts,
            PaintOf,
            [.. TopLayer],
            page.Images.BackgroundSize,
            budget,
            RunsScriptsOf(page),
            last,
            keeps,
            page.Images.IsBroken
        );
    }

    // A layout is there or has other styles: what stood on it before is brought to it.
    private void Settle(Load page, StyleImpact made)
    {
        if (made >= StyleImpact.Overflow)
            RestoreScrolling();
        if (made == StyleImpact.Layout)
            _selection?.Invalidate();
        _layoutDirty = false;
        _laidOutStyles = page.Styles.Versions;
        page.Styles.Settled();
        // No other style changes with the rules of a highlight.
        if (made != StyleImpact.None || page.Scripting?.Dom.HasHighlights == true)
            _paintDirty = true;
    }

    // Where an error stands in the page's files: its script's start, plus the error's line and column in it.
    // An event handler attribute's errors all stand at its element, whose attributes have no position of their own.
    private sealed record ScriptOrigin(string? File, int Line, int Column, bool IsAttribute = false)
    {
        // Of another origin: the page's scripts are not told what went wrong in it.
        public bool IsMuted { get; init; }

        // What the names in an import() of a classic script start from; null for a module, whose own address that is, and
        // for a handler, which starts from the document.
        public string? Base { get; init; }

        // How the modules it imports are asked for: naming this file as the referrer, or null for the page.
        public string? Asker { get; init; }

        public NetworkCredentials Credentials { get; init; } = NetworkCredentials.SameOrigin;

        public ReferrerPolicy? Policy { get; init; }

        // What its element says to the page's policies, for what it imports too.
        public LoadTerms Terms { get; init; }

        // Of a file, as it was asked for: where a redirect led is not told. Null for the document.
        public string? Address { get; init; }
    }

    private static ScriptOrigin OriginOf(Load load, PageScript script)
    {
        if (script.File is { } file)
        {
            string address = script.Answered ?? file.Location;
            // An address of the page's own may lead to another origin, whose words the page is not told either.
            bool isMuted =
                file.Kind == WebReferenceKind.Web
                && !script.IsReadable
                && (script.IsOpaque || !load.Identity.IsOwn(file.Location) || !load.Identity.IsOwn(address));
            return new ScriptOrigin(load.Shown(file.Location), 1, 1)
            {
                IsMuted = isMuted,
                // Nor where it came from (HTML §8.1.4.2, creating a classic script).
                Base =
                    isMuted ? "about:blank"
                    : file.Kind == WebReferenceKind.Web ? address
                    : null,
                Asker = isMuted || file.Kind != WebReferenceKind.Web ? null : address,
                Credentials = CredentialsOf(script.Element),
                Policy = ReferrerPolicies.OfElement(script.Element),
                Terms = load.Identity.Guard?.TermsOf(script.Element) ?? default,
                Address = file.Location,
            };
        }
        HtmlSourcePosition at = script.Element.FirstChild is { SourcePosition.IsKnown: true } text
            ? text.SourcePosition
            : script.Element.SourcePosition;
        return new ScriptOrigin(load.FileName, Math.Max(at.Line, 1), Math.Max(at.Column, 1))
        {
            Base = load.Identity.BaseAddress.ToString(),
            Credentials = CredentialsOf(script.Element),
            Policy = ReferrerPolicies.OfElement(script.Element),
        };
    }

    // The page's side of its scripts: the engine and its DOM, and what the bindings ask of the page.
    private sealed partial class PageScripting : IScriptPage
    {
        private readonly WebPage _page;
        private readonly Load _load;
        private readonly ScriptPace _pace = new();
        private readonly List<(HtmlElement Link, bool Loaded)> _links;

        // The scripts that scripts put into the document and whose files are read, in the order they came. Those of this
        // computer are read one at a time, the first first.
        private readonly List<PageScript> _inserted = [];
        private bool _toldHeld;

        // A script changed the document since the last layout.
        private bool _changedByScript;

        public PageScripting(WebPage page, Load load)
        {
            _page = page;
            _load = load;
            PageScripting? around = load.IsBlank ? page._place?.Owner._current?.Scripting : null;
            _main = around?._main ?? this;
            Engine = new ScriptEngine(
                new ScriptEngineOptions
                {
                    Limits = page._options.Limits.Scripts,
                    Clock = () => page._host.Now,
                    Console = page._options.ScriptConsole,
                    ContainsFaults = page._options.ContainsScriptFaults,
                    ModuleHost = this,
                    CodeFromText = load.Identity.CodePolicy is null
                        ? null
                        : (text, isFunction) => RefuseCode(text, isFunction, isTrusted: false),
                    CodeFromTrustedText = load.Identity.CodePolicy is null
                        ? null
                        : (text, isFunction) => RefuseCode(text, isFunction, isTrusted: true),
                    OriginOfUnasked = new ScriptOrigin(load.FileName, 1, 1) { IsMuted = true },
                },
                around?.Engine
            )
            {
                TaskEnded = _main.TaskEnded,
                TaskTime = _main.TimeOfTask,
            };
            if (page._options.WallClock is { } wallClock)
                Engine.Realm.WallClock = wallClock;
            if (page._options.RandomNumbers is { } numbers)
                Engine.Realm.NextRandom = numbers();
            page._engine = Engine;
            Dom = new DomBindings(Engine, load.Document, this, around?.Dom);
            _main._kin.Add(this);
            if (ReferenceEquals(_main, this))
                Engine.Realm.Heap.HostCount = by => load.Memory.Change(by, load.IsFrame);
            _links = [.. load.Styles.SettledLinks];
            load.Images.Settled = Settled;
            load.Styles.LinkSettled = (link, loaded) => Settled(link, loaded);
            load.Styles.Kept = Engine.Realm.Heap.Grow;
        }

        // An element of the markup hears of its file once the scripts that stand before it have run, which may give it its
        // handler's functions and listeners.
        public void Settled(HtmlElement element, bool loaded, Func<bool>? stands = null)
        {
            if (_phase == Phase.Classic && _load.OrderOf(element) is < int.MaxValue and var order && order > ReachedOrder)
                _early.Add((order, element, loaded, stands));
            else
                Dom.QueueWhile(stands, element, loaded ? "load" : "error");
        }

        // The links whose sheets were read before the scripts ran are told of it now.
        private void TellLinks()
        {
            foreach ((HtmlElement link, bool loaded) in _links)
                Settled(link, loaded);
            _links.Clear();
        }

        // The document's own scripts have run.
        public void Loaded()
        {
            TellLinks();
            Dom.Loaded();
        }

        // Then lets go of a page taken away meanwhile, leaves it when a script asked to, and passes on the input that waited.
        private void TaskEnded(TimeSpan now, TimeSpan length, ScriptError? error)
        {
            Count(now, length, error?.Kind == ScriptErrorKind.Timeout);
            foreach (PageScripting one in _kin.ToArray())
            {
                one._page.CloseLeft();
                one._page.Leave();
            }
            _page.Root.PostHeld();
        }

        private TimeSpan TimeOfTask() =>
            MayTakeLong ? _page._options.Limits.LoadingTaskTimeout : _page._options.Limits.Scripts.TaskTimeout;

        // The page whose scripts reach into this one, a blank frame, else itself: for the scripts of all of them together it
        // counts the time and ends their tasks.
        private readonly PageScripting _main;
        private readonly List<PageScripting> _kin = [];

        /// <summary>The page shows another document, or is gone.</summary>
        public void End()
        {
            if (ReferenceEquals(_main, this))
            {
                Engine.Realm.Heap.LeaveShare();
                return;
            }
            _main._kin.Remove(this);
            Dom.ClearTasks();
            Dom.Leave(_page.IsGone);
        }

        // A layout: its time is the scripts' when they made it necessary, and one a script forced is in its task's. Those between
        // the scripts of the document are there so that the page is seen, and not the scripts' doing, as long as they last.
        public void LaidOut(TimeSpan now, TimeSpan length)
        {
            _lastLayout = length;
            if (_ranDocument)
                _documentLayouts += length;
            bool isFree = _ranDocument && _documentLayouts <= MostDocumentLayouts * _page._options.Limits.LayoutTimeout;
            if (_changedByScript && !Engine.IsBusy && !isFree)
                _main.Count(now, length, timedOut: false);
            _changedByScript = _ranDocument = false;
        }

        // How many times as long as one may take the layouts last that the document's own scripts bring.
        private const int MostDocumentLayouts = 5;

        // One of them has run since the last layout.
        private bool _ranDocument;
        private TimeSpan _documentLayouts;

        // How many times as long as one may take the tasks last that run while the page loads.
        private const int MostLoadingTasks = 5;

        private TimeSpan _loading;
        private bool _isLate;

        // The page is still being made, and the one of the window with it: nobody works with it yet, and its scripts have all to
        // do at once.
        private bool IsLoading =>
            HasLoadingTime
            && Dom?.ReadyState != "complete"
            && (_page._place is null || _page.Root._current is { HasEnded: false });

        private bool HasLoadingTime => !_isLate && _loading < MostLoadingTasks * _page._options.Limits.LoadingTaskTimeout;

        // An application makes its parts in tasks after the load event, and one that is ended in the middle of that never shows
        // them: a page has the time of one that loads until somebody clicks or presses a key in it.
        private bool MayTakeLong => IsLoading || HasLoadingTime && _page._place is null && !_load.WasActivated;

        // Holds or stops scripts that take too much of the time; what they take while the page loads counts by half.
        private void Count(TimeSpan now, TimeSpan length, bool timedOut)
        {
            bool isLoading = IsLoading;
            if (MayTakeLong)
                _loading += length;
            _isLate |= timedOut;
            _pace.Add(now, isLoading ? length / 2 : length, timedOut);
            if (Engine.StoppedBy is null && _pace.Excess(now) is { } excess)
            {
                Engine.Stop(new ScriptError(ScriptErrorKind.Limit, "RangeError", excess, 1, 1));
                Report(PageIssueKind.Limit, excess);
            }
            else if (!_toldHeld && _pace.IsHeld(now))
            {
                _toldHeld = true;
                Report(PageIssueKind.Limit, "The scripts take more than half of the time: their timers run once a second.");
            }
            if (Engine.StoppedBy is null)
                return;
            foreach (PageScripting one in _kin)
            {
                one.Dom.ClearTasks();
                one._inserted.Clear();
                one.ClearDocumentScripts();
            }
        }

        public bool AreTimersHeld => _main._pace.IsHeld(_page._host.Now);

        public ScriptEngine Engine { get; }

        public DomBindings Dom { get; }

        public void Run(PageScript script)
        {
            Reach(script.Order);
            if (!MayRun(script))
            {
                script.Text = null;
                (_load.CodeAhead, script.Code) = (_load.CodeAhead - (script.Code?.Bytes ?? 0), null);
                return;
            }
            if (script.Code is { } code)
            {
                script.Code = null;
                _load.CodeAhead -= code.Bytes;
                Run(script.Element, () => Engine.Run(code));
                return;
            }
            string? text = script.File is null ? script.Inline : script.Text;
            if (text is not null)
                Run(text, WebPage.OriginOf(_load, script), script.Element);
        }

        // A policy that a script put into the page counts for the files that were read before it too.
        private bool MayRun(PageScript script)
        {
            if (_load.Identity.Guard is not { IsActive: true } guard)
                return true;
            if (script.File is not { } file)
                return guard.AllowsScript(script.Element, script.Inline);
            LoadGate gate = guard.ScriptGateOf(script.Element);
            if (script.Text is null || gate.RefusalOf(file) is not { } refusal)
                return true;
            guard.TellRefusal(gate, file);
            NotLoaded(script.Element.GetAttributeValue("src") ?? "", file, refusal);
            return false;
        }

        public void RunLink(string address, HtmlElement? link)
        {
            // The URL standard takes steps as `/../` out of some: what runs is what the hash of a policy is of.
            string? written = WebAddress.Parse(address, null)?.ToString();
            if (_load.Identity.Guard?.AllowsAddress(written, link) == false)
                return;
            string code = WebReference.CodeOf(written ?? address);
            ScriptOrigin origin = link is null
                ? new ScriptOrigin(_load.FileName, 1, 1, IsAttribute: true)
                : (ScriptOrigin)OriginOf(link);
            Run(
                null,
                () =>
                {
                    string? checkedCode = code;
                    if (WatchesTrustedTypes)
                    {
                        ScriptResult asked = Engine.RunTask(() =>
                        {
                            checkedCode = Dom.CodeOfLink(code);
                            return JsValue.Undefined;
                        });
                        if (asked.Error is not null || checkedCode is null)
                            return asked;
                    }
                    return Engine.EvaluateScript(checkedCode, origin);
                }
            );
        }

        private void Run(string text, ScriptOrigin origin, HtmlElement? element) =>
            Run(element, () => Engine.EvaluateScript(text, origin));

        // The element is null for a module, which has no document.currentScript.
        private void Run(HtmlElement? element, Func<ScriptResult> run)
        {
            if (!IsShown || Engine.StoppedBy is not null)
                return;
            HtmlElement? outer = Dom.CurrentScript;
            Dom.CurrentScript = element;
            try
            {
                ScriptResult result = run();
                // Its promise jobs still see it as the script that runs.
                if (result.Error is { } error)
                    Dom.Failed(error);
                Dom.Checkpoint();
            }
            finally
            {
                Dom.CurrentScript = outer;
            }
        }

        // HTML §4.12.1: an inline script runs before the call that inserted it returns, any other once its file is read.
        public void RunInserted(HtmlElement element, string? code = null)
        {
            string type = (element.GetAttributeValue("type") ?? "").Trim();
            if (type.Equals("importmap", StringComparison.OrdinalIgnoreCase))
            {
                AddImportMap(new PageScript(element, deferred: false, null) { Given = code });
                return;
            }
            if (type.Equals("module", StringComparison.OrdinalIgnoreCase))
            {
                var module = new PageScript(element, deferred: true, null)
                {
                    IsModule = true,
                    Given = code,
                    IsAsked = true,
                    IsAsync = Dom.IsAsyncScript(element),
                };
                Heap.Allocate(Heap.ObjectBytes);
                _inserted.Add(module);
                LoadModule(module);
                return;
            }
            if (element.HasAttribute("nomodule"))
                return;
            if (element.GetAttributeValue("src") is not { } src)
            {
                Run(new PageScript(element, deferred: false, null) { Given = code });
                return;
            }
            WebReference file = _load.Identity.Resolve(src);
            if (!file.IsLoadable)
            {
                NotLoaded(src, file, null);
                Settled(element, loaded: false);
                return;
            }
            _inserted.Add(
                new PageScript(element, deferred: false, file)
                {
                    IsAsync = file.Kind == WebReferenceKind.Web && Dom.IsAsyncScript(element),
                }
            );
            ReadInserted();
        }

        public void RunWritten(HtmlElement element)
        {
            string type = (element.GetAttributeValue("type") ?? "").Trim();
            if (!ReportClassification.ScriptTypes.Contains(type))
                return;
            _load.Identity.Guard?.Written(element);
            bool isClassic = !(
                type.Equals("importmap", StringComparison.OrdinalIgnoreCase)
                || type.Equals("module", StringComparison.OrdinalIgnoreCase)
            );
            if (!isClassic || element.HasAttribute("nomodule") || element.HasAttribute("src"))
            {
                int known = _inserted.Count;
                RunInserted(element);
                if (isClassic && _inserted.Count > known)
                    _inserted[known].IsWritten = true;
                return;
            }
            var script = new PageScript(element, deferred: false, null) { IsWritten = true };
            if (!_inserted.Exists(before => before is { IsAsync: false, IsModule: false }))
            {
                RunWriting(script);
                return;
            }
            Heap.Allocate(Heap.ObjectBytes);
            (script.IsAsked, script.Arrived) = (true, _load.NextArrival());
            _inserted.Add(script);
        }

        public bool IsBlankDocument => IsShown && _load.IsBlank;

        public void Reopened()
        {
            if (IsShown && _page._place is { } place)
                FrameCompleted(place);
        }

        private void NotLoaded(string src, WebReference file, string? reason, NetworkFailure failure = NetworkFailure.None)
        {
            (PageIssueKind kind, string message) = ReportClassification.Unloaded("script", src, file, reason, failure);
            Report(kind, message);
        }

        private void ReadInserted()
        {
            bool isFirst = true;
            for (int i = 0; i < _inserted.Count; i++)
            {
                PageScript script = _inserted[i];
                if (script.IsModule)
                    continue;
                if (!script.IsAsked && (isFirst || script.File is { Kind: WebReferenceKind.Web }))
                {
                    script.IsAsked = true;
                    ReadReported(script);
                }
                isFirst = false;
            }
        }

        private void ReadReported(PageScript script) =>
            _page.ReadScript(
                _load,
                script,
                file =>
                {
                    if (RefusalOf(script, file) is { } reason)
                        NotLoaded(script.Element.GetAttributeValue("src") ?? "", script.File!.Value, reason, file.Failure);
                }
            );

        public IEnumerable<HtmlElement> InsertedScripts => _inserted.Concat(WaitingOfDocument).Select(script => script.Element);

        public IEnumerable<string> InsertedTexts =>
            _inserted.Where(script => script.IsModule).Concat(WaitingOfDocument).Select(script => script.Text ?? "");

        public long NextArrival() => _load.NextArrival();

        public long? ReadScriptArrival =>
            (NextRead?.Arrived, NextAsync?.Arrived) switch
            {
                (null, var other) => other,
                (var inserted, null) => inserted,
                var (inserted, other) => Math.Min(inserted.Value, other.Value),
            };

        // Of the scripts that need not wait for one before them, the one that was read first.
        private PageScript? NextRead
        {
            get
            {
                PageScript? next = null;
                bool isHeld = false;
                foreach (PageScript script in _inserted)
                {
                    if (script.IsReady && (script.IsAsync || !isHeld) && !(next?.Arrived <= script.Arrived))
                        next = script;
                    isHeld |= !script.IsAsync;
                }
                return next;
            }
        }

        public void RunReadScript()
        {
            PageScript? script = NextRead;
            if (NextAsync is { } early && !(script?.Arrived <= early.Arrived))
            {
                RunNext();
                _ranDocument = true;
                TellReached();
                return;
            }
            if (script is null)
                return;
            _inserted.Remove(script);
            RunAndTell(script);
            if (IsShown)
                ReadInserted();
        }

        /// <summary>Runs a classic script of a page that has all its files, and those that it writes.</summary>
        public void RunWriting(PageScript script)
        {
            Dom.BeginWriting(script.Element);
            Run(script);
            foreach (HtmlElement element in Dom.EndWriting())
                if (ReportClassification.ScriptTypes.Contains((element.GetAttributeValue("type") ?? "").Trim()))
                {
                    _load.Identity.Guard?.Written(element);
                    RunInserted(element);
                }
        }

        // A script's element hears once its file has run, or could not be read.
        public void RunAndTell(PageScript script)
        {
            if (script.IsModule)
            {
                RunModule(script);
                return;
            }
            if (script.IsWritten)
                RunWriting(script);
            else
                Run(script);
            if (IsShown && script.File is not null)
                Dom.Fire(
                    script.Element,
                    EventInterface.Event,
                    script.Text is null ? "error" : "load",
                    bubbles: false,
                    cancelable: false
                );
        }

        public bool IsReading =>
            Images.IsReadingRequested
            || Fonts.IsLoading
            || _load.Frames.Exists(HoldsLoad)
            || _load.IsReadingSheets
            || Styles.HasNewLinks
            || _inserted.Count > 0
            || _async.Count > 0;

        public TimeSpan Now => _page._host.Now;

        public CssMedia Media => _page.Media;

        public double DevicePixelRatio => _page.Media.DevicePixelRatio;

        public (float X, float Y) Scroll
        {
            get
            {
                if (!IsShown)
                    return default;
                if (_page._scrollTarget is not null)
                    Layout();
                return (_page._scrollX, _page._scrollY);
            }
        }

        public bool IsShown => ReferenceEquals(_page._current, _load);

        public StyleEngine Styles
        {
            get
            {
                SettleRadios();
                return _load.Styles;
            }
        }

        public void HighlightsChanged()
        {
            if (IsShown)
                _page._paintDirty = true;
        }

        public ComputedStyle? StyleOf(HtmlElement element, string? pseudo)
        {
            if (!IsShown)
                return null;
            ComputedStyle? style = null;
            // One that no slot shows has none, until it is asked for.
            if (pseudo is null && !Styles.IsDirty && Styles.StyleOf(element) is { } known)
                style = known;
            else
            {
                _page.Bounded(_load, Now, () => style = Styles.GetComputedStyle(element, pseudo));
                _page.ReadSheets(_load);
            }
            if (LayOutContainers(element, pseudo is not null))
                _page.Bounded(_load, Now, () => style = Styles.GetComputedStyle(element, pseudo));
            return style;
        }

        // A style that asks for the size of a container is there once the page is laid out.
        private bool LayOutContainers(HtmlElement element, bool isPseudo) =>
            _page._layoutStopped is null
            && _page.IsLayoutStale(_load)
            && Styles.FollowsContainer(element, isPseudo)
            && Layout() is not null;

        public WebImageStore Images => _load.Images;

        public PageFonts Fonts => _load.Fonts;

        public StorageArea? StorageOf(bool isSession) => _page.StorageOf(_load, isSession);

        public bool IsSecure => _load.Identity.IsSecure && (_page.Parent is not { } around || around.IsSecure);

        public bool HasOpaqueOrigin => _load.Identity is { IsWeb: true, Origin.IsOpaque: true };

        // A layout is one long step, and so is moving every box of one: the script's deadline is checked right after. What the
        // user's last input scrolls to is there before a script reads or moves it.
        public DocumentLayout? Layout()
        {
            if (!IsShown)
                return null;
            if (_page.LayOut(_load) | _page.ApplyPendingScroll())
                Engine.Realm.Interpreter.RequestCheck();
            return _page._layout;
        }

        public void ScrollTo(HtmlElement? element, float x, float y, ScrollBehavior behavior)
        {
            if (Layout() is not { } layout)
                return;
            Engine.Realm.Interpreter.RequestCheck();
            _page.ScrollBox(layout, element, x, y, behavior);
        }

        public void ScrollIntoView(HtmlElement element, string block, string inline, ScrollBehavior behavior)
        {
            if (Layout() is not { } layout)
                return;
            Engine.Realm.Interpreter.RequestCheck();
            _page.ScrollIntoView(layout, element, block, inline, behavior);
        }

        public void Focus(HtmlElement? element, bool scroll)
        {
            _changedByScript = true;
            if (IsShown)
                _page.FocusFromScript(_load, element, scroll);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public bool Click(HtmlElement element, Func<bool> dispatch)
        {
            bool goes = IsShown ? _page.Click(_load, element, dispatch, new ClickSource(null, ByScript: true)) : dispatch();
            Engine.Realm.Interpreter.RequestCheck();
            return goes;
        }

        public HtmlElement? PointerCapture => IsShown ? _page._capture : null;

        public bool CapturePointer(HtmlElement? element)
        {
            if (!IsShown || element is not null && _page._buttons == 0)
                return false;
            _page._capture = element;
            return true;
        }

        public void Submit(HtmlElement form, HtmlElement? submitter)
        {
            if (IsShown)
                _page.Submit(_load, form, submitter, new ClickSource(null, ByScript: true));
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void SubmitAtOnce(HtmlElement form)
        {
            if (!IsShown)
                return;
            if (_page._options.Network is null)
                Report(PageIssueKind.Html, ReportClassification.FormNotSent);
            else
                _page.Send(_load, form, null, new ClickSource(null, ByScript: true));
            Engine.Realm.Interpreter.RequestCheck();
        }

        public bool WillValidate(HtmlElement element) => IsShown && _page.WillValidate(element);

        public FieldFaults FaultsOf(HtmlElement element) => IsShown ? _page.FaultsOf(element) : FieldFaults.None;

        public string ValidationMessage(HtmlElement element) => IsShown ? _page.ValidationMessage(element) : "";

        public void CustomErrorChanged(HtmlElement element)
        {
            if (IsShown)
                _page.CustomErrorChanged(_load, element);
        }

        public bool CheckValidity(HtmlElement element, bool report)
        {
            bool isValid = !IsShown || _page.CheckValidity(_load, element, report);
            Engine.Realm.Interpreter.RequestCheck();
            return isValid;
        }

        public void Reset(HtmlElement form)
        {
            if (IsShown)
                _page.Reset(_load, form);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void ShowDialog(HtmlElement dialog, bool modal)
        {
            if (IsShown)
                _page.ShowDialog(_load, dialog, modal);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void CloseDialog(HtmlElement dialog, string? returnValue)
        {
            if (IsShown)
                _page.CloseDialog(_load, dialog, returnValue);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public bool IsModal(HtmlElement dialog) => IsShown && _page.IsModalNow(dialog);

        public bool IsPopoverOpen(HtmlElement element) => IsShown && _page._openPopovers.ContainsKey(element);

        public void ShowPopover(HtmlElement element, HtmlElement? source)
        {
            if (IsShown)
                _page.ShowPopover(_load, element, source);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void HidePopover(HtmlElement element)
        {
            if (IsShown)
                _page.HidePopover(_load, element, focusBack: true, null);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public IReadOnlyList<HtmlElement?> TakeScrolled() => IsShown ? _page.TakeScrolled() : [];

        public bool HasScrolled => IsShown && _page.HasScrolled;

        public string SelectedText(bool forScript = false)
        {
            if (!IsShown)
                return "";
            if (_page._focused is { } focused && _page.FieldOf(focused) is { IsText: true, IsPassword: false } text)
            {
                int end = Math.Min(text.SelectionEnd, text.Value.Length);
                int start = Math.Min(text.SelectionStart, end);
                // A script can select text of the page while a field keeps the focus.
                if (start < end || _page._selection is not { IsStarted: true })
                    return forScript && TextSelection.IsInShadowTree(focused) ? "" : text.Value[start..end];
            }
            // What the script has just made counts, and has no style yet.
            if (_load.Document.DocumentElement is { } root)
                StyleOf(root, null);
            return _page._selection?.Text(forScript) ?? "";
        }

        // Reading a select's options, a radio button's group and what a click activates walk the document at worst: the
        // script's deadline is checked right after.
        public FormFieldState? FieldOf(HtmlElement element)
        {
            SettleRadios();
            FormFieldState? field = IsShown ? _page.FieldOf(element) : null;
            if (field is { IsStale: true })
                Engine.Realm.Interpreter.RequestCheck();
            return field;
        }

        public void FieldSet(FormFieldState field) => _page.FieldSetByScript(field);

        public void SetChecked(FormFieldState field, bool value)
        {
            _changedByScript = true;
            _page.SetCheckedByScript(field, value);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void SetIndeterminate(FormFieldState field, bool value)
        {
            _changedByScript = true;
            _page.SetIndeterminate(field, value);
        }

        // It reads the whole tree of a radio button that came.
        private void SettleRadios()
        {
            if (IsShown && _page.SettleRadios())
                Engine.Realm.Interpreter.RequestCheck();
        }

        public void RadioCame(HtmlElement element)
        {
            if (IsShown)
                _page.RadioCame(element);
        }

        public void DetailsOpened(HtmlElement details)
        {
            WebPage.DetailsOpened(details);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void DetailsCame(IReadOnlyList<HtmlElement> details)
        {
            WebPage.DetailsCame(details);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void MarkupChanged(HtmlElement element, string? attribute)
        {
            _changedByScript = true;
            if (IsShown)
                _page.MarkupChanged(_load, element, attribute);
        }

        public void NodeInserted()
        {
            if (IsShown)
                _page._selection?.Invalidate();
        }

        public void TextChanged(HtmlTextNode text, TextEdit? edit)
        {
            if (IsShown)
                _page._selection?.TextChanged(text, edit);
        }

        public void TextJoined(HtmlTextNode text, int length, HtmlTextNode next)
        {
            if (IsShown)
                _page._selection?.TextJoined(text, length, next);
        }

        public void NodeRemoved(HtmlNode parent, HtmlNode? previous)
        {
            if (IsShown)
                _page.NodeRemoved(parent, previous);
        }

        public bool IsMuted(object? origin) => origin is ScriptOrigin { IsMuted: true };

        public void MetaCame(HtmlElement element)
        {
            if (IsShown)
                _page.MetaCame(_load, element);
        }

        public void FrameCame(HtmlElement element)
        {
            if (IsShown && IsFrame(element))
                _page.FrameCame(_load, element);
        }

        public void AutofocusCame(HtmlElement element)
        {
            if (IsShown)
                _page.AutofocusCame(_load, element);
        }

        public bool HasActivation => IsShown && _page.HasActivation;

        public bool HasBeenActive => IsShown && _load.WasActivated;

        public void Navigate(string href, NavigationMode mode)
        {
            if (IsShown)
                _page.NavigateFromScript(_load, href, mode);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public bool CopyText(string text) => IsShown && _page.MayWriteClipboard(_load) && _page._host.SetClipboardText(text);

        public bool IsLaidOutSince(DocumentLayout layout, StyleVersions styles) =>
            IsShown && _page._layout is { } last && (!ReferenceEquals(last, layout) || _page._laidOutStyles != styles);

        public void FillRandom(Span<byte> bytes) => _page._host.FillRandom(bytes);

        public object OriginOf(HtmlElement element)
        {
            HtmlSourcePosition at = element.SourcePosition;
            return new ScriptOrigin(_load.FileName, Math.Max(at.Line, 1), Math.Max(at.Column, 1), IsAttribute: true);
        }

        // A control loses the focus at once when it is disabled; what else that does waits for the next key or frame.
        public HtmlElement? FocusedElement => IsShown && _page._focused is { } at && !IsDisabledControl(at) ? at : null;

        public PageIdentity Identity => _load.Identity;

        public string ContentType => _load.ContentType;

        public string Charset => PageText.NameOf(_load.Document.Encoding);

        public string Cookies =>
            Identity is { IsWeb: true, Origin.IsOpaque: false } && _page._options.Network is { } network
                ? network.GetScriptCookies(Identity.SenderAddress, Identity.Initiator)
                : "";

        public void SetCookie(string cookie)
        {
            if (Identity is { IsWeb: true, Origin.IsOpaque: false } && _page._options.Network is { } network)
                network.SetScriptCookie(Identity.SenderAddress, Identity.Initiator, cookie);
        }

        public void Report(PageIssueKind kind, string message) =>
            _load.Runtime.Add(kind, RuntimeIssues.Cut(message), _load.FileName);

        public void Failed(ScriptError error) => Report(error, rejected: false);

        public void Rejected(ScriptError error) => Report(error, rejected: true);

        public bool AsksToStay() => IsShown && Dom.IsRunnable && Dom.AsksToStay();

        // Where the script that runs now is; null while none does.
        public (string Address, int Line, int Column)? PlaceNow
        {
            get
            {
                if (!Engine.IsBusy)
                    return null;
                ScriptError here = Engine.PlaceHere;
                if (here.Origin is not ScriptOrigin origin || here.Line == 0)
                    return null;
                (_, int line, int column) = PlaceOf(here);
                return (origin.Address ?? _load.Identity.Address, line, column);
            }
        }

        public (string File, int Line, int Column) PlaceOf(ScriptError error) =>
            error.Origin is not ScriptOrigin origin ? (_load.FileName ?? "", error.Line, error.Column)
            : error.IsInMadeCode ? (origin.File ?? "", error.Line, error.Column)
            : origin.IsAttribute ? (origin.File ?? "", origin.Line, origin.Column)
            : (
                origin.File ?? "",
                origin.Line + error.Line - 1,
                error.Line == 1 ? origin.Column + error.Column - 1 : error.Column
            );

        // The policies of the markup count for the scripts after them.
        private void Reach(int order) => _load.Identity.CodePolicy?.Reach(_phase == Phase.Classic ? order : int.MaxValue);

        public void ReachHere() => Reach(_running ?? ReachedOrder);

        private JsException? RefuseCode(string text, bool isFunction, bool isTrusted) =>
            CodeRefusal(text, isFunction ? "Function" : "eval", isTrusted) is { } refusal ? JsException.Eval(refusal) : null;

        public string? CodeRefusal(string text, string sink, bool isTrusted)
        {
            ReachHere();
            if (_load.Identity is not { CodePolicy: { } policy, Guard: { } guard })
                return null;
            // The page's default policy for texts is not asked about code: where it has one, none can tell what it would say.
            if (!isTrusted && (policy.RequiresTrustedTypes || policy.WatchesTrustedTypes && !Dom.ChecksCode))
                guard.ViolateText(policy.ViolatedByText()!, sink, sink == "Function" ? WithoutStart(text) : text);
            if ((isTrusted || !policy.RequiresTrustedTypes) && policy.ViolatedByCode() is { } violated)
                guard.ViolateCode(violated, text);
            if ((isTrusted ? policy.TrustedRefusal : policy.Refusal) is not { } refusal)
                return null;
            if (_toldRefusal != refusal)
            {
                Report(Engine.ErrorHere(JsException.Eval(refusal)), rejected: false);
                _toldRefusal = refusal;
            }
            return refusal;
        }

        // Trusted Types §4.2.4: what is shown of a function starts behind what its constructor writes before every one.
        private static string WithoutStart(string text)
        {
            const string Start = " anonymous";
            int at = text.IndexOf(Start, StringComparison.Ordinal);
            return at < 0 ? text : text[(at + Start.Length)..];
        }

        public bool RefusesText(string sink, string text)
        {
            if (_load.Identity is { CodePolicy: { } policy, Guard: { } guard } && policy.ViolatedByText() is { } violated)
                guard.ViolateText(violated, sink, text);
            return _load.Identity.CodePolicy?.RequiresTrustedTypes == true;
        }

        public bool WatchesTrustedTypes
        {
            get
            {
                if (_load.Identity.CodePolicy is not { } policy)
                    return false;
                ReachHere();
                return policy.WatchesTrustedTypes;
            }
        }

        public PolicyNameRefusal PolicyNameRefusal(string name, bool isTaken)
        {
            ReachHere();
            if (_load.Identity is not { CodePolicy: { } policy, Guard: { } guard })
                return isTaken && name == "default" ? Bindings.PolicyNameRefusal.Taken : Bindings.PolicyNameRefusal.None;
            List<LoadPolicy> violated = [];
            PolicyNameRefusal refusal = policy.RefusalOfName(name, isTaken, violated);
            guard.ViolateText(violated, null, name);
            return refusal;
        }

        // What a policy refused is told once, whether a script caught it or not.
        private string? _toldRefusal;

        private void Report(ScriptError error, bool rejected)
        {
            if (_toldRefusal is not null && error.Name == "EvalError" && error.Message == _toldRefusal)
                return;
            string? location = _load.FileName;
            if (error.Origin is ScriptOrigin && PlaceOf(error) is var (file, line, column))
                location = file.Length == 0 ? $"{line}:{column}" : $"{file}:{line}:{column}";
            bool limit = error.Kind is ScriptErrorKind.Limit or ScriptErrorKind.Timeout;
            string message = RuntimeIssues.Cut(error.Message.TrimEnd('\n'));
            if (!limit && error.Name.Length > 0)
                message = $"{RuntimeIssues.Cut(error.Name)}: {message}";
            if (rejected)
                message = "Uncaught (in promise) " + message;
            _load.Runtime.Add(limit ? PageIssueKind.Limit : PageIssueKind.Script, message, location);
        }
    }
}
