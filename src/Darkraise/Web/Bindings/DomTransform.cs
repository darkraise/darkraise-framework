using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>What a transform stream makes of its chunks: a script's object, or one of the page's own coders.</summary>
internal abstract class Transformer
{
    /// <summary>Makes what it makes of a chunk; gives a promise to wait for before the next one, or null.</summary>
    public abstract JsPromise? Transform(DomTransform stream, JsValue chunk);

    /// <summary>The last chunk was given.</summary>
    public virtual JsPromise? Flush(DomTransform stream) => null;

    /// <summary>One of the two sides ended before that.</summary>
    public virtual JsPromise? Cancel(JsValue reason) => null;

    public virtual void Trace(HeapTracer tracer) { }
}

/// <summary>A writable stream whose chunks come out of a readable one changed (Streams §6).</summary>
internal sealed class DomTransform : JsObject
{
    private readonly DomBindings _dom;
    private Transformer? _transformer;
    private JsPromise _change;
    private JsPromise? _finish;
    private bool _isHeldBack = true;

    public DomTransform(
        DomBindings dom,
        JsObject prototype,
        (double Mark, JsFunction? Size) writable,
        (double Mark, JsFunction? Size) readable
    )
        : base(prototype)
    {
        _dom = dom;
        _change = NewPromise();
        Writable = dom.NewWritable(writable.Mark, writable.Size);
        Readable = dom.NewStream(readable.Mark, readable.Size);
    }

    public DomStream Readable { get; }

    public DomWritable Writable { get; }

    /// <summary>Both sides wait for <paramref name="started"/> before the first chunk.</summary>
    public void Start(Transformer transformer, JsPromise? started)
    {
        _transformer = transformer;
        Writable.Start(new Sink(this), started);
        Readable.Prepare(new Source(this));
        _dom.After(started, _ => Readable.Started(), Readable.Fail, this);
    }

    /// <summary>Gives a chunk to the readable side.</summary>
    public void Enqueue(JsValue chunk)
    {
        if (!Readable.CanTake)
            throw JsException.Type(
                "Failed to execute 'enqueue' on 'TransformStreamDefaultController': Readable side is not in a state that permits enqueue"
            );
        try
        {
            Readable.Enqueue(chunk);
        }
        catch (JsException e)
        {
            FailWritable(_dom.Realm.Materialize(e));
            throw new JsException(Readable.Error);
        }
        if (!Readable.WantsMore && !_isHeldBack)
            HoldBack(true);
    }

    /// <summary>Both sides fail.</summary>
    public void Fail(JsValue error)
    {
        Readable.Fail(error);
        FailWritable(error);
    }

    /// <summary>The readable side ends, and nothing is written any more.</summary>
    public void Terminate()
    {
        Readable.Close();
        FailWritable(_dom.Realm.Materialize(JsException.Type("The transform stream has been terminated")));
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(2 * Heap.ObjectBytes);
        tracer.Visit(Readable);
        tracer.Visit(Writable);
        tracer.Visit(_change);
        tracer.Visit(_finish);
        _transformer?.Trace(tracer);
    }

    private Realm Realm => _dom.Realm;

    private JsPromise NewPromise() => new(_dom.Realm.PromisePrototype);

    private void FailWritable(JsValue error)
    {
        _transformer = null;
        Writable.Fail(error);
        if (_isHeldBack)
            HoldBack(false);
    }

    private void HoldBack(bool isHeldBack)
    {
        Realm.ResolvePromise(_change, JsValue.Undefined);
        _change = NewPromise();
        _isHeldBack = isHeldBack;
    }

    // Runs a step of the transformer, whose exception is a promise that fails.
    private JsPromise? Do(Func<Transformer, JsPromise?> act)
    {
        if (_transformer is not { } transformer)
            return null;
        try
        {
            return act(transformer);
        }
        catch (JsException e)
        {
            JsPromise failed = NewPromise();
            Realm.RejectPromise(failed, Realm.Materialize(e));
            return failed;
        }
    }

    // One of the two sides ends, or both: only the first asks the transformer.
    private JsPromise Finish(
        Func<Transformer, JsPromise?> act,
        Action<JsPromise> done,
        Action<JsValue> failed,
        JsValue reason = default
    )
    {
        if (_finish is { } pending)
            return pending;
        JsPromise finish = _finish = NewPromise();
        JsPromise? asked = Do(act);
        _transformer = null;
        _dom.After(
            asked,
            _ => done(finish),
            error =>
            {
                failed(error);
                Realm.RejectPromise(finish, error);
            },
            this,
            reason.Ref
        );
        return finish;
    }

    private void Settle(JsPromise finish, bool hasFailed, JsValue error)
    {
        if (hasFailed)
            Realm.RejectPromise(finish, error);
        else
            Realm.ResolvePromise(finish, JsValue.Undefined);
    }

    private sealed class Sink(DomTransform stream) : StreamSink
    {
        public override JsPromise? Write(JsValue chunk)
        {
            if (!stream._isHeldBack)
                return Transform(chunk);
            JsPromise written = stream.NewPromise();
            stream._dom.After(
                stream._change,
                _ =>
                {
                    if (stream.Writable.State == WritableState.Erroring)
                        stream.Realm.RejectPromise(written, stream.Writable.Error);
                    else if (Transform(chunk) is { } made)
                        stream.Realm.ResolvePromise(written, made.AsValue());
                    else
                        stream.Realm.ResolvePromise(written, JsValue.Undefined);
                },
                static _ => { },
                stream,
                written,
                chunk.Ref
            );
            return written;
        }

        public override JsPromise? Close() =>
            stream.Finish(
                transformer => transformer.Flush(stream),
                finish =>
                {
                    bool hasFailed = stream.Readable.State == StreamState.Errored;
                    if (!hasFailed)
                        stream.Readable.Close();
                    stream.Settle(finish, hasFailed, stream.Readable.Error);
                },
                stream.Readable.Fail
            );

        public override JsPromise? Abort(JsValue reason) =>
            stream.Finish(
                transformer => transformer.Cancel(reason),
                finish =>
                {
                    bool hasFailed = stream.Readable.State == StreamState.Errored;
                    if (!hasFailed)
                        stream.Readable.Fail(reason);
                    stream.Settle(finish, hasFailed, stream.Readable.Error);
                },
                stream.Readable.Fail,
                reason
            );

        public override void Trace(HeapTracer tracer) => tracer.Visit(stream);

        private JsPromise? Transform(JsValue chunk)
        {
            JsPromise? made = stream.Do(transformer => transformer.Transform(stream, chunk));
            if (made is null)
                return null;
            JsPromise written = stream.NewPromise();
            stream._dom.After(
                made,
                _ => stream.Realm.ResolvePromise(written, JsValue.Undefined),
                error =>
                {
                    stream.Fail(error);
                    stream.Realm.RejectPromise(written, error);
                },
                stream,
                written
            );
            return written;
        }
    }

    private sealed class Source(DomTransform stream) : StreamSource
    {
        public override JsPromise? Pull(DomStream readable)
        {
            stream.HoldBack(false);
            return stream._change;
        }

        public override JsPromise? Cancel(JsValue reason) =>
            stream.Finish(
                transformer => transformer.Cancel(reason),
                finish =>
                {
                    bool hasFailed = stream.Writable.State == WritableState.Errored;
                    if (!hasFailed)
                        stream.FailWritable(reason);
                    stream.Settle(finish, hasFailed, stream.Writable.Error);
                },
                stream.FailWritable,
                reason
            );

        public override void Trace(HeapTracer tracer) => tracer.Visit(stream);
    }
}
