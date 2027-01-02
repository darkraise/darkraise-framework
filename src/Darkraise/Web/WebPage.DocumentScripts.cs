using Darkraise.Scripting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// The scripts of a page that appears early, in the order of HTML §4.12.1: a classic one once those before it have run and the
// sheets named before it are read, one with async as soon as it is read and those before it have run, deferred ones and modules after the classic ones, and
// then DOMContentLoaded. They run in the turns of Update, and between two turns the host paints and passes on input.
public sealed partial class WebPage
{
    // Shorter ones are read in less than a millisecond.
    private const int LongScript = 16 * 1024;

    private const int MaxCompiling = 2;

    // The part of what the scripts may hold that code may take before its turn.
    private const int CodeAheadShare = 8;

    // The scripts that wait for their turn, and the bytes of the code that was read ahead, for tests.
    internal (int Scripts, long Code) Ahead => _current is { } page ? (page.Scripting?.Waiting ?? 0, page.CodeAhead) : default;

    // Reads a long script into code as background work, a few of a page at a time. One that is not read there is by the
    // engine, in its turn.
    private void Compile(Load load, PageScript script, string text)
    {
        if (!load.IsEarly || text.Length < LongScript || text.Length > _options.Limits.Scripts.MaxSourceLength)
            return;
        script.IsCompiling = true;
        // What is checked when it runs is what was read here.
        if (script.File is null)
            script.Given = text;
        ScriptOrigin origin = OriginOf(load, script);
        ScriptLimits limits = _options.Limits.Scripts;
        Compile(
            load,
            () => ScriptCode.Read(text, origin, limits, _options.Limits.LoadingTaskTimeout, load.Token),
            code =>
            {
                script.Code = code;
                script.IsCompiling = false;
                if (code is null)
                    return;
                load.CodeAhead += code.Bytes;
                load.Scripting?.Engine.Realm.Heap.Grow(code.Bytes);
            }
        );
    }

    private void Compile(Load load, Func<ScriptCode?> read, Action<ScriptCode?> done)
    {
        load.ToCompile.Enqueue((read, done));
        CompileNext(load);
    }

    private void CompileNext(Load load)
    {
        while (load.Compiling < MaxCompiling && load.ToCompile.TryDequeue(out var next))
        {
            (Func<ScriptCode?> read, Action<ScriptCode?> done) = next;
            // The engine reads it in its turn.
            if (load.CodeAhead >= _options.Limits.Scripts.MaxLiveBytes / CodeAheadShare)
            {
                done(null);
                continue;
            }
            load.Compiling++;
            _host.RunBackground(() =>
            {
                ScriptCode? code = null;
                try
                {
                    code = read();
                }
                // A fault of the reading is met again by the engine, which reports it; an exception that leaves background
                // work ends the process.
                catch (Exception) { }
                _host.Post(() =>
                {
                    if (!Continue(load))
                        return;
                    load.Compiling--;
                    done(code);
                    CompileNext(load);
                });
            });
        }
    }

    private sealed partial class Load
    {
        private long _arrivals;

        internal long NextArrival() => ++_arrivals;

        internal Queue<(Func<ScriptCode?> Read, Action<ScriptCode?> Done)> ToCompile { get; } = new();

        internal int Compiling { get; set; }

        // What the code takes that waits for its script's turn.
        internal long CodeAhead { get; set; }
    }

    private sealed partial class PageScripting
    {
        private static readonly TimeSpan FirstTurn = TimeSpan.FromMilliseconds(8);
        private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(1);

        // The next one on top: what it writes comes before those behind it.
        private readonly Stack<PageScript> _classic = new();
        private readonly Queue<PageScript> _deferred = new();
        private readonly List<PageScript> _async = [];
        private Phase _phase = Phase.Done;
        private TimeSpan _lastLayout;

        private enum Phase
        {
            Classic,
            Deferred,
            Done,
        }

        // The events of elements that the parser would not have met yet: a classic script before them has to run first.
        private readonly List<(int Order, HtmlElement Element, bool IsLoaded, Func<bool>? Stands)> _early = [];

        // How far the parser of HTML would have come.
        private int ReachedOrder =>
            _phase != Phase.Classic ? int.MaxValue
            : _classic.FirstOrDefault(script => script is { IsModule: false, IsImportMap: false }) is { } next ? next.Order
            : int.MaxValue;

        // One that the parser would not have met yet does not run, however soon its file is there.
        private PageScript? NextAsync =>
            _async.Count > 0 && ReachedOrder is var reached
                ? _async.Where(script => script.IsReady && script.Order <= reached).MinBy(script => script.Arrived)
                : null;

        // The place of the script that the parser waits for while it runs; null while it is another's turn.
        private int? _running;

        private void TellReached()
        {
            if (_early.Count == 0)
                return;
            int reached = ReachedOrder;
            foreach ((int order, HtmlElement element, bool isLoaded, Func<bool>? stands) in _early.ToArray())
                if (order <= reached)
                    Dom.QueueWhile(stands, element, isLoaded ? "load" : "error");
            _early.RemoveAll(told => told.Order <= reached);
        }

        public int Waiting => _classic.Count + _deferred.Count + _async.Count + _load.Scripts.Count;

        public long CodeAhead => _load.CodeAhead;

        private IEnumerable<PageScript> WaitingOfDocument => _classic.Concat(_deferred).Concat(_async);

        /// <summary>Runs those that are there already, before the page is painted, and tells of the files that are.</summary>
        public void Begin()
        {
            PreloadNamed();
            TakeScripts();
            _phase = Phase.Classic;
            RunDocument(Now + FirstTurn);
            if (!IsShown)
                return;
            TellLinks();
            Images.SettleNamed();
        }

        // What has run is let go: the queues alone hold a script, until its turn.
        private void TakeScripts()
        {
            List<PageScript> scripts = _load.Scripts;
            foreach (PageScript script in scripts)
                if (script.IsAsync)
                    _async.Add(script);
                else if (script.Deferred)
                    _deferred.Enqueue(script);
            // The parser meets a module among the classic scripts, and what it needs is asked for from then on.
            for (int i = scripts.Count - 1; i >= 0; i--)
                if (scripts[i] is { IsAsync: false, Deferred: false } or { IsModule: true })
                    _classic.Push(scripts[i]);
            scripts.Clear();
        }

        /// <summary>Goes on with the deferred scripts of a page that has its other files, as their modules come.</summary>
        public void RunWhenReady(IReadOnlyList<PageScript> deferred)
        {
            foreach (PageScript script in deferred)
                _deferred.Enqueue(script);
            _phase = Phase.Deferred;
            _load.HasEnded = false;
        }

        private void ClearDocumentScripts()
        {
            _classic.Clear();
            _deferred.Clear();
            _async.Clear();
            _early.Clear();
            _load.Scripts.Clear();
            _load.ToCompile.Clear();
            _load.CodeAhead = 0;
            _phase = Phase.Done;
        }

        public bool HasDocumentTask =>
            NextAsync is not null
            || _phase switch
            {
                Phase.Classic => !_classic.TryPeek(out PageScript? next) || next.IsModule || next.IsImportMap || IsDue(next),
                Phase.Deferred => _deferred.Count == 0 || IsDue(_deferred.Peek()),
                _ => false,
            };

        // Which sheets a new one imports is known once the rules are built with it.
        private bool IsDue(PageScript script) =>
            script.IsReady
            && !_load.Styles.HasNewLinks
            && !_load.IsReadingSheetsBefore(script.Deferred ? int.MaxValue : script.Order);

        // Scripts have at least as much time as the layout that they bring after each turn.
        public bool RunDocument(TimeSpan until)
        {
            until += _lastLayout < LongestTurn ? _lastLayout : LongestTurn;
            bool worked = false;
            while (Dom.IsRunnable && !(worked && Now >= until) && HasDocumentTask)
            {
                RunNext();
                _ranDocument = true;
                TellReached();
                worked = true;
            }
            return worked;
        }

        private void RunNext()
        {
            if (NextAsync is { } read)
            {
                _async.Remove(read);
                RunAndTell(read);
            }
            else if (_phase == Phase.Classic && _classic.TryPop(out PageScript? next))
            {
                if (!Prepare(next))
                    RunAndTakeWritten(next);
            }
            else if (_phase == Phase.Deferred && _deferred.TryDequeue(out next))
                RunAndTell(next);
            else if (_phase == Phase.Classic)
            {
                _phase = Phase.Deferred;
                Dom.SetReady("interactive");
            }
            else
            {
                _phase = Phase.Done;
                Loaded();
            }
        }

        // The scripts it writes stand behind it, and run before those that the document has there.
        private void RunAndTakeWritten(PageScript script)
        {
            Dom.BeginWriting(script.Element);
            _running = script.Order;
            RunAndTell(script);
            _running = null;
            IReadOnlyList<HtmlElement> written = Dom.EndWriting();
            if (written.Count == 0 || !IsShown)
                return;
            foreach (HtmlElement element in written)
            {
                _load.Identity.Guard?.Written(element);
                ScanScript(_load, element, script.Element.SourcePosition, runs: true, script.Order);
            }
            PageScript[] added = [.. _load.Scripts];
            TakeScripts();
            foreach (PageScript next in added.Where(next => next is { File: not null, IsRead: false }))
                ReadReported(next);
        }
    }
}
