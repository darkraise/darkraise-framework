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
                QueueRejection("rejectionhandled", promise, cancelable: false, null);
        };
    }

    private void Rejected(JsPromise promise, ScriptError error)
    {
        // Of a script of another origin, whose errors the page is not to know.
        if (!IsRunnable || !Hears(null, "unhandledrejection") || Page.IsMuted(error))
        {
            promise.IsToldRejected = true;
            Page.Rejected(error);
            return;
        }
        QueueRejection("unhandledrejection", promise, cancelable: true, error);
    }

    private void QueueRejection(string type, JsPromise promise, bool cancelable, ScriptError? error) =>
        _requestTasks.Enqueue(() =>
        {
            if (error is not null && promise.IsHandled)
                return;
            bool stands = Fire(
                null,
                EventInterface.Rejection,
                type,
                bubbles: false,
                cancelable,
                ("promise", promise.AsValue()),
                ("reason", promise.Result)
            );
            if (error is null || promise.IsHandled)
                return;
            promise.IsToldRejected = true;
            if (stands)
                Page.Rejected(error);
        });
}
