using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// Blob, File and FileReader (File API) and the object URLs of blobs. A blob's bytes never change: slices and a file made
// from one blob share them, and what a reader gives is read when it is asked for and told of in later tasks.
internal sealed partial class DomBindings
{
    // A browser has no such cap: a page that needs more has forgotten to give them up.
    internal const int MaxObjectUrls = 1024;

    private readonly Dictionary<string, DomBlob> _objectUrls = new(StringComparer.Ordinal);
    private int _objectUrlsMade;
    private JsObject _blobPrototype = null!;
    private JsObject _filePrototype = null!;

    private void AddFiles()
    {
        JsObject blobs = _blobPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction blob = Interface(
            "Blob",
            blobs,
            null,
            static (realm, arguments, newTarget) =>
            {
                JsObject prototype = Realm.PrototypeFor(newTarget, Of(realm)._blobPrototype);
                JsObject? options = Options(
                    Argument(arguments, 1),
                    "Failed to construct 'Blob': The provided value is not of type 'BlobPropertyBag'."
                );
                (ReadOnlyMemory<byte> bytes, string type) = Of(realm).Parts(Argument(arguments, 0), options, "Blob");
                return new DomBlob(prototype, bytes, type).AsValue();
            }
        );
        Getter(blobs, "size", static (_, self, _) => BlobThis(self).Bytes.Length);
        Getter(blobs, "type", static (_, self, _) => BlobThis(self).Type);
        Method(blobs, "slice", 0, static (realm, self, arguments) => Of(realm).Slice(BlobThis(self), arguments));
        Method(
            blobs,
            "text",
            0,
            static (realm, self, _) =>
            {
                DomBlob read = BlobThis(self);
                return Resolved(realm, TextOf(read.Bytes.Span));
            }
        );

        Method(
            blobs,
            "arrayBuffer",
            0,
            static (realm, self, _) =>
            {
                DomBlob read = BlobThis(self);
                return Resolved(realm, realm.NewBuffer(Copy(read.Bytes.Span)).AsValue());
            }
        );
        Method(
            blobs,
            "bytes",
            0,
            static (realm, self, _) =>
            {
                DomBlob read = BlobThis(self);
                return Resolved(realm, NewBytes(realm, Copy(read.Bytes.Span)).AsValue());
            }
        );
        Method(
            blobs,
            "stream",
            0,
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                DomStream stream = dom.NewByteStream(0);
                stream.Start(new BytesSource(dom, BlobThis(self).Bytes));
                return stream.AsValue();
            }
        );

        JsObject files = _filePrototype = new JsObject(blobs);
        Interface(
            "File",
            files,
            blob,
            static (realm, arguments, newTarget) =>
            {
                if (arguments.Length < 2)
                    throw JsException.Type(
                        $"Failed to construct 'File': 2 arguments required, but only {arguments.Length} present."
                    );
                JsObject prototype = Realm.PrototypeFor(newTarget, Of(realm)._filePrototype);
                JsObject? options = Options(
                    Argument(arguments, 2),
                    "Failed to construct 'File': The provided value is not of type 'FilePropertyBag'."
                );
                (ReadOnlyMemory<byte> bytes, string type) = Of(realm).Parts(arguments[0], options, "File");
                string name = WellFormed(realm, arguments[1]);
                JsValue modified = options?.Get("lastModified") ?? JsValue.Undefined;
                double at = modified.IsUndefined
                    ? realm.WallClock().ToUnixTimeMilliseconds()
                    : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, modified));
                return new DomFile(prototype, bytes, type, name, double.IsFinite(at) ? at : 0).AsValue();
            },
            length: 2
        );
        Getter(files, "name", static (_, self, _) => FileThis(self).Name);
        Getter(files, "lastModified", static (_, self, _) => FileThis(self).LastModified);
        Getter(files, "webkitRelativePath", static (_, self, _) => FileThis(self) is null ? JsValue.Undefined : "");

        AddFileReader();
        AddObjectUrls();
        Page.Images.Objects = ObjectAt;
    }

    internal static byte[] Copy(ReadOnlySpan<byte> bytes)
    {
        Heap.Step(1 + bytes.Length / 4096);
        Heap.Allocate(Heap.HeaderBytes + bytes.Length);
        return bytes.ToArray();
    }

    private static JsValue Resolved(Realm realm, JsValue value)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        realm.ResolvePromise(promise, value);
        return promise.AsValue();
    }

    private static DomBlob BlobThis(JsValue self) => self.ObjectOrNull as DomBlob ?? throw JsException.Type("Illegal invocation");

    private static DomFile FileThis(JsValue self) => self.ObjectOrNull as DomFile ?? throw JsException.Type("Illegal invocation");

    // The bytes of a constructor's parts, one after the other, and the type its options give.
    private (ReadOnlyMemory<byte> Bytes, string Type) Parts(JsValue given, JsObject? options, string type)
    {
        var parts = new List<object>();
        long total = 0;
        if (!given.IsUndefined || type == "File")
        {
            if (given.ObjectOrNull is not { } list || list.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
                throw JsException.Type(
                    given.ObjectOrNull is null
                        ? $"Failed to construct '{type}': The provided value cannot be converted to a sequence."
                        : $"Failed to construct '{type}': The object must have a callable @@iterator property."
                );
            IteratorRecord
                .From(Realm, given, iterate)
                .ForEach(part =>
                {
                    Heap.Allocate(IntPtr.Size);
                    if (part.ObjectOrNull is DomBlob blob)
                    {
                        parts.Add(blob);
                        total += blob.Bytes.Length;
                        return;
                    }
                    // As it is now: the script may change it later.
                    if (Realm.TryGetBytes(part, out ReadOnlySpan<byte> bytes))
                    {
                        parts.Add(new DomBlob(_blobPrototype, Copy(bytes), ""));
                        total += bytes.Length;
                        return;
                    }
                    string text = Text(Realm, part);
                    Heap.StepText(text.Length);
                    parts.Add(text);
                    total += Encoding.UTF8.GetByteCount(text);
                });
        }
        if (options?.Get("endings") is { IsUndefined: false } endings)
        {
            string ending = Text(Realm, endings);
            if (ending is not ("transparent" or "native"))
                throw JsException.Type(
                    $"Failed to construct '{type}': Failed to read the 'endings' property from 'BlobPropertyBag': The provided value '{RuntimeIssues.Cut(ending)}' is not a valid enum value of type EndingType."
                );
            if (ending == "native")
                total = NativeEndings(parts);
        }
        string media = options?.Get("type") is { IsUndefined: false } named ? MediaType(Text(Realm, named)) : "";
        if (parts is [DomBlob only])
            return (only.Bytes, media);
        // A part may be one large blob many times over: they are counted before they are copied.
        Heap.Allocate(Heap.HeaderBytes + total);
        if (total > Array.MaxLength)
            throw JsException.Range("Invalid blob length");
        var bytes = new byte[total];
        int at = 0;
        foreach (object part in parts)
            if (part is DomBlob blob)
            {
                Heap.Step(1 + blob.Bytes.Length / 4096);
                blob.Bytes.CopyTo(bytes.AsMemory(at));
                at += blob.Bytes.Length;
            }
            else
            {
                Heap.StepText(((string)part).Length);
                at += Encoding.UTF8.GetBytes((string)part, bytes.AsSpan(at));
            }
        return (bytes, media);
    }

    // The texts' line breaks as the system's programs write them; the length of all parts.
    private static long NativeEndings(List<object> parts)
    {
        long total = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i] is string text)
            {
                Heap.StepText(text.Length);
                Heap.Allocate(3 * Heap.StringBytes(text.Length));
                parts[i] = FormFieldState.LineFeeds(text).Replace("\n", System.Environment.NewLine);
                total += Encoding.UTF8.GetByteCount((string)parts[i]);
            }
            else
                total += ((DomBlob)parts[i]).Bytes.Length;
        }
        return total;
    }

    // A type with anything else than printable ASCII is none.
    private static string MediaType(string type)
    {
        Heap.StepText(type.Length);
        return type.AsSpan().ContainsAnyExceptInRange(' ', '~') ? "" : type.ToLowerInvariant();
    }

    private JsValue Slice(DomBlob blob, ReadOnlySpan<JsValue> arguments)
    {
        int length = blob.Bytes.Length;
        int start = Place(Argument(arguments, 0), 0);
        int end = Place(Argument(arguments, 1), length);
        string type = Argument(arguments, 2) is { IsUndefined: false } given ? MediaType(Text(Realm, given)) : "";
        return new DomBlob(_blobPrototype, blob.Bytes.Slice(start, Math.Max(0, end - start)), type).AsValue();

        int Place(JsValue given, int none)
        {
            if (given.IsUndefined)
                return none;
            // Rounded half to even (Web IDL's [Clamp]).
            double at = Operations.ToNumber(Realm, given);
            at = double.IsNaN(at) ? 0 : Math.Round(at);
            return (int)Math.Clamp(at < 0 ? at + length : at, 0, length);
        }
    }

    // FileReader.

    private void AddFileReader()
    {
        var readers = new JsObject(EventTargetPrototype);
        NativeFunction reader = Interface(
            "FileReader",
            readers,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            (realm, _, newTarget) => new DomFileReader(Realm.PrototypeFor(newTarget, readers)).AsValue()
        );
        foreach (JsObject target in new[] { reader, readers })
            AddConstants(target, ("EMPTY", 0), ("LOADING", 1), ("DONE", 2));
        Getter(readers, "readyState", static (_, self, _) => (int)ReaderThis(self).State);
        Getter(readers, "result", static (_, self, _) => ReaderThis(self).Result);
        Getter(readers, "error", static (_, self, _) => ReaderThis(self).Error);
        foreach (string type in new[] { "loadstart", "progress", "load", "abort", "error", "loadend" })
            AddHandler(readers, type);
        Read(
            "readAsText",
            static (realm, blob, arguments) =>
            {
                string? label = Argument(arguments, 1) is { IsUndefined: false } given ? Text(realm, given) : null;
                Charge(blob.Bytes.Length);
                return WebTextDecoder.Decode(blob.Bytes.Span, label, Encoding.UTF8);
            }
        );
        Read(
            "readAsDataURL",
            static (_, blob, _) =>
            {
                Heap.Step(1 + blob.Bytes.Length / 4096);
                // The text of the bytes, and the whole around it.
                Heap.Allocate(2 * Heap.StringBytes(blob.Type.Length + 64 + blob.Bytes.Length / 3L * 4));
                string type = blob.Type.Length == 0 ? "application/octet-stream" : blob.Type;
                return $"data:{type};base64,{Convert.ToBase64String(blob.Bytes.Span)}";
            }
        );
        Read(
            "readAsBinaryString",
            static (_, blob, _) =>
            {
                Heap.Step(1 + blob.Bytes.Length / 4096);
                Heap.Allocate(Heap.StringBytes(blob.Bytes.Length));
                return Encoding.Latin1.GetString(blob.Bytes.Span);
            }
        );
        Read("readAsArrayBuffer", static (realm, blob, _) => realm.NewBuffer(Copy(blob.Bytes.Span)).AsValue());
        Method(
            readers,
            "abort",
            0,
            static (realm, self, _) =>
            {
                DomFileReader aborted = ReaderThis(self);
                if (aborted.State == ReaderState.Loading)
                    Of(realm).AbortRead(aborted);
                return JsValue.Undefined;
            }
        );

        void Read(string name, ReadBlob read) =>
            Method(
                readers,
                name,
                1,
                (realm, self, arguments) =>
                {
                    DomFileReader asked = ReaderThis(self);
                    RequireArguments(arguments, 1, name, "FileReader");
                    if (arguments[0].ObjectOrNull is not DomBlob blob)
                        throw JsException.Type($"Failed to execute '{name}' on 'FileReader': parameter 1 is not of type 'Blob'.");
                    if (asked.State == ReaderState.Loading)
                        throw Error("InvalidStateError", name, "FileReader", "The object is already busy reading Blobs.");
                    StartRead(asked, read(realm, blob, arguments), blob.Bytes.Length);
                    return JsValue.Undefined;
                }
            );
    }

    private delegate JsValue ReadBlob(Realm realm, DomBlob blob, ReadOnlySpan<JsValue> arguments);

    private static DomFileReader ReaderThis(JsValue self) =>
        self.ObjectOrNull as DomFileReader ?? throw JsException.Type("Illegal invocation");

    // The events of a read, each a task of its own. An abort or another read leaves those of the one before unsaid.
    private void StartRead(DomFileReader reader, JsValue content, int bytes)
    {
        int read = reader.Start(content);
        Tell("loadstart", 0, () => reader.IsReading(read));
        if (bytes > 0)
            Tell("progress", bytes, () => reader.IsReading(read));
        Tell("load", bytes, () => reader.Finish(read));
        // Also when a load listener began another read, as in Chrome.
        Tell("loadend", bytes, () => reader.Finished == read);

        void Tell(string type, int loaded, Func<bool> stands)
        {
            if (Engine.StoppedBy is null)
                _events.Enqueue(new QueuedEvent(null, Progress(type, loaded, bytes), stands, reader));
        }
    }

    private void AbortRead(DomFileReader reader)
    {
        reader.Abort(
            Realm.NewDomException(
                Realm.DomExceptionPrototype,
                "AbortError",
                "An ongoing operation was aborted, typically with a call to abort()."
            )
        );
        Dispatch(Progress("abort", 0, 0), null, reader);
        Dispatch(Progress("loadend", 0, 0), null, reader);
    }

    internal DomEvent Progress(string type, long loaded, long total) =>
        Make(
            EventInterface.Progress,
            type,
            bubbles: false,
            cancelable: false,
            trusted: true,
            ("lengthComputable", total > 0),
            ("loaded", (double)loaded),
            ("total", (double)total)
        );

    // Object URLs.

    private void AddObjectUrls()
    {
        var url = (JsObject)_urlPrototype.Get("constructor").ObjectOrNull!;
        Method(
            url,
            "createObjectURL",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "createObjectURL", "URL");
                if (arguments[0].ObjectOrNull is not DomBlob blob)
                    throw JsException.Type("Failed to execute 'createObjectURL' on 'URL': Overload resolution failed.");
                DomBindings dom = Of(realm);
                if (dom._objectUrls.Count >= MaxObjectUrls)
                {
                    dom.Page.Report(
                        PageIssueKind.Limit,
                        $"The page holds {MaxObjectUrls} object URLs: it makes no more until it gives some up."
                    );
                    throw dom.Error("QuotaExceededError", "createObjectURL", "URL", "The page holds too many object URLs.");
                }
                // An opaque origin's, which a page from a file has.
                string address = $"blob:{dom.Page.Identity.Origin}/" + dom.NewUuid(++dom._objectUrlsMade);
                Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(address.Length));
                dom._objectUrls[address] = blob;
                return address;
            }
        );
        Method(
            url,
            "revokeObjectURL",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "revokeObjectURL", "URL");
                // An address with a fragment is another one here, as in Chrome.
                if (WebReference.ObjectOf(Text(realm, arguments[0]), withFragment: true) is { } address)
                    Of(realm)._objectUrls.Remove(address);
                return JsValue.Undefined;
            }
        );
    }

    // The bytes and the type an object URL stands for; null for one that was never made here or was given up.
    internal ResourceLoadResult? ObjectAt(string address) =>
        _objectUrls.TryGetValue(address, out DomBlob? blob) ? ResourceLoadResult.Loaded(blob.Bytes, blob.Type) : null;

    private void TraceFiles(HeapTracer tracer)
    {
        foreach ((string address, DomBlob blob) in _objectUrls)
        {
            tracer.Add(Heap.ObjectBytes + Heap.StringBytes(address.Length));
            tracer.Visit(blob);
        }
        Page.Images.TraceObjects(tracer);
    }

    // The whole array that holds bytes, once however many share it.
    internal static void TraceBytes(HeapTracer tracer, ReadOnlyMemory<byte> bytes)
    {
        if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> held) && held.Array is { } all && tracer.FirstVisit(all))
            tracer.Add(Heap.HeaderBytes + all.Length);
    }

    private JsObject _fileListPrototype = null!;

    // The files of an input. Nobody can choose any here, so its list is empty.
    private void AddFileList(JsObject inputs)
    {
        JsObject p = _fileListPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("FileList", p, null, null);
        Getter(p, "length", static (_, _, _) => 0);
        Method(p, "item", 1, static (_, _, _) => JsValue.Null);
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        Getter(
            inputs,
            "files",
            static (realm, self, _) =>
            {
                if (InputType(ElementThis(self)) != "file")
                    return JsValue.Null;
                var node = (DomNode)self.ObjectOrNull!;
                return (node.Files ??= new JsObject(Of(realm)._fileListPrototype)).AsValue();
            },
            static (_, _, _) => JsValue.Undefined
        );
    }
}

/// <summary>Bytes a script holds, with their media type.</summary>
internal class DomBlob(JsObject prototype, ReadOnlyMemory<byte> bytes, string type) : JsObject(prototype)
{
    public ReadOnlyMemory<byte> Bytes { get; } = bytes;

    public string Type { get; } = type;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceBytes(tracer, Bytes);
        tracer.VisitReference(Type);
    }
}

/// <summary>A blob with a name and a time, in milliseconds since 1970.</summary>
internal sealed class DomFile(JsObject prototype, ReadOnlyMemory<byte> bytes, string type, string name, double lastModified)
    : DomBlob(prototype, bytes, type)
{
    public string Name { get; } = name;

    public double LastModified { get; } = lastModified;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Name);
    }
}

internal enum ReaderState
{
    Empty,
    Loading,
    Done,
}

/// <summary>A reader of blobs: what it read is at hand from the start, and given to the script with its load event.</summary>
internal sealed class DomFileReader(JsObject prototype) : ListenerTarget(prototype)
{
    private JsValue _content = JsValue.Null;
    private int _read;

    public ReaderState State { get; private set; }

    public JsValue Result { get; private set; } = JsValue.Null;

    public JsValue Error { get; private set; } = JsValue.Null;

    public int Start(JsValue content)
    {
        (State, _content, Result, Error) = (ReaderState.Loading, content, JsValue.Null, JsValue.Null);
        return ++_read;
    }

    // The last read that came to its end.
    public int Finished { get; private set; }

    public bool IsReading(int read) => read == _read && State == ReaderState.Loading;

    public bool Finish(int read)
    {
        if (!IsReading(read))
            return false;
        (State, Result, _content, Finished) = (ReaderState.Done, _content, JsValue.Null, read);
        return true;
    }

    public void Abort(JsValue error)
    {
        (State, _content, Error) = (ReaderState.Done, JsValue.Null, error);
        _read++;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_content);
        tracer.Visit(Result);
        tracer.Visit(Error);
    }
}
