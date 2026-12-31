using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

internal enum WritableState
{
    Writable,

    /// <summary>It has failed, and what is being written comes to its end first.</summary>
    Erroring,
    Errored,
    Closed,
}

/// <summary>Where a stream that is written to leads: a script's object, or the inside of a transform stream.</summary>
internal abstract class StreamSink
{
    /// <summary>Takes a chunk; gives a promise to wait for before the next one, or null.</summary>
    public virtual JsPromise? Write(JsValue chunk) => null;

    public virtual JsPromise? Close() => null;

    public virtual JsPromise? Abort(JsValue reason) => null;

    public virtual void Trace(HeapTracer tracer) { }
}

/// <summary>A writable stream with its default controller (Streams §5).</summary>
internal sealed class DomWritable : JsObject
{
    private readonly DomBindings _dom;
    private readonly double _highWaterMark;

    // The chunks with their sizes; the end is an entry of its own.
    private readonly Queue<(JsValue Chunk, double Size, bool IsEnd)> _chunks = new();
    private readonly Queue<JsPromise> _writes = new();
    private double _size;
    private StreamSink? _sink;
    private bool _isStarted;
    private JsPromise? _write;
    private JsPromise? _close;
    private JsPromise? _closing;
    private (JsPromise Promise, JsValue Reason, bool WasErroring)? _abort;

    public DomWritable(DomBindings dom, JsObject prototype, double highWaterMark, DomAbortSignal signal)
        : base(prototype)
    {
        (_dom, _highWaterMark, Signal) = (dom, highWaterMark, signal);
        Heap.Allocate(2 * Heap.ObjectBytes);
        IsHeldBack = highWaterMark <= 0;
    }

    public WritableState State { get; private set; }

    /// <summary>What it failed with.</summary>
    public JsValue Error { get; private set; }

    public DomStreamWriter? Writer { get; set; }

    public bool IsLocked => Writer is not null;

    /// <summary>The strategy's size of a chunk; null for one each.</summary>
    public JsFunction? SizeOf { get; init; }

    /// <summary>Tells the sink that the stream is aborted.</summary>
    public DomAbortSignal Signal { get; }

    /// <summary>Whether writers are to wait.</summary>
    public bool IsHeldBack { get; private set; }

    /// <summary>Whether its end was asked for.</summary>
    public bool IsEnding => _close is not null || _closing is not null;

    public double? DesiredSize =>
        State switch
        {
            WritableState.Closed => 0,
            WritableState.Writable => _highWaterMark - _size,
            _ => null,
        };

    private Realm Realm => _dom.Realm;

    /// <summary>Sets the sink, which takes chunks once <paramref name="started"/> is settled.</summary>
    public void Start(StreamSink sink, JsPromise? started)
    {
        _sink = sink;
        _dom.After(
            started,
            _ =>
            {
                _isStarted = true;
                Advance();
            },
            error =>
            {
                _isStarted = true;
                Reject(error);
            },
            this
        );
    }

    public JsPromise Abort(JsValue reason)
    {
        if (State is WritableState.Closed or WritableState.Errored)
            return Settled();
        _dom.Abort(Signal, reason);
        // Its listeners may have ended it.
        if (State is WritableState.Closed or WritableState.Errored)
            return Settled();
        if (_abort is { } pending)
            return pending.Promise;
        bool wasErroring = State == WritableState.Erroring;
        JsPromise promise = NewPromise();
        _abort = (promise, wasErroring ? JsValue.Undefined : reason, wasErroring);
        if (!wasErroring)
            StartErroring(reason);
        return promise;
    }

    /// <summary>Ends it after what waits is written; it may not be ending yet.</summary>
    public JsPromise Close()
    {
        JsPromise promise = _close = NewPromise();
        if (Writer is { } writer && IsHeldBack && State == WritableState.Writable)
            Realm.ResolvePromise(writer.Ready, JsValue.Undefined);
        _chunks.Enqueue((JsValue.Undefined, 0, true));
        Advance();
        return promise;
    }

    /// <summary>The size of a chunk; a strategy that fails ends the stream.</summary>
    public double SizeFor(JsValue chunk)
    {
        if (SizeOf is null)
            return 1;
        try
        {
            return Operations.ToNumber(Realm, SizeOf.Call(JsValue.Undefined, [chunk]));
        }
        catch (JsException e)
        {
            Fail(Realm.Materialize(e));
            return 1;
        }
    }

    /// <summary>Takes a chunk of a stream that is writable and not ending.</summary>
    public JsPromise Write(JsValue chunk, double size)
    {
        JsPromise promise = NewPromise();
        _writes.Enqueue(promise);
        if (!(size >= 0) || double.IsInfinity(size))
        {
            Fail(
                Realm.Materialize(
                    JsException.Range(
                        "The return value of a queuing strategy's size function must be a finite, non-NaN, non-negative number"
                    )
                )
            );
            return promise;
        }
        Heap.Allocate(Heap.ValueBytes + sizeof(double));
        _chunks.Enqueue((chunk, size, false));
        _size += size;
        if (!IsEnding && State == WritableState.Writable)
            HoldBack(_highWaterMark - _size <= 0);
        Advance();
        return promise;
    }

    /// <summary>It fails, unless it has already or is at its end.</summary>
    public void Fail(JsValue error)
    {
        if (State == WritableState.Writable)
            StartErroring(error);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(2 * Heap.ObjectBytes + (long)_chunks.Count * (Heap.ValueBytes + sizeof(double)));
        foreach ((JsValue chunk, _, _) in _chunks)
            tracer.Visit(chunk);
        foreach (JsPromise write in _writes)
            tracer.Visit(write);
        tracer.Visit(_write);
        tracer.Visit(_close);
        tracer.Visit(_closing);
        tracer.Visit(_abort?.Promise);
        if (_abort is { } abort)
            tracer.Visit(abort.Reason);
        tracer.Visit(Error);
        tracer.Visit(Writer);
        tracer.Visit(SizeOf);
        tracer.Visit(Signal);
        _sink?.Trace(tracer);
    }

    private JsPromise NewPromise() => new(Realm.PromisePrototype);

    private JsPromise Settled()
    {
        JsPromise promise = NewPromise();
        Realm.ResolvePromise(promise, JsValue.Undefined);
        return promise;
    }

    private void HoldBack(bool isHeldBack)
    {
        if (Writer is { } writer && isHeldBack != IsHeldBack)
        {
            if (isHeldBack)
                writer.Ready = NewPromise();
            else
                Realm.ResolvePromise(writer.Ready, JsValue.Undefined);
        }
        IsHeldBack = isHeldBack;
    }

    // Writes the next chunk, or closes the sink after the last.
    private void Advance()
    {
        Interpreter.EnsureStack();
        if (!_isStarted || _write is not null)
            return;
        if (State == WritableState.Erroring)
        {
            FinishErroring();
            return;
        }
        if (State != WritableState.Writable || _closing is not null || !_chunks.TryPeek(out var next))
            return;
        if (next.IsEnd)
        {
            _chunks.Clear();
            (_closing, _close) = (_close, null);
            Do(sink => sink.Close(), Closed, CloseFailed);
            Forget();
            return;
        }
        _write = _writes.Dequeue();
        Do(sink => sink.Write(next.Chunk), Written, WriteFailed);
    }

    private void Do(Func<StreamSink, JsPromise?> act, Action done, Action<JsValue> failed, JsPromise? held = null)
    {
        JsPromise? promise;
        try
        {
            promise = act(_sink!);
        }
        catch (JsException e)
        {
            promise = NewPromise();
            Realm.RejectPromise(promise, Realm.Materialize(e));
        }
        _dom.After(promise, _ => done(), failed, this, held);
    }

    private void Written()
    {
        Realm.ResolvePromise(_write!, JsValue.Undefined);
        _write = null;
        if (_chunks.TryDequeue(out var written))
            _size = _chunks.Count == 0 ? 0 : Math.Max(0, _size - written.Size);
        if (!IsEnding && State == WritableState.Writable)
            HoldBack(_highWaterMark - _size <= 0);
        Advance();
    }

    private void WriteFailed(JsValue error)
    {
        Realm.RejectPromise(_write!, error);
        _write = null;
        Reject(error);
    }

    private void Closed()
    {
        Realm.ResolvePromise(_closing!, JsValue.Undefined);
        _closing = null;
        if (State == WritableState.Erroring)
        {
            Error = JsValue.Undefined;
            if (_abort is { } abort)
                Realm.ResolvePromise(abort.Promise, JsValue.Undefined);
            _abort = null;
        }
        State = WritableState.Closed;
        if (Writer is { } writer)
            Realm.ResolvePromise(writer.Closed, JsValue.Undefined);
    }

    private void CloseFailed(JsValue error)
    {
        Realm.RejectPromise(_closing!, error);
        _closing = null;
        if (_abort is { } abort)
            Realm.RejectPromise(abort.Promise, error);
        _abort = null;
        Reject(error);
    }

    private void Reject(JsValue error)
    {
        if (State == WritableState.Writable)
            StartErroring(error);
        else if (State == WritableState.Erroring)
            FinishErroring();
    }

    private void StartErroring(JsValue reason)
    {
        (State, Error) = (WritableState.Erroring, reason);
        Writer?.FailReady(Realm, reason);
        if (_isStarted && _write is null && _closing is null)
            FinishErroring();
    }

    private void FinishErroring()
    {
        State = WritableState.Errored;
        _chunks.Clear();
        _size = 0;
        while (_writes.TryDequeue(out JsPromise? write))
            Realm.RejectPromise(write, Error);
        if (_abort is not { } abort)
        {
            FailClosed();
            return;
        }
        _abort = null;
        if (abort.WasErroring)
        {
            Realm.RejectPromise(abort.Promise, Error);
            FailClosed();
            return;
        }
        Do(
            sink => sink.Abort(abort.Reason),
            () =>
            {
                Realm.ResolvePromise(abort.Promise, JsValue.Undefined);
                FailClosed();
            },
            error =>
            {
                Realm.RejectPromise(abort.Promise, error);
                FailClosed();
            },
            abort.Promise
        );
        Forget();
    }

    private void FailClosed()
    {
        if (_close is { } close)
            Realm.RejectPromise(close, Error);
        _close = null;
        Writer?.FailClosed(Realm, Error);
        Forget();
    }

    // The sink is not called any more.
    private void Forget() => _sink = null;
}

/// <summary>A writable stream's writer: when it may write, and when the stream is at its end.</summary>
internal sealed class DomStreamWriter : JsObject
{
    public DomStreamWriter(JsObject prototype, DomWritable stream, Realm realm)
        : base(prototype)
    {
        Stream = stream;
        Ready = new JsPromise(realm.PromisePrototype);
        Closed = new JsPromise(realm.PromisePrototype) { IsHandled = true };
        stream.Writer = this;
        switch (stream.State)
        {
            case WritableState.Writable when !stream.IsEnding && stream.IsHeldBack:
                break;
            case WritableState.Writable:
                realm.ResolvePromise(Ready, JsValue.Undefined);
                break;
            case WritableState.Closed:
                realm.ResolvePromise(Ready, JsValue.Undefined);
                realm.ResolvePromise(Closed, JsValue.Undefined);
                break;
            default:
                FailReady(realm, stream.Error);
                if (stream.State == WritableState.Errored)
                    FailClosed(realm, stream.Error);
                break;
        }
    }

    /// <summary>The stream; null once it was released.</summary>
    public DomWritable? Stream { get; private set; }

    public JsPromise Ready { get; set; }

    public JsPromise Closed { get; private set; }

    public void FailReady(Realm realm, JsValue error) => Ready = Failed(realm, Ready, error);

    public void FailClosed(Realm realm, JsValue error) => Closed = Failed(realm, Closed, error);

    /// <summary>Writes a chunk, for a promise of its end.</summary>
    public JsPromise Write(Realm realm, JsValue chunk)
    {
        DomWritable? stream = Stream;
        double size = stream?.SizeFor(chunk) ?? 1;
        if (stream is null || Stream != stream)
            throw JsException.Type(Released("write to"));
        if (stream.State == WritableState.Errored)
            throw new JsException(stream.Error);
        if (stream.IsEnding || stream.State == WritableState.Closed)
            throw JsException.Type("Cannot write to a closing or closed writable stream");
        return stream.State == WritableState.Erroring ? throw new JsException(stream.Error) : stream.Write(chunk, size);
    }

    /// <summary>Lets go of the stream: it may have another writer.</summary>
    public void Release(Realm realm)
    {
        if (Stream is not { } stream)
            return;
        JsValue error = realm.Materialize(
            JsException.Type("This writable stream writer has been released and cannot be used to monitor the stream's state")
        );
        FailReady(realm, error);
        FailClosed(realm, error);
        stream.Writer = null;
        Stream = null;
    }

    internal static string Released(string what) =>
        $"This writable stream writer has been released and cannot be used to {what} its previous owner stream";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Stream);
        tracer.Visit(Ready);
        tracer.Visit(Closed);
    }

    // Nobody has to look at either promise.
    private static JsPromise Failed(Realm realm, JsPromise promise, JsValue error)
    {
        if (promise.State != PromiseState.Pending)
            promise = new JsPromise(realm.PromisePrototype);
        promise.IsHandled = true;
        realm.RejectPromise(promise, error);
        return promise;
    }
}
