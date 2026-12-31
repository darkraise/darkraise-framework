using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// The storage event.
internal sealed partial class DomBindings
{
    private DomStorage? _localStorage;
    private DomStorage? _sessionStorage;

    private void AddStorages(JsObject prototype)
    {
        _localStorage = new DomStorage(prototype, this, isSession: false);
        _sessionStorage = new DomStorage(prototype, this, isSession: true);
        Getter(Realm.GlobalObject, "localStorage", static (realm, _, _) => Of(realm).StorageOr(false));
        Getter(Realm.GlobalObject, "sessionStorage", static (realm, _, _) => Of(realm).StorageOr(true));
    }

    private JsValue StorageOr(bool isSession)
    {
        RequireOrigin($"Failed to read the '{(isSession ? "sessionStorage" : "localStorage")}' property from 'Window': ");
        return (isSession ? _sessionStorage! : _localStorage!).AsValue();
    }

    // What a page of the web without an origin asks for is refused, as in Chrome.
    private void RequireOrigin(string failed)
    {
        if (Page.HasOpaqueOrigin)
            throw Realm.DomException(
                "SecurityError",
                failed + "The document is sandboxed and lacks the 'allow-same-origin' flag."
            );
    }

    public bool HearsStorage => Hears(null, "storage");

    // Told when it is dispatched.
    public void QueueStorageEvent(WebStorageChange change, string address, bool isSession, Action dispatched)
    {
        DomEvent told = Make(
            EventInterface.Storage,
            "storage",
            bubbles: false,
            cancelable: false,
            trusted: true,
            ("key", OrNull(change.Key)),
            ("oldValue", OrNull(change.OldValue)),
            ("newValue", OrNull(change.NewValue)),
            ("url", address),
            ("storageArea", (isSession ? _sessionStorage! : _localStorage!).AsValue())
        );
        bool Stands()
        {
            dispatched();
            return true;
        }
        _events.Enqueue(new QueuedEvent(null, told, Stands));
    }

    private static JsValue OrNull(string? text) => text is null ? JsValue.Null : text;
}
