using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>
/// A readable stream of bytes (Streams §4.7), which also fills buffers that its reader brings. Buffers are not taken from the
/// script that hands them over: the engine has none that are detached.
/// </summary>
internal sealed class DomByteStream(DomBindings dom, JsObject prototype, double highWaterMark, int ownBufferBytes = 0)
    : DomStream(dom, prototype, highWaterMark)
{
    private readonly LinkedList<Part> _parts = new();

    // The buffers that wait to be filled, the first one first.
    private readonly LinkedList<PullInto> _waiting = new();

    private DomByobRequest? _request;

    private readonly record struct Part(JsArrayBuffer Buffer, int Offset, int Length);

    private enum FilledFor
    {
        /// <summary>A reader that brought no buffer, for which the stream made one.</summary>
        Read,
        ReadInto,

        /// <summary>A reader that has left.</summary>
        Nobody,
    }

    private sealed class PullInto(JsArrayBuffer buffer, int offset, int length, ElementKind? kind, int minimum, FilledFor of)
    {
        public JsArrayBuffer Buffer { get; set; } = buffer;

        public int Offset => offset;

        public int Length => length;

        public ElementKind? Kind => kind;

        public int ElementBytes => BytesOfOne(kind);

        /// <summary>How many bytes it has to have before its reader gets it.</summary>
        public int Minimum => minimum;

        public int Filled { get; set; }

        public FilledFor For { get; set; } = of;
    }

    /// <summary>What the source is asked to fill, as a script's source sees it.</summary>
    public DomByobRequest? Request
    {
        get
        {
            if (_request is null && _waiting.First?.Value is { } first)
                _request = new DomByobRequest(
                    Dom.ByobRequestPrototype,
                    this,
                    Dom.Realm.NewView(ElementKind.Uint8, first.Buffer, first.Offset + first.Filled, first.Length - first.Filled)
                );
            return _request;
        }
    }

    /// <summary>Takes the bytes of a view, which nobody changes any more.</summary>
    public override void Enqueue(JsValue chunk)
    {
        if (!CanTake || chunk.ObjectOrNull is not JsBufferView view)
            return;
        var part = new Part(view.Buffer, view.Offset, view.ByteLength);
        if (_waiting.First?.Value is { } first)
        {
            Invalidate();
            if (first.For == FilledFor.Nobody)
                Requeue(first);
        }
        switch (Reader)
        {
            case DomByobReader:
                Add(part);
                FillWaiting();
                break;
            case { Requests: var requests }:
                while (requests.Count > 0 && Size > 0)
                    GiveQueued(requests.Dequeue());
                if (requests.Count == 0)
                    Add(part);
                else
                {
                    if (_waiting.Count > 0)
                        _waiting.RemoveFirst();
                    requests.Dequeue().Chunk(Bytes(part));
                }
                break;
            default:
                Add(part);
                break;
        }
        PullIfNeeded();
    }

    /// <summary>The end that a source of the page's own gives: buffers that wait are given back with what they have.</summary>
    public override void Close()
    {
        if (!CanTake)
            return;
        try
        {
            RequestClose();
        }
        catch (JsException)
        {
            // Its reader has the error.
            return;
        }
        if (State == StreamState.Closed && _waiting.Count > 0)
            Respond(0);
    }

    /// <summary>The end that a script's source gives, which then answers for the buffers that wait.</summary>
    public void RequestClose()
    {
        if (!CanTake)
            return;
        IsClosing = true;
        if (Size > 0)
            return;
        if (_waiting.First?.Value is { } first && first.Filled % first.ElementBytes != 0)
        {
            JsException error = JsException.Type("Insufficient bytes to fill elements in the given buffer");
            Fail(Dom.Realm.Materialize(error));
            throw error;
        }
        End();
    }

    /// <summary>Reads into a view that the reader brought, with so many elements at least.</summary>
    public void ReadInto(JsBufferView view, int minimum, JsPromise promise)
    {
        Interpreter.EnsureStack();
        IsDisturbed = true;
        Realm realm = Dom.Realm;
        if (State == StreamState.Errored)
        {
            realm.RejectPromise(promise, Error);
            return;
        }
        ElementKind? kind = (view as JsTypedArray)?.Kind;
        var into = new PullInto(view.Buffer, view.Offset, view.ByteLength, kind, minimum * BytesOfOne(kind), FilledFor.ReadInto);
        if (_waiting.Count == 0)
        {
            if (State == StreamState.Closed)
            {
                realm.ResolvePromise(
                    promise,
                    DomBindings.ResultOf(Dom.Realm, realm.NewView(kind, into.Buffer, into.Offset, 0).AsValue(), true)
                );
                return;
            }
            if (Size > 0)
            {
                if (Fill(into))
                {
                    JsValue filled = ViewOf(into);
                    Drained();
                    realm.ResolvePromise(promise, DomBindings.ResultOf(Dom.Realm, filled, false));
                    return;
                }
                if (IsClosing)
                {
                    JsValue error = realm.Materialize(
                        JsException.Type("Insufficient bytes to fill elements in the given buffer")
                    );
                    Fail(error);
                    realm.RejectPromise(promise, error);
                    return;
                }
            }
        }
        Heap.Allocate(2 * Heap.ObjectBytes);
        _waiting.AddLast(into);
        ((DomByobReader)Reader!).Waiting.Enqueue(promise);
        PullIfNeeded();
    }

    /// <summary>A source has written so many bytes into what <see cref="Request"/> shows.</summary>
    public void Respond(int written)
    {
        PullInto first = _waiting.First!.Value;
        Invalidate();
        if (State == StreamState.Closed)
        {
            if (first.For == FilledFor.Nobody)
                _waiting.RemoveFirst();
            while (Reader is DomByobReader { Waiting.Count: > 0 } && _waiting.First is { } next)
            {
                _waiting.RemoveFirst();
                Give(next.Value);
            }
        }
        else
        {
            first.Filled += written;
            if (first.For == FilledFor.Nobody)
            {
                Requeue(first);
                FillWaiting();
            }
            else if (first.Filled >= first.Minimum)
            {
                _waiting.RemoveFirst();
                // What is no whole element any more is for the next one.
                int rest = first.Filled % first.ElementBytes;
                if (rest > 0)
                {
                    int at = first.Offset + first.Filled - rest;
                    Add(Copied(first.Buffer, at, rest));
                    first.Filled -= rest;
                }
                Give(first);
                FillWaiting();
            }
        }
        PullIfNeeded();
    }

    /// <summary>A source has written into a buffer of its own in place of the one asked for.</summary>
    public void Respond(JsBufferView view)
    {
        _waiting.First!.Value.Buffer = view.Buffer;
        Respond(view.ByteLength);
    }

    /// <summary>Why so many bytes, or this view, are no answer to <see cref="Request"/>; null when they are one.</summary>
    public JsException? Refusal(long written, JsBufferView? view)
    {
        PullInto first = _waiting.First!.Value;
        if (State == StreamState.Closed ? written != 0 : written == 0)
            return JsException.Type(
                State == StreamState.Closed
                    ? "bytesWritten must be 0 when calling respond() on a closed stream"
                    : "bytesWritten must be greater than 0 when calling respond() on a readable stream"
            );
        if (first.Filled + written > first.Length)
            return JsException.Range("bytesWritten out of range");
        if (view is not null && view.Offset != first.Offset + first.Filled)
            return JsException.Range("The region specified by view does not match byobRequest");
        return view is not null && view.Buffer.Data.Length != first.Buffer.Data.Length
            ? JsException.Range("The buffer of view has different capacity than byobRequest")
            : null;
    }

    internal void EndRead(JsPromise promise) =>
        Dom.Realm.ResolvePromise(promise, DomBindings.ResultOf(Dom.Realm, JsValue.Undefined, true));

    internal void FailRead(JsPromise promise, JsValue error) => Dom.Realm.RejectPromise(promise, error);

    public override void Released()
    {
        if (_waiting.First?.Value is not { } first)
            return;
        first.For = FilledFor.Nobody;
        _waiting.Clear();
        _waiting.AddFirst(first);
    }

    protected override void Take(ReadRequest request)
    {
        if (Size > 0)
        {
            GiveQueued(request);
            return;
        }
        if (ownBufferBytes > 0)
            _waiting.AddLast(
                new PullInto(
                    Dom.Realm.NewBuffer(ZeroBytes(ownBufferBytes)),
                    0,
                    ownBufferBytes,
                    ElementKind.Uint8,
                    1,
                    FilledFor.Read
                )
            );
        Wait(request);
    }

    protected override void Forget()
    {
        base.Forget();
        _parts.Clear();
        if (State != StreamState.Errored)
            return;
        Invalidate();
        _waiting.Clear();
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_request);
        tracer.Add((long)(_parts.Count + _waiting.Count) * Heap.ObjectBytes);
        foreach (Part part in _parts)
            tracer.Visit(part.Buffer);
        foreach (PullInto into in _waiting)
            tracer.Visit(into.Buffer);
    }

    private static int BytesOfOne(ElementKind? kind) => kind is { } known ? JsTypedArray.SizeOf(known) : 1;

    private JsValue Bytes(Part part) => Dom.Realm.NewView(ElementKind.Uint8, part.Buffer, part.Offset, part.Length).AsValue();

    private JsValue ViewOf(PullInto into) => Dom.Realm.NewView(into.Kind, into.Buffer, into.Offset, into.Filled).AsValue();

    private static byte[] ZeroBytes(int length)
    {
        Heap.Allocate(Heap.HeaderBytes + length);
        return new byte[length];
    }

    private Part Copied(JsArrayBuffer buffer, int offset, int length) =>
        new(Dom.Realm.NewBuffer(DomBindings.Copy(buffer.Data.AsSpan(offset, length))), 0, length);

    private void Add(Part part)
    {
        if (part.Length == 0)
            return;
        Heap.Allocate(Heap.ObjectBytes);
        _parts.AddLast(part);
        Size += part.Length;
    }

    private void GiveQueued(ReadRequest request)
    {
        Part part = _parts.First!.Value;
        _parts.RemoveFirst();
        Size -= part.Length;
        Drained();
        request.Chunk(Bytes(part));
    }

    // The queue has less than before.
    private void Drained()
    {
        if (Size == 0 && IsClosing)
            End();
        else
            PullIfNeeded();
    }

    // What a reader that has left began to fill is there for the next one.
    private void Requeue(PullInto into)
    {
        if (into.Filled > 0)
            Add(Copied(into.Buffer, into.Offset, into.Filled));
        _waiting.Remove(into);
    }

    private void Invalidate()
    {
        _request?.End();
        _request = null;
    }

    private void FillWaiting()
    {
        var filled = new List<PullInto>();
        while (Size > 0 && _waiting.First?.Value is { } first && Fill(first))
        {
            _waiting.RemoveFirst();
            filled.Add(first);
        }
        foreach (PullInto into in filled)
            Give(into);
    }

    private void Give(PullInto into)
    {
        bool isEnd = State == StreamState.Closed;
        JsValue view = ViewOf(into);
        if (into.For == FilledFor.ReadInto && Reader is DomByobReader { Waiting: { Count: > 0 } reads })
            Dom.Realm.ResolvePromise(reads.Dequeue(), DomBindings.ResultOf(Dom.Realm, view, isEnd));
        else if (into.For == FilledFor.Read && Reader is { Requests.Count: > 0 } reader)
        {
            ReadRequest request = reader.Requests.Dequeue();
            if (isEnd)
                request.Close();
            else
                request.Chunk(view);
        }
    }

    // Moves what waits into a buffer, whole elements once its least is reached. Whether that is so.
    private bool Fill(PullInto into)
    {
        int most = into.Filled + (int)Math.Min(Size, into.Length - into.Filled);
        int whole = most - most % into.ElementBytes;
        bool isReady = whole >= into.Minimum;
        int left = (isReady ? whole : most) - into.Filled;
        Heap.Step(1 + left / 4096);
        while (left > 0)
        {
            Part part = _parts.First!.Value;
            int taken = Math.Min(left, part.Length);
            part.Buffer.Data.AsSpan(part.Offset, taken).CopyTo(into.Buffer.Data.AsSpan(into.Offset + into.Filled));
            _parts.RemoveFirst();
            if (taken < part.Length)
                _parts.AddFirst(part with { Offset = part.Offset + taken, Length = part.Length - taken });
            into.Filled += taken;
            Size -= taken;
            left -= taken;
        }
        return isReady;
    }
}

/// <summary>A reader that brings its own buffers.</summary>
internal sealed class DomByobReader(JsObject prototype, DomByteStream stream, JsPromise closed)
    : DomStreamReader(prototype, stream, closed)
{
    public Queue<JsPromise> Waiting { get; } = new();

    public override bool IsWaiting => Waiting.Count > 0;

    public override void EndAll()
    {
        while (Waiting.TryDequeue(out JsPromise? promise))
            stream.EndRead(promise);
    }

    public override void FailAll(JsValue error)
    {
        base.FailAll(error);
        while (Waiting.TryDequeue(out JsPromise? promise))
            stream.FailRead(promise, error);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (JsPromise promise in Waiting)
            tracer.Visit(promise);
    }
}

/// <summary>What a script's source is asked to fill (<c>ReadableStreamBYOBRequest</c>).</summary>
internal sealed class DomByobRequest(JsObject prototype, DomByteStream stream, JsBufferView view) : JsObject(prototype)
{
    /// <summary>The stream; null once it was answered.</summary>
    public DomByteStream? Stream { get; private set; } = stream;

    public JsBufferView? View { get; private set; } = view;

    public void End() => (Stream, View) = (null, null);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Stream);
        tracer.Visit(View);
    }
}
