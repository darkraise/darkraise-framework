using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// The storage event.
internal sealed partial class DomBindings
{
    private DomStorage? _localStorage;

    public bool HearsStorage => Hears(null, "storage");

    public void QueueStorageEvent(WebStorageChange change, string address) =>
        Queue(
            null,
            EventInterface.Storage,
            "storage",
            bubbles: false,
            ("key", OrNull(change.Key)),
            ("oldValue", OrNull(change.OldValue)),
            ("newValue", OrNull(change.NewValue)),
            ("url", address),
            ("storageArea", _localStorage!.AsValue())
        );

    private static JsValue OrNull(string? text) => text is null ? JsValue.Null : text;
}
