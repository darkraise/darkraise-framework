using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

internal enum StreamState
{
    Readable,
    Closed,
    Errored,
}

/// <summary>What a stream gets its chunks from: a script's object, a server's answer, bytes that are there, another stream.</summary>
internal abstract class StreamSource
{
    /// <summary>Asks for more; gives a promise to wait for before it is asked again, or null.</summary>
    public virtual JsPromise? Pull(DomStream stream) => null;

    /// <summary>Nobody reads any more; gives a promise to wait for, or null.</summary>
    public virtual JsPromise? Cancel(JsValue reason) => null;

    public virtual void Trace(HeapTracer tracer) { }
}

/// <summary>Who waits for the next chunk of a stream.</summary>
internal abstract class ReadRequest
{
    public abstract void Chunk(JsValue chunk);

    public abstract void Close();

    public abstract void Fail(JsValue error);

    public abstract void Trace(HeapTracer tracer);
}

/// <summary>A readable stream with its default controller (Streams §4).</summary>
internal sealed class DomStream : JsObject
{
    // Chunks and the sizes the strategy gave them.
    private readonly Queue<(JsValue Chunk, double Size)> _chunks = new();
    private readonly DomBindings _dom;
    private StreamSource? _source;
    private double _size;
    private bool _isStarted;
    private bool _isPulling;
    private bool _pullsAgain;

    public DomStream(DomBindings dom, JsObject prototype, double highWaterMark)
        : base(prototype)
    {
        _dom = dom;
        HighWaterMark = highWaterMark;
        Heap.Allocate(Heap.ObjectBytes);
    }

    public StreamState State { get; private set; }

    public JsValue Error { get; private set; }

    public DomStreamReader? Reader { get; set; }

    public bool IsLocked => Reader is not null;

    /// <summary>Whether something was read from it, or it was canceled.</summary>
    public bool IsDisturbed { get; private set; }

    public bool IsClosing { get; private set; }

    public double HighWaterMark { get; }

    /// <summary>The strategy's size of a chunk; null for one each.</summary>
    public JsFunction? SizeOf { get; init; }

    public double? DesiredSize =>
        State switch
        {
            StreamState.Errored => null,
            StreamState.Closed => 0,
            _ => HighWaterMark - _size,
        };

    public bool CanTake => State == StreamState.Readable && !IsClosing;

    public void Start(StreamSource source)
    {
        _source = source;
        _isStarted = true;
        PullIfNeeded();
    }

    /// <summary>Sets the source of a stream that is not started yet.</summary>
    public void Prepare(StreamSource source) => _source = source;

    public void Started()
    {
        _isStarted = true;
        PullIfNeeded();
    }

    public void Enqueue(JsValue chunk)
    {
        if (!CanTake)
            return;
        if (Reader is { Requests.Count: > 0 } reader)
            reader.Requests.Dequeue().Chunk(chunk);
        else
        {
            double size = 1;
            if (SizeOf is not null)
            {
                JsException? failure = null;
                try
                {
                    size = Operations.ToNumber(_dom.Realm, SizeOf.Call(JsValue.Undefined, [chunk]));
                    if (!(size >= 0) || double.IsInfinity(size))
                        throw JsException.Range(
                            "The return value of a queuing strategy's size function must be a finite, non-NaN, non-negative number"
                        );
                }
                catch (JsException e)
                {
                    failure = e;
                }
                if (failure is not null)
                {
                    Fail(_dom.Realm.Materialize(failure));
                    throw failure;
                }
            }
            Heap.Allocate(Heap.ValueBytes + sizeof(double));
            _chunks.Enqueue((chunk, size));
            _size += size;
        }
        PullIfNeeded();
    }

    /// <summary>No more chunks come; those that wait are still read.</summary>
    public void Close()
    {
        if (!CanTake)
            return;
        IsClosing = true;
        if (_chunks.Count == 0)
            End();
    }

    public void Fail(JsValue error)
    {
        if (State != StreamState.Readable)
            return;
        State = StreamState.Errored;
        Error = error;
        Forget();
        if (Reader is not { } reader)
            return;
        _dom.Realm.RejectPromise(reader.Closed, error);
        reader.FailAll(error);
    }

    // One stream may be made from another without end, and each asks the one before.
    public void Read(ReadRequest request)
    {
        Interpreter.EnsureStack();
        IsDisturbed = true;
        switch (State)
        {
            case StreamState.Closed:
                request.Close();
                return;
            case StreamState.Errored:
                request.Fail(Error);
                return;
        }
        if (_chunks.TryDequeue(out (JsValue Chunk, double Size) next))
        {
            _size = _chunks.Count == 0 ? 0 : Math.Max(0, _size - next.Size);
            if (IsClosing && _chunks.Count == 0)
                End();
            else
                PullIfNeeded();
            request.Chunk(next.Chunk);
            return;
        }
        Heap.Allocate(Heap.ObjectBytes);
        Reader!.Requests.Enqueue(request);
        PullIfNeeded();
    }

    public JsValue Cancel(JsValue reason)
    {
        Interpreter.EnsureStack();
        Realm realm = _dom.Realm;
        IsDisturbed = true;
        var promise = new JsPromise(realm.PromisePrototype);
        if (State == StreamState.Closed)
            realm.ResolvePromise(promise, JsValue.Undefined);
        else if (State == StreamState.Errored)
            realm.RejectPromise(promise, Error);
        else
        {
            StreamSource? source = _source;
            End();
            JsPromise? done;
            try
            {
                done = source?.Cancel(reason);
            }
            catch (JsException e)
            {
                realm.RejectPromise(promise, realm.Materialize(e));
                return promise.AsValue();
            }
            _dom.After(
                done,
                _ => realm.ResolvePromise(promise, JsValue.Undefined),
                error => realm.RejectPromise(promise, error),
                promise
            );
        }
        return promise.AsValue();
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes + (long)_chunks.Count * (Heap.ValueBytes + sizeof(double)));
        foreach ((JsValue chunk, _) in _chunks)
            tracer.Visit(chunk);
        tracer.Visit(Error);
        tracer.Visit(Reader);
        tracer.Visit(SizeOf);
        _source?.Trace(tracer);
    }

    private void End()
    {
        Interpreter.EnsureStack();
        State = StreamState.Closed;
        Forget();
        if (Reader is not { } reader)
            return;
        _dom.Realm.ResolvePromise(reader.Closed, JsValue.Undefined);
        while (reader.Requests.TryDequeue(out ReadRequest? request))
            request.Close();
    }

    private void Forget()
    {
        _chunks.Clear();
        _size = 0;
        _source = null;
    }

    private bool WantsMore => _isStarted && CanTake && (Reader is { Requests.Count: > 0 } || HighWaterMark > _size);

    private void PullIfNeeded()
    {
        if (_isPulling)
        {
            _pullsAgain |= WantsMore;
            return;
        }
        while (WantsMore && _source is { } source)
        {
            Heap.Step();
            (_isPulling, _pullsAgain) = (true, false);
            JsPromise? done;
            try
            {
                done = source.Pull(this);
            }
            catch (JsException e)
            {
                _isPulling = false;
                Fail(_dom.Realm.Materialize(e));
                return;
            }
            if (done is not null)
            {
                _dom.After(
                    done,
                    _ =>
                    {
                        _isPulling = false;
                        if (_pullsAgain)
                            PullIfNeeded();
                    },
                    Fail,
                    this
                );
                return;
            }
            _isPulling = false;
            if (!_pullsAgain)
                return;
        }
    }
}

/// <summary>A stream's reader: the reads that wait, and the promise of its end.</summary>
internal sealed class DomStreamReader(JsObject prototype, DomStream stream, JsPromise closed) : JsObject(prototype)
{
    /// <summary>The stream; null once it was released.</summary>
    public DomStream? Stream { get; set; } = stream;

    public JsPromise Closed { get; set; } = closed;

    public Queue<ReadRequest> Requests { get; } = new();

    public void FailAll(JsValue error)
    {
        while (Requests.TryDequeue(out ReadRequest? request))
            request.Fail(error);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes);
        tracer.Visit(Stream);
        tracer.Visit(Closed);
        foreach (ReadRequest request in Requests)
        {
            tracer.Add(Heap.ObjectBytes);
            request.Trace(tracer);
        }
    }
}

/// <summary>What a script's source fills its stream through.</summary>
internal sealed class DomStreamController(JsObject prototype, DomStream stream) : JsObject(prototype)
{
    public DomStream Stream { get; } = stream;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Stream);
    }
}

/// <summary>Bytes that are there, in pieces.</summary>
internal sealed class BytesSource(DomBindings dom, ReadOnlyMemory<byte> bytes) : StreamSource
{
    private const int PieceBytes = 64 * 1024;

    private int _at;

    public override JsPromise? Pull(DomStream stream)
    {
        if (_at == bytes.Length)
        {
            stream.Close();
            return null;
        }
        ReadOnlySpan<byte> piece = bytes.Span.Slice(_at, Math.Min(PieceBytes, bytes.Length - _at));
        _at += piece.Length;
        stream.Enqueue(DomBindings.NewBytes(dom.Realm, DomBindings.Copy(piece)).AsValue());
        if (_at == bytes.Length)
            stream.Close();
        return null;
    }

    public override void Trace(HeapTracer tracer) => DomBindings.TraceBytes(tracer, bytes);
}

/// <summary>A script's source object, whose start, pull and cancel are called as they were when the stream was made.</summary>
internal sealed class ScriptSource(
    DomBindings dom,
    JsValue source,
    DomStreamController controller,
    JsFunction? pull,
    JsFunction? cancel
) : StreamSource
{
    public override JsPromise? Pull(DomStream stream) =>
        pull is null ? null : dom.Realm.PromiseForAwait(pull.Call(source, [controller.AsValue()]));

    public override JsPromise? Cancel(JsValue reason) =>
        cancel is null ? null : dom.Realm.PromiseForAwait(cancel.Call(source, [reason]));

    public override void Trace(HeapTracer tracer)
    {
        tracer.Visit(source);
        tracer.Visit(controller);
        tracer.Visit(pull);
        tracer.Visit(cancel);
    }
}

/// <summary>One stream read into two (ReadableStreamDefaultTee).</summary>
internal sealed class StreamTee
{
    private readonly DomBindings _dom;
    private readonly DomStreamReader _reader;
    private readonly bool _copies;
    private readonly DomStream[] _branches = new DomStream[2];
    private readonly JsValue[] _reasons = new JsValue[2];
    private readonly bool[] _isCanceled = new bool[2];
    private readonly JsPromise _canceled;
    private bool _isReading;
    private bool _readsAgain;

    /// <summary>Splits a stream that nobody reads; with <paramref name="copies"/> the second branch has bytes of its own.</summary>
    public StreamTee(DomBindings dom, DomStream stream, bool copies)
    {
        (_dom, _copies) = (dom, copies);
        _reader = dom.ReaderOf(stream);
        _canceled = new JsPromise(dom.Realm.PromisePrototype);
        for (int i = 0; i < 2; i++)
            _branches[i] = dom.NewStream(1);
        for (int i = 0; i < 2; i++)
            _branches[i].Start(new Branch(this, i));
        dom.After(
            _reader.Closed,
            static _ => { },
            error =>
            {
                foreach (DomStream branch in _branches)
                    branch.Fail(error);
                Settle();
            },
            _reader
        );
    }

    public (DomStream First, DomStream Second) Branches => (_branches[0], _branches[1]);

    private void Settle()
    {
        if ((!_isCanceled[0] || !_isCanceled[1]) && _canceled.State == PromiseState.Pending)
            _dom.Realm.ResolvePromise(_canceled, JsValue.Undefined);
    }

    private void Pull()
    {
        if (_isReading)
        {
            _readsAgain = true;
            return;
        }
        _isReading = true;
        _reader.Stream!.Read(new Request(this));
    }

    private JsPromise Cancel(int branch, JsValue reason)
    {
        (_isCanceled[branch], _reasons[branch]) = (true, reason);
        if (_isCanceled[0] && _isCanceled[1])
            _dom.Realm.ResolvePromise(
                _canceled,
                _reader.Stream!.Cancel(new JsArray(_dom.Realm.ArrayPrototype, [_reasons[0], _reasons[1]]).AsValue())
            );
        return _canceled;
    }

    private void Trace(HeapTracer tracer)
    {
        tracer.Visit(_reader);
        tracer.Visit(_canceled);
        for (int i = 0; i < 2; i++)
        {
            tracer.Visit(_branches[i]);
            tracer.Visit(_reasons[i]);
        }
    }

    private sealed class Branch(StreamTee tee, int index) : StreamSource
    {
        public override JsPromise? Pull(DomStream stream)
        {
            tee.Pull();
            return null;
        }

        public override JsPromise? Cancel(JsValue reason) => tee.Cancel(index, reason);

        public override void Trace(HeapTracer tracer) => tee.Trace(tracer);
    }

    private sealed class Request(StreamTee tee) : ReadRequest
    {
        // In a microtask, so that a branch's error is seen before a chunk that came with it.
        public override void Chunk(JsValue chunk) =>
            tee._dom.After(
                null,
                _ =>
                {
                    tee._readsAgain = false;
                    JsValue second = chunk;
                    if (tee._copies && chunk.ObjectOrNull is JsTypedArray bytes)
                        second = DomBindings.NewBytes(tee._dom.Realm, DomBindings.Copy(bytes.Bytes)).AsValue();
                    for (int i = 0; i < 2; i++)
                        if (!tee._isCanceled[i])
                            tee._branches[i].Enqueue(i == 0 ? chunk : second);
                    tee._isReading = false;
                    if (tee._readsAgain)
                        tee.Pull();
                },
                static _ => { },
                chunk.ObjectOrNull
            );

        public override void Close()
        {
            tee._isReading = false;
            for (int i = 0; i < 2; i++)
                if (!tee._isCanceled[i])
                    tee._branches[i].Close();
            tee.Settle();
        }

        public override void Fail(JsValue error) => tee._isReading = false;

        public override void Trace(HeapTracer tracer) => tee.Trace(tracer);
    }
}

/// <summary>A step that the page takes once a promise is settled, and what it holds until then.</summary>
internal sealed class PromiseStep : JsFunction
{
    private readonly Action<JsValue> _run;
    private readonly JsObject? _held;

    public PromiseStep(Realm realm, Action<JsValue> run, JsObject? held)
        : base(realm, realm.FunctionPrototype) => (_run, _held) = (run, held);

    public override bool IsConstructor => false;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        _run(arguments.Length > 0 ? arguments[0] : JsValue.Undefined);
        return JsValue.Undefined;
    }

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        throw JsException.Type("anonymous is not a constructor");

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_held);
    }
}
