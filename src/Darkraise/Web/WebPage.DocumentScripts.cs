using Darkraise.Scripting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// The scripts of a page that appears early, in the order of HTML §4.12.1: a classic one once those before it have run and the
// sheets named before it are read, one with async as soon as it is read, deferred ones and modules after the classic ones, and
// then DOMContentLoaded. They run in the turns of Update, and between two turns the host paints and passes on input.
public sealed partial class WebPage
{
    // Shorter ones are read in less than a millisecond.
    private const int LongScript = 16 * 1024;

    private const int MaxCompiling = 2;

    // Reads a long script into code as background work, a few of a page at a time. One that is not read there is by the
    // engine, in its turn.
    private void Compile(Load load, PageScript script, string text)
    {
        if (!load.IsEarly || text.Length < LongScript || text.Length > _options.Limits.Scripts.MaxSourceLength)
            return;
        script.IsCompiling = true;
        load.ToCompile.Enqueue((script, text));
        CompileNext(load);
    }

    private void CompileNext(Load load)
    {
        while (load.Compiling < MaxCompiling && load.ToCompile.TryDequeue(out var next))
        {
            (PageScript script, string text) = next;
            load.Compiling++;
            ScriptOrigin origin = OriginOf(load, script);
            ScriptLimits limits = _options.Limits.Scripts;
            CancellationToken token = load.Token;
            _host.RunBackground(() =>
            {
                ScriptCode? code = null;
                try
                {
                    code = ScriptCode.Read(text, origin, limits, token);
                }
                // A fault of the reading is met again by the engine, which reports it; an exception that leaves background
                // work ends the process.
                catch (Exception) { }
                _host.Post(() =>
                {
                    if (!Continue(load))
                        return;
                    load.Compiling--;
                    script.Code = code;
                    script.IsCompiling = false;
                    CompileNext(load);
                });
            });
        }
    }

    private sealed partial class Load
    {
        internal Queue<(PageScript Script, string Text)> ToCompile { get; } = new();

        internal int Compiling { get; set; }
    }

    private sealed partial class PageScripting
    {
        private static readonly TimeSpan FirstTurn = TimeSpan.FromMilliseconds(8);
        private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(1);

        private readonly Queue<PageScript> _classic = new();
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

        private IEnumerable<PageScript> WaitingOfDocument => _classic.Concat(_deferred).Concat(_async);

        /// <summary>Runs those that are there already, before the page is painted, and tells of the files that are.</summary>
        public void Begin()
        {
            foreach (PageScript script in _load.Scripts)
                if (script.IsAsync)
                    _async.Add(script);
                else
                    (script.Deferred ? _deferred : _classic).Enqueue(script);
            _phase = Phase.Classic;
            RunDocument(Now + FirstTurn);
            if (!IsShown)
                return;
            TellLinks();
            Images.SettleNamed();
        }

        private void ClearDocumentScripts()
        {
            _classic.Clear();
            _deferred.Clear();
            _async.Clear();
            _phase = Phase.Done;
        }

        public bool HasDocumentTask =>
            _async.Exists(script => script.IsReady)
            || _phase switch
            {
                Phase.Classic => _classic.Count == 0 || IsDue(_classic.Peek()),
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
                worked = true;
            }
            return worked;
        }

        private void RunNext()
        {
            if (_async.Find(script => script.IsReady) is { } read)
            {
                _async.Remove(read);
                RunAndTell(read);
            }
            else if (_phase == Phase.Classic && _classic.TryDequeue(out PageScript? next))
                RunAndTakeWritten(next);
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
            Dom.BeginWriting();
            RunAndTell(script);
            IReadOnlyList<HtmlElement> written = Dom.EndWriting(script.Element);
            if (written.Count == 0 || !IsShown)
                return;
            int known = _load.Scripts.Count;
            foreach (HtmlElement element in written)
                ScanScript(_load, element, script.Element.SourcePosition, runs: true, script.Order);
            PageScript[] added = [.. _load.Scripts.Skip(known)];
            PageScript[] waiting = [.. _classic];
            _classic.Clear();
            foreach (PageScript next in added.Where(next => next is { IsAsync: false, Deferred: false }).Concat(waiting))
                _classic.Enqueue(next);
            foreach (PageScript next in added.Where(next => next.IsAsync || next.Deferred))
                if (next.IsAsync)
                    _async.Add(next);
                else
                    _deferred.Enqueue(next);
            foreach (PageScript next in added.Where(next => next is { File: not null, IsRead: false }))
                ReadReported(next);
        }
    }
}
