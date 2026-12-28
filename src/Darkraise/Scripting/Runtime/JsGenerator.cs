namespace Darkraise.Scripting.Runtime;

/// <summary>How a suspended generator is resumed: by <c>next</c>, <c>throw</c> or <c>return</c>.</summary>
internal enum ResumeMode
{
    Next,
    Throw,
    Return,
}

/// <summary>What the frame that resumed a generator does with the value it yields or ends with.</summary>
internal enum Delivery
{
    // A result object on the caller's stack: a call of next, throw or return.
    Result,

    // The value for the loop that steps it, or the loop's exit.
    Step,

    // The value for the yield* that delegates to it.
    Delegate,

    // Nothing: it was closed. Quietly, an exception it ends with is dropped too.
    Discard,
    DiscardQuietly,
}

/// <summary>The object a generator function's call returns: its frame, which waits here between two steps.</summary>
internal sealed class JsGenerator : JsIterator
{
    private const int ExtraBytes = 24;

    public JsGenerator(JsObject prototype, Frame frame)
        : base(prototype)
    {
        Heap.Allocate(ExtraBytes);
        Frame = frame;
    }

    public override string Class => "Generator";

    // Null once the generator is done.
    public Frame? Frame { get; private set; }

    public bool Started { get; set; }

    // Its frame is on the interpreter's stack, which the heap walk follows itself.
    public bool IsExecuting { get; set; }

    // How it was resumed last, and what its caller awaits.
    public ResumeMode Mode { get; set; }

    public Delivery Delivery { get; set; }

    // Whether the value it yielded last is its delegate's result object, handed on unread.
    public bool YieldedResult { get; set; }

    public void Complete()
    {
        Frame = null;
        IsExecuting = false;
    }

    // The step of a built-in, which the interpreter runs in a nested loop; its own loops push the frame instead.
    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = realm.Interpreter.RunGenerator(this, ResumeMode.Next, JsValue.Undefined, out bool done);
        if (!done && !YieldedResult)
            return true;
        if (!done)
        {
            JsObject result = value.AsObject;
            if (!Operations.ToBoolean(result.Get("done")))
            {
                value = result.Get("value");
                return true;
            }
        }
        value = JsValue.Undefined;
        return false;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(ExtraBytes);
        if (!IsExecuting)
            Frame?.Trace(tracer);
    }
}

internal enum AsyncGeneratorState
{
    // Waiting for a request, before its body or at a yield.
    Suspended,

    // Its body runs or awaits, or the requests past its end are being answered: a new one waits its turn.
    Busy,
    Completed,
}

/// <summary>
/// An async generator: its frame and the calls of <c>next</c>, <c>throw</c> and <c>return</c> it has not answered yet, each
/// with the promise it gave.
/// </summary>
internal sealed class JsAsyncGenerator : JsObject
{
    private const int ExtraBytes = 64;
    private const int RequestBytes = 48;

    private readonly Queue<Request> _requests = new();

    public JsAsyncGenerator(JsObject prototype, Frame frame)
        : base(prototype)
    {
        Heap.Allocate(ExtraBytes);
        Frame = frame;
    }

    public readonly record struct Request(ResumeMode Mode, JsValue Value, JsPromise Promise);

    public override string Class => "AsyncGenerator";

    // Null once its body ended.
    public Frame? Frame { get; private set; }

    public bool Started { get; set; }

    // Its frame is on the interpreter's stack, which the heap walk follows itself.
    public bool IsExecuting { get; set; }

    public AsyncGeneratorState State { get; set; }

    // What the frame that resumed it gets when it next waits: the promise of its call.
    public JsValue Reply { get; set; }

    public int RequestCount => _requests.Count;

    public Request NextRequest => _requests.Peek();

    public void Enqueue(ResumeMode mode, JsValue value, JsPromise promise)
    {
        Heap.Allocate(RequestBytes);
        _requests.Enqueue(new Request(mode, value, promise));
    }

    public Request Dequeue() => _requests.Dequeue();

    // Its body is over, or will never run.
    public void End()
    {
        Frame = null;
        IsExecuting = false;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(ExtraBytes + (long)_requests.Capacity * RequestBytes);
        tracer.Visit(Reply);
        foreach (Request request in _requests)
        {
            tracer.Visit(request.Value);
            tracer.Visit(request.Promise);
        }
        if (!IsExecuting)
            Frame?.Trace(tracer);
    }
}
