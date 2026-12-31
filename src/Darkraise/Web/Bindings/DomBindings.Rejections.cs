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
                QueueRejection(promise, isNew: false);
        };
    }

    private void Rejected(JsPromise promise, ScriptError error)
    {
        // Of a script of another origin the page is told nothing, nor when somebody takes it later.
        if (Page.IsMuted(promise.RejectedBy))
            Page.Rejected(error);
        else if (!IsRunnable || !Hears(null, "unhandledrejection") || !QueueRejection(promise, isNew: true))
        {
            promise.IsToldRejected = true;
            Page.Rejected(error);
        }
    }

    // False when too many tasks wait. The error is described again once it is told: its text can be long, and many wait.
    private bool QueueRejection(JsPromise promise, bool isNew)
    {
        if (!HasRoomForTask)
            return false;
        QueueTask(() => TellRejection(promise, isNew), promise);
        return true;
    }

    private void TellRejection(JsPromise promise, bool isNew)
    {
        if (isNew && promise.IsHandled)
            return;
        bool stands = Fire(
            null,
            EventInterface.Rejection,
            isNew ? "unhandledrejection" : "rejectionhandled",
            bubbles: false,
            cancelable: isNew,
            ("promise", promise.AsValue()),
            ("reason", promise.Result)
        );
        if (!isNew || promise.IsHandled)
            return;
        promise.IsToldRejected = true;
        if (stands)
            Page.Rejected(ScriptEngine.ErrorOf(promise.Result, default));
    }
}
