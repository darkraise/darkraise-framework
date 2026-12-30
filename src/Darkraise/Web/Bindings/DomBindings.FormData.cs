using Darkraise.Css.Selectors;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// FormData (XMLHttpRequest §4): names with texts or files, filled by hand or from a form as if it were submitted.
internal sealed partial class DomBindings
{
    // The forms whose data is being collected (HTML's constructing entry list flag).
    private readonly HashSet<HtmlElement> _collecting = new(ReferenceEqualityComparer.Instance);
    private JsObject _formDataPrototype = null!;
    private JsObject _formDataIteratorPrototype = null!;

    private void AddFormData()
    {
        JsObject p = _formDataPrototype = new JsObject(Realm.ObjectPrototype);
        _formDataIteratorPrototype = new JsObject(Realm.IteratorPrototype);
        Realm.AddIteratorPrototype(_formDataIteratorPrototype, "FormData Iterator");
        Interface(
            "FormData",
            p,
            null,
            (realm, arguments, newTarget) =>
            {
                var made = new DomFormData(Realm.PrototypeFor(newTarget, p));
                if (Argument(arguments, 0) is not { IsUndefined: false } given)
                    return made.AsValue();
                if ((given.ObjectOrNull as DomNode)?.Node is not HtmlElement { LocalName: "form", Foreign: null } form)
                    throw JsException.Type("Failed to construct 'FormData': parameter 1 is not of type 'HTMLFormElement'.");
                return Collect(made, form, SubmitterOf(form, Argument(arguments, 1), 2, "construct 'FormData'")).AsValue();
            }
        );
        Method(p, "append", 2, static (realm, self, arguments) => Of(realm).PutEntry(self, arguments, "append"));
        Method(p, "set", 2, static (realm, self, arguments) => Of(realm).PutEntry(self, arguments, "set"));
        NamedEntry(
            p,
            "delete",
            static (_, data, name) =>
            {
                data.Remove(name);
                return JsValue.Undefined;
            }
        );
        NamedEntry(
            p,
            "get",
            static (_, data, name) => data.Find(name, 0) is >= 0 and var at ? data.Entries[at].Value : JsValue.Null
        );
        NamedEntry(
            p,
            "getAll",
            static (realm, data, name) =>
            {
                var all = new JsArray(realm.ArrayPrototype);
                for (int at = 0; (at = data.Find(name, at)) >= 0; at++)
                    all.Append(data.Entries[at].Value);
                return all.AsValue();
            }
        );
        NamedEntry(p, "has", static (_, data, name) => data.Find(name, 0) >= 0);
        Method(
            p,
            "forEach",
            1,
            static (_, self, arguments) =>
            {
                DomFormData data = FormDataThis(self);
                RequireArguments(arguments, 1, "forEach", "FormData");
                if (arguments[0].ObjectOrNull is not JsFunction callback)
                    throw JsException.Type("Failed to execute 'forEach' on 'FormData': parameter 1 is not of type 'Function'.");
                JsValue receiver = Argument(arguments, 1);
                for (int i = 0; i < data.Entries.Count; i++)
                {
                    Heap.Step();
                    (string name, JsValue value) = data.Entries[i];
                    callback.Call(receiver, [value, name, self]);
                }
                return JsValue.Undefined;
            }
        );
        Iteration("keys", IterationKind.Keys);
        Iteration("values", IterationKind.Values);
        Iteration("entries", IterationKind.Entries);
        p.Add(Realm.SymbolIterator, p.Get("entries"), PropertyFlags.Hidden);

        void Iteration(string name, IterationKind kind) =>
            Method(
                p,
                name,
                0,
                (_, self, _) => new FormDataIterator(_formDataIteratorPrototype, FormDataThis(self), kind).AsValue()
            );
    }

    private static DomFormData FormDataThis(JsValue self) =>
        self.ObjectOrNull as DomFormData ?? throw JsException.Type("Illegal invocation");

    private void NamedEntry(JsObject p, string method, Func<Realm, DomFormData, string, JsValue> run) =>
        Method(
            p,
            method,
            1,
            (realm, self, arguments) =>
            {
                DomFormData data = FormDataThis(self);
                RequireArguments(arguments, 1, method, "FormData");
                return run(realm, data, WellFormed(realm, arguments[0]));
            }
        );

    private JsValue PutEntry(JsValue self, ReadOnlySpan<JsValue> arguments, string method)
    {
        DomFormData data = FormDataThis(self);
        RequireArguments(arguments, 2, method, "FormData");
        string name = WellFormed(Realm, arguments[0]);
        var blob = arguments[1].ObjectOrNull as DomBlob;
        JsValue fileName = Argument(arguments, 2);
        if (blob is null && arguments.Length > 2)
            throw JsException.Type($"Failed to execute '{method}' on 'FormData': parameter 2 is not of type 'Blob'.");
        JsValue value =
            blob is null ? WellFormed(Realm, arguments[1])
            : blob is DomFile && fileName.IsUndefined ? arguments[1]
            : NewFile(
                blob.Bytes,
                blob.Type,
                fileName.IsUndefined ? "blob" : WellFormed(Realm, fileName),
                (blob as DomFile)?.LastModified
            );
        if (method == "set")
            data.Set(name, value);
        else
            data.Append(name, value);
        return JsValue.Undefined;
    }

    private JsValue NewFile(ReadOnlyMemory<byte> bytes, string type, string name, double? lastModified) =>
        new DomFile(_filePrototype, bytes, type, name, lastModified ?? Realm.WallClock().ToUnixTimeMilliseconds()).AsValue();

    // The button that a script says submits a form; doing what is for the errors' words.
    private HtmlElement? SubmitterOf(HtmlElement form, JsValue given, int parameter, string doing)
    {
        if (given.IsUndefined || given.IsNull)
            return null;
        if ((given.ObjectOrNull as DomNode)?.Node is not HtmlElement submitter)
            throw JsException.Type($"Failed to {doing}: parameter {parameter} is not of type 'HTMLElement'.");
        if (!FormControls.Submits(submitter))
            throw JsException.Type($"Failed to {doing}: The specified element is not a submit button.");
        return ReferenceEquals(FormOf(submitter), form)
            ? submitter
            : throw Realm.DomException(
                "NotFoundError",
                $"Failed to {doing}: The specified element is not owned by this form element."
            );
    }

    // What the form would send, which its formdata event may change.
    private DomFormData Collect(DomFormData data, HtmlElement form, HtmlElement? submitter)
    {
        if (!_collecting.Add(form))
            throw Realm.DomException("InvalidStateError", "Failed to construct 'FormData': The form is constructing entry list.");
        try
        {
            var source = new FormEntrySource { FieldOf = Page.FieldOf, Layout = Page.Layout };
            Offer(form, data, FormSubmissionEntries.Of(form, submitter, source));
            return data;
        }
        finally
        {
            _collecting.Remove(form);
        }
    }

    // What a form sends after its formdata event; null while that event of the same form is heard.
    internal List<FormEntry>? EntriesOf(HtmlElement form, HtmlElement? submitter, FormEntrySource source)
    {
        if (!_collecting.Add(form))
            return null;
        try
        {
            List<FormEntry> entries = FormSubmissionEntries.Of(form, submitter, source);
            if (!Hears(form, "formdata"))
                return entries;
            var data = new DomFormData(_formDataPrototype);
            Offer(form, data, entries);
            return data.Entries.ConvertAll(static entry =>
                entry.Value.ObjectOrNull is DomFile file
                    ? new FormEntry(entry.Name, file.Name, new FormFile(file.Type, file.Bytes))
                    : new FormEntry(entry.Name, entry.Value.AsString())
            );
        }
        finally
        {
            _collecting.Remove(form);
        }
    }

    private void Offer(HtmlElement form, DomFormData data, List<FormEntry> entries)
    {
        foreach ((string name, string value, FormFile? file) in entries)
            data.Append(name, file is null ? value : NewFile(file.Bytes, file.Type, value, null));
        Fire(form, EventInterface.FormData, "formdata", bubbles: true, cancelable: false, ("formData", data.AsValue()));
    }
}

/// <summary>The names and values of a form, in order: each value a text or a file.</summary>
internal sealed class DomFormData(JsObject prototype) : JsObject(prototype)
{
    public List<(string Name, JsValue Value)> Entries { get; } = [];

    public int Find(string name, int from)
    {
        for (int i = from; i < Entries.Count; i++)
        {
            Heap.Step();
            if (Entries[i].Name == name)
                return i;
        }
        return -1;
    }

    public void Append(string name, JsValue value)
    {
        Heap.Allocate(IntPtr.Size + Heap.ValueBytes);
        Entries.Add((name, value));
    }

    // The first of the name takes the value, and the others go.
    public void Set(string name, JsValue value)
    {
        int first = Find(name, 0);
        if (first < 0)
        {
            Append(name, value);
            return;
        }
        Entries[first] = (name, value);
        Heap.Step(Entries.Count);
        int at = 0;
        Entries.RemoveAll(entry => at++ > first && entry.Name == name);
    }

    public void Remove(string name)
    {
        Heap.Step(Entries.Count);
        Entries.RemoveAll(entry => entry.Name == name);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)Entries.Count * (IntPtr.Size + Heap.ValueBytes));
        foreach ((string name, JsValue value) in Entries)
        {
            tracer.VisitReference(name);
            tracer.Visit(value);
        }
    }
}

/// <summary>An iterator over a form's data as it is when it comes to it.</summary>
internal sealed class FormDataIterator(JsObject prototype, DomFormData data, IterationKind kind) : JsIterator(prototype)
{
    private int _next;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        if (_next >= data.Entries.Count)
            return false;
        (string name, JsValue entry) = data.Entries[_next++];
        value =
            kind == IterationKind.Keys ? name
            : kind == IterationKind.Values ? entry
            : new JsArray(realm.ArrayPrototype, [name, entry]).AsValue();
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(data);
    }
}
