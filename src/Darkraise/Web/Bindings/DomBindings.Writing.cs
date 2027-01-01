using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web.Bindings;

// document.write (HTML §8.4). The parser has read the whole document before its first script runs, so what a script writes is
// put in behind that script, which is where a browser's parser would meet it: as soon as every element it began has ended, and
// what is left once the script ends.
internal sealed partial class DomBindings
{
    private WrittenMarkup? _written;

    // What document.write gets of a blank document that it was opened for, until the document is complete again.
    private WrittenMarkup? _opened;
    private bool _isClosed;

    public bool IsOpened => _opened is not null;

    private void AddWriting()
    {
        foreach (string name in new[] { "write", "writeln" })
            Method(
                DocumentPrototype,
                name,
                0,
                (realm, self, arguments) =>
                {
                    if (!IsInert(self))
                        Of(realm).Write(arguments, name == "writeln");
                    return JsValue.Undefined;
                }
            );
        Method(
            DocumentPrototype,
            "open",
            0,
            static (realm, self, _) =>
            {
                if (!IsInert(self))
                    Of(realm).OpenDocument();
                return self;
            }
        );
        Method(
            DocumentPrototype,
            "close",
            0,
            static (realm, self, _) =>
            {
                if (!IsInert(self))
                    Of(realm).CloseDocument();
                return JsValue.Undefined;
            }
        );
    }

    private void Write(ReadOnlySpan<JsValue> arguments, bool endsLine)
    {
        string[] texts = TextsToWrite(arguments, endsLine ? "writeln" : "write");
        if (_written is null)
            OpenDocument();
        if ((_written ?? _opened) is not { } written)
        {
            Page.Report(
                PageIssueKind.Script,
                "A script wrote into the document when it was read already: what it wrote is left out."
            );
            return;
        }
        foreach (string text in texts)
            Append(text);
        if (endsLine)
            Append("\n");
        if (ReferenceEquals(written, _opened))
        {
            if (written.IsWhole)
                PutInOpened(written);
            else if (!_isPuttingIn)
            {
                _isPuttingIn = true;
                Realm.Enqueue(new WritingJob(this));
            }
        }
        else if (written.Text.Length > 0 && written.IsWhole)
            PutIn(written);

        void Append(string text)
        {
            if (written.Text.Length + (long)text.Length > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(2L * text.Length);
            Heap.StepText(text.Length);
            written.Add(text);
        }
    }

    // Trusted ones as they are; with a plain one among them they are checked as one text.
    private string[] TextsToWrite(ReadOnlySpan<JsValue> arguments, string method)
    {
        var texts = new string[arguments.Length];
        bool areTrusted = true;
        for (int i = 0; i < texts.Length; i++)
        {
            string? trusted = TrustedTextOf(arguments[i], TrustedKind.Html);
            areTrusted &= trusted is not null;
            texts[i] = trusted ?? Text(Realm, arguments[i]);
        }
        if (areTrusted || !Page.RequiresTrustedTypes)
            return texts;
        long length = texts.Sum(static text => (long)text.Length);
        if (length > Realm.MaxStringLength)
            throw JsException.Range("Invalid string length");
        Heap.Allocate(Heap.StringBytes(length));
        return [Checked(Realm, string.Concat(texts), TrustedKind.Html, "Document", method, isMethod: true)];
    }

    // HTML §8.4.1, for a blank document alone: what it holds goes, with the listeners there, and what is written takes its place.
    private void OpenDocument()
    {
        if (_opened is not null || _written is not null || !Page.IsBlankDocument)
            return;
        Heap.Allocate(Heap.ObjectBytes * 4);
        _opened = new WrittenMarkup(null);
        _isClosed = _hasLoaded = _awaitsLoad = false;
        _windowListeners = new EventListeners();
        if (WrapperOf(Document) is { } wrapper)
            wrapper.Listeners = null;
        ReplaceAll(Document, null);
        ReadyState = "loading";
    }

    private void CloseDocument()
    {
        if (_opened is not { } opened || _isClosed)
            return;
        _isClosed = true;
        PutInOpened(opened);
        if (!ReferenceEquals(_opened, opened) || !IsRunnable)
            return;
        SetReady("interactive");
        Loaded();
    }

    private bool _isPuttingIn;

    // What was written and begins elements that did not end yet is put in once the script has ended.
    private sealed class WritingJob(DomBindings dom) : Microtask(Heap.ObjectBytes)
    {
        public override void Run(Realm realm)
        {
            dom._isPuttingIn = false;
            if (dom._opened is { } opened && dom.IsRunnable)
                dom.PutInOpened(opened);
        }

        internal override void Trace(HeapTracer tracer) => tracer.Add(Heap.ObjectBytes);
    }

    private void PutInOpened(WrittenMarkup opened)
    {
        if (opened.Text.Length == 0 && Document.DocumentElement is not null)
            return;
        if (Document.DocumentElement is null)
            PutInWhole(opened);
        else
            PutIn(opened);
        HtmlElement[] scripts = [.. opened.Scripts];
        opened.Scripts.Clear();
        foreach (HtmlElement script in scripts)
        {
            Heap.Step();
            if (IsInPage(script) && ReferenceEquals(script.OwnerDocument, Document) && ReferenceEquals(_opened, opened))
                Page.RunWritten(script);
        }
    }

    private void PutInWhole(WrittenMarkup opened)
    {
        string markup = opened.Take();
        HtmlDocument made = Parsed(
            markup,
            runsScripts: true,
            (options, token) => HtmlParser.Parse(markup, options, token),
            static one => one.LimitsHit,
            allowsShadowTrees: true
        );
        Heap.Allocate(SubtreeSize(made));
        if (made.IsQuirksMode != Document.IsQuirksMode)
        {
            Document.IsQuirksMode = made.IsQuirksMode;
            FollowQuirks();
            Page.Styles.QuirksChanged();
        }
        foreach (HtmlElement element in Elements(made))
            if (element is { LocalName: "script", IsSvg: false })
            {
                Heap.Allocate(IntPtr.Size);
                opened.Scripts.Add(element);
            }
        DetailsMade(made);
        while (made.FirstChild is { } child)
        {
            Heap.Step();
            Insert(Document, child, null, "write", "Document");
        }
    }

    /// <summary>Lets the script that runs next write into the document.</summary>
    public void BeginWriting(HtmlElement script) => _written = new WrittenMarkup(script);

    /// <summary>Puts in the rest of what the script wrote, and gives the scripts among all of it, which have not run.</summary>
    public IReadOnlyList<HtmlElement> EndWriting()
    {
        (WrittenMarkup? written, _written) = (_written, null);
        if (written is null || !IsRunnable)
            return [];
        if (written.Text.Length > 0)
        {
            ScriptResult result = Engine.RunTask(() =>
            {
                PutIn(written);
                return JsValue.Undefined;
            });
            if (result.Error is { } error)
                Failed(error);
        }
        if (written.Scripts.Count == 0)
            return [];
        // What the task's end left out of the document does not run, nor what there was no time to look for.
        ScriptResult looked = Engine.RunTask(() =>
        {
            var known = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance) { Document };
            written.Scripts.RemoveAll(element => !IsUnder(known, element));
            return JsValue.Undefined;
        });
        if (looked.Error is not { } late)
            return written.Scripts;
        Failed(late);
        return [];
    }

    // Whether a node is one of the known or under one. The way up to it is known from then on, so the scripts of one tree take
    // no more steps than it has nodes.
    private static bool IsUnder(HashSet<HtmlNode> known, HtmlNode node)
    {
        var way = new List<HtmlNode>();
        for (HtmlNode? at = node; at is not null; at = at.ParentNode)
        {
            if (known.Contains(at))
            {
                known.UnionWith(way);
                return true;
            }
            Heap.Step();
            Heap.Allocate(2 * Heap.ValueBytes);
            way.Add(at);
        }
        return false;
    }

    private void PutIn(WrittenMarkup written)
    {
        HtmlNode? last = written.Last is { ParentNode: not null } known && IsInPage(known) ? known : written.Script;
        HtmlNode? before = last?.NextSibling;
        var parent = last?.ParentNode as HtmlElement;
        if (last is null || parent is null || !IsInPage(last))
            (parent, before) = (BodyOf(Document), null);
        if (parent is null)
            return;
        Heap.Allocate(2L * written.Text.Length);
        HtmlDocumentFragment made = Parse(written.Take(), parent);
        foreach (HtmlElement element in Elements(made))
            if (element is { LocalName: "script", IsSvg: false })
            {
                Heap.Allocate(IntPtr.Size);
                written.Scripts.Add(element);
            }
        if (ReferenceEquals(parent, HeadOf(Document)) && BodyOf(Document) is { } body)
            MoveContent(written, made, body);
        if (made.FirstChild is null)
            return;
        // The parser makes one text of what follows on a text.
        if (written.Last is HtmlTextNode text && ReferenceEquals(last, text) && made.FirstChild is HtmlTextNode next)
        {
            Heap.Allocate(2L * (text.Text.Length + next.Text.Length));
            text.NodeValue = text.Text + next.Text;
            made.RemoveChild(next);
            if (made.FirstChild is null)
                return;
        }
        written.Last = made.LastChild;
        Insert(parent, made, before, "write", "Document");
    }

    // The head ends before the first node that has no place in it.
    private void MoveContent(WrittenMarkup written, HtmlDocumentFragment made, HtmlElement body)
    {
        HtmlNode? first = made.FirstChild;
        while (written.LastInBody is null && first is not null && BelongsInHead(first))
        {
            Heap.Step();
            first = first.NextSibling;
        }
        if (first is null)
            return;
        var content = new HtmlDocumentFragment(Document);
        while (first is not null)
        {
            Heap.Step();
            HtmlNode? next = first.NextSibling;
            content.AppendChild(first);
            first = next;
        }
        HtmlNode? after = ReferenceEquals(written.LastInBody?.ParentNode, body) ? written.LastInBody : null;
        written.LastInBody = content.LastChild;
        Insert(body, content, after is null ? body.FirstChild : after.NextSibling, "write", "Document");
    }

    private static bool BelongsInHead(HtmlNode node) =>
        node switch
        {
            HtmlTextNode text => string.IsNullOrWhiteSpace(text.Text),
            HtmlElement element => element.LocalName
                is "base"
                    or "link"
                    or "meta"
                    or "noscript"
                    or "script"
                    or "style"
                    or "template"
                    or "title",
            _ => true,
        };
}
