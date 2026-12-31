using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// Promises that were rejected and that no script took (HTML §8.1.4.7): the window hears of each in a task of its own, and may
// keep it out of the report.
internal sealed partial class DomBindings
{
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

    // False when too many tasks wait. The text of the error is up to as long as the reason, and nobody else holds it.
    private bool QueueRejection(JsPromise promise, ScriptError? error)
    {
        if (!HasRoomForTask)
            return false;
        QueueTask(() => TellRejection(promise, error), promise, error?.Name, error?.Message);
        return true;
    }

    private void TellRejection(JsPromise promise, ScriptError? error)
    {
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
}
