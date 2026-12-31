using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// Promises that were rejected and that no script took (HTML §8.1.4.7): the window hears of each in a task of its own, and may
// keep it out of the report.
internal sealed partial class DomBindings
{
    private const int MaxWaitingRejections = 1000;

    // Those whose event waits for its task, which each has among the request tasks. A handled one has no error.
    private readonly Queue<(JsPromise Promise, ScriptError? Error)> _rejections = new();

    private void AddRejections()
    {
        Engine.Rejected = Rejected;
        Realm.HandledLate = promise =>
        {
            promise.IsToldRejected = false;
            if (Hears(null, "rejectionhandled"))
                QueueRejection(promise, null);
        };
    }

    private void Rejected(JsPromise promise, ScriptError error)
    {
        // Of a script of another origin the page is told nothing, nor when somebody takes it later.
        if (Page.IsMuted(promise.RejectedBy))
            Page.Rejected(error);
        else if (!IsRunnable || !Hears(null, "unhandledrejection") || !QueueRejection(promise, error))
        {
            promise.IsToldRejected = true;
            Page.Rejected(error);
        }
    }

    private bool QueueRejection(JsPromise promise, ScriptError? error)
    {
        if (_rejections.Count >= MaxWaitingRejections)
            return false;
        _rejections.Enqueue((promise, error));
        _requestTasks.Enqueue(TellRejection);
        return true;
    }

    private void TellRejection()
    {
        (JsPromise promise, ScriptError? error) = _rejections.Dequeue();
        if (error is not null && promise.IsHandled)
            return;
        bool stands = Fire(
            null,
            EventInterface.Rejection,
            error is null ? "rejectionhandled" : "unhandledrejection",
            bubbles: false,
            cancelable: error is not null,
            ("promise", promise.AsValue()),
            ("reason", promise.Result)
        );
        if (error is null || promise.IsHandled)
            return;
        promise.IsToldRejected = true;
        if (stands)
            Page.Rejected(error);
    }

    private void TraceRejections(HeapTracer tracer)
    {
        foreach ((JsPromise promise, _) in _rejections)
        {
            tracer.Add(2 * Heap.ObjectBytes);
            tracer.Visit(promise);
        }
    }
}
