using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// document.write (HTML §8.4). The parser has read the whole document before its first script runs, so what a script writes is
// put in behind that script once it ends, which is where a browser's parser would meet it.
internal sealed partial class DomBindings
{
    private StringBuilder? _written;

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
            static (_, self, _) =>
            {
                DocumentThis(self);
                return self;
            }
        );
        Method(
            DocumentPrototype,
            "close",
            0,
            static (_, self, _) =>
            {
                DocumentThis(self);
                return JsValue.Undefined;
            }
        );
    }

    private void Write(ReadOnlySpan<JsValue> arguments, bool endsLine)
    {
        if (_written is not { } written)
        {
            Page.Report(
                PageIssueKind.Script,
                "A script wrote into the document when it was read already: what it wrote is left out."
            );
            return;
        }
        foreach (JsValue argument in arguments)
            Append(Text(Realm, argument));
        if (endsLine)
            Append("\n");

        void Append(string text)
        {
            if (written.Length + (long)text.Length > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(2L * text.Length);
            Heap.StepText(text.Length);
            written.Append(text);
        }
    }

    /// <summary>Lets the script that runs next write into the document.</summary>
    public void BeginWriting() => _written = new StringBuilder();

    /// <summary>Puts in what a script wrote, and gives the scripts among it, which have not run.</summary>
    public IReadOnlyList<HtmlElement> EndWriting(HtmlElement script)
    {
        (StringBuilder? written, _written) = (_written, null);
        var scripts = new List<HtmlElement>();
        if (written is not { Length: > 0 } || !IsRunnable)
            return scripts;
        ScriptResult result = Engine.RunTask(() =>
        {
            HtmlNode? before = script.NextSibling;
            HtmlElement? parent = script.ParentNode as HtmlElement;
            if (parent is null || !IsInPage(script))
                (parent, before) = (BodyOf(Document), null);
            if (parent is null)
                return JsValue.Undefined;
            Heap.Allocate(2L * written.Length);
            HtmlDocumentFragment made = Parse(written.ToString(), parent);
            foreach (HtmlElement element in Elements(made))
                if (element is { LocalName: "script", IsSvg: false })
                {
                    Heap.Allocate(IntPtr.Size);
                    scripts.Add(element);
                }
            if (ReferenceEquals(parent, HeadOf(Document)) && BodyOf(Document) is { } body)
                MoveContent(made, body);
            Insert(parent, made, before, "write", "Document");
            return JsValue.Undefined;
        });
        if (result.Error is { } error)
            Failed(error);
        // What the task's end left out of the document does not run.
        scripts.RemoveAll(element => !ReferenceEquals(RootOf(element), Document));
        return scripts;
    }

    // The head ends before the first node that has no place in it.
    private void MoveContent(HtmlDocumentFragment made, HtmlElement body)
    {
        HtmlNode? first = made.FirstChild;
        while (first is not null && BelongsInHead(first))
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
        Insert(body, content, body.FirstChild, "write", "Document");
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
