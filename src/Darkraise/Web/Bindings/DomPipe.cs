using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>What <c>pipeTo</c> leaves as it is when one of the two streams ends (StreamPipeOptions).</summary>
internal readonly record struct PipeOptions(bool KeepsOpen, bool NeverAborts, bool NeverCancels, DomAbortSignal? Signal);

/// <summary>
/// Moves the chunks of a readable stream into a writable one until one of them ends (ReadableStreamPipeTo). Every step is taken
/// in a microtask, so that a long stream does not deepen the call.
/// </summary>
internal sealed class DomPipe : HeapItem
{
    private readonly DomBindings _dom;
    private readonly DomStreamReader _reader;
    private readonly DomStreamWriter _writer;
    private readonly DomStream _from;
    private readonly DomWritable _to;
    private readonly PipeOptions _options;
    private readonly JsPromise _promise;
    private JsPromise? _write;

    // A chunk was read and is not written yet; what waits for that.
    private bool _isMoving;
    private Action? _moved;
    private LinkedListNode<(Action Run, HeapItem Held)>? _step;
    private bool _isEnding;

    private DomPipe(DomBindings dom, DomStream from, DomWritable to, PipeOptions options, JsPromise promise)
        : base(2 * Heap.ObjectBytes)
    {
        (_dom, _from, _to, _options, _promise) = (dom, from, to, options, promise);
        _reader = dom.ReaderOf(from);
        _writer = dom.WriterOf(to);
    }

    /// <summary>Starts it; both streams are locked until the promise is settled.</summary>
    public static void Start(DomBindings dom, DomStream from, DomWritable to, PipeOptions options, JsPromise promise)
    {
        var pipe = new DomPipe(dom, from, to, options, promise);
        from.IsDisturbed = true;
        if (options.Signal is { } signal)
        {
            if (signal.IsAborted)
            {
                pipe.Aborted();
                return;
            }
            // The signal of one pipe's end may lead to the next pipe.
            pipe._step = signal.Follow(() => dom.Chain(pipe.Aborted, pipe), pipe);
        }
        if (pipe.LookForEnd())
            return;
        dom.After(pipe._reader.Closed, _ => pipe.LookForEnd(), _ => pipe.LookForEnd(), pipe);
        dom.After(pipe._writer.Closed, _ => pipe.LookForEnd(), _ => pipe.LookForEnd(), pipe);
        pipe.Next();
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(2 * Heap.ObjectBytes);
        tracer.Visit(_reader);
        tracer.Visit(_writer);
        tracer.Visit(_from);
        tracer.Visit(_to);
        tracer.Visit(_options.Signal);
        tracer.Visit(_promise);
        tracer.Visit(_write);
    }

    private Realm Realm => _dom.Realm;

    // One of the streams is at its end; the first of the standard's four conditions that holds counts.
    private bool LookForEnd()
    {
        if (_isEnding)
            return true;
        if (_from.State == StreamState.Errored)
            End(_options.NeverAborts ? null : () => _to.Abort(_from.Error), _from.Error);
        else if (_to.State is WritableState.Erroring or WritableState.Errored)
            End(_options.NeverCancels ? null : () => Cancel(_to.Error), _to.Error);
        else if (_from.State == StreamState.Closed)
            End(_options.KeepsOpen ? null : Close, null);
        else if (_to.IsEnding || _to.State == WritableState.Closed)
        {
            JsValue error = Realm.Materialize(JsException.Type("Destination stream closed"));
            End(_options.NeverCancels ? null : () => Cancel(error), error);
        }
        return _isEnding;
    }

    private void Next()
    {
        if (!LookForEnd())
            _dom.After(_writer.Ready, _ => Read(), _ => LookForEnd(), this);
    }

    private void Read()
    {
        if (!LookForEnd())
            _from.Read(new Request(this));
    }

    private JsPromise Cancel(JsValue reason) => (JsPromise)_from.Cancel(reason).AsObject;

    private JsPromise? Close() => _to.IsEnding || _to.State == WritableState.Closed ? null : _to.Close();

    private void Aborted()
    {
        _step = null;
        JsValue reason = _options.Signal!.Reason;
        End(
            () =>
            {
                JsPromise? aborted =
                    !_options.NeverAborts && _to.State is WritableState.Writable or WritableState.Erroring
                        ? _to.Abort(reason)
                        : null;
                JsPromise? canceled = !_options.NeverCancels && _from.State == StreamState.Readable ? Cancel(reason) : null;
                return Both(aborted, canceled);
            },
            reason
        );
    }

    private JsPromise? Both(JsPromise? first, JsPromise? second)
    {
        if (first is null || second is null)
            return first ?? second;
        var both = new JsPromise(Realm.PromisePrototype);
        int left = 2;
        foreach (JsPromise promise in new[] { first, second })
            _dom.After(
                promise,
                _ =>
                {
                    if (--left == 0)
                        Realm.ResolvePromise(both, JsValue.Undefined);
                },
                error =>
                {
                    if (both.State == PromiseState.Pending && left > 0)
                    {
                        left = -1;
                        Realm.RejectPromise(both, error);
                    }
                },
                both,
                this
            );
        return both;
    }

    // What was read is written first.
    private void End(Func<JsPromise?>? act, JsValue? error)
    {
        if (_isEnding)
            return;
        _isEnding = true;
        if (_to.State == WritableState.Writable && !_to.IsEnding)
            AfterWrites(Act);
        else
            Act();

        void Act()
        {
            if (act is null)
            {
                Finish(error);
                return;
            }
            JsPromise? promise = act();
            if (promise is null)
                Finish(error);
            else
                _dom.After(promise, _ => Finish(error), Finish, this, error?.Ref);
        }
    }

    private void AfterWrites(Action then)
    {
        if (_isMoving)
        {
            _moved = () => AfterWrites(then);
            return;
        }
        if (_write is not { } last)
        {
            then();
            return;
        }
        _dom.After(last, _ => Again(), _ => Again(), this);

        void Again()
        {
            if (_write == last)
                then();
            else
                AfterWrites(then);
        }
    }

    private void Finish(JsValue error) => Finish((JsValue?)error);

    private void Finish(JsValue? error)
    {
        _writer.Release(Realm);
        _dom.Release(_reader);
        if (_step is not null)
            _options.Signal!.Leave(_step);
        if (error is { } failure)
            Realm.RejectPromise(_promise, failure);
        else
            Realm.ResolvePromise(_promise, JsValue.Undefined);
    }

    private sealed class Request(DomPipe pipe) : ReadRequest
    {
        public override void Chunk(JsValue chunk)
        {
            pipe._isMoving = true;
            pipe._dom.After(
                null,
                _ =>
                {
                    pipe._isMoving = false;
                    try
                    {
                        JsPromise write = pipe._writer.Write(pipe.Realm, chunk);
                        // Its failure is the stream's, which the pipe looks at.
                        write.IsHandled = true;
                        pipe._write = write;
                    }
                    catch (JsException) { }
                    pipe._moved?.Invoke();
                    pipe.Next();
                },
                static _ => { },
                pipe,
                chunk.Ref
            );
        }

        public override void Close() => pipe.LookForEnd();

        public override void Fail(JsValue error) => pipe.LookForEnd();

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(pipe);
        }
    }
}
