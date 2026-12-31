using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// Notification, whose permission is denied always, and reportError.
internal sealed partial class DomBindings
{
    private static readonly string[] NoticeTexts = ["body", "tag", "icon", "lang", "badge"];

    private void AddNotices()
    {
        Method(
            Realm.GlobalObject,
            "reportError",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "reportError", "Window");
                Of(realm).Failed(ScriptEngine.ErrorOf(arguments[0], default));
                return JsValue.Undefined;
            }
        );

        var p = new JsObject(EventTargetPrototype);
        NativeFunction constructor = Interface(
            "Notification",
            p,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            (_, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, "Notification");
                var notice = new ListenerTarget(Realm.PrototypeFor(newTarget, p));
                notice.Add("title", Text(Realm, arguments[0]), PropertyFlags.Enumerable);
                JsObject? options = Options(
                    Argument(arguments, 1),
                    "Failed to construct 'Notification': The provided value is not of type 'NotificationOptions'."
                );
                foreach (string name in NoticeTexts)
                    notice.Add(
                        name,
                        options?.Get(name) is { IsUndefined: false } given ? Text(Realm, given) : "",
                        PropertyFlags.Enumerable
                    );
                notice.Add(
                    "data",
                    options?.Get("data") is { IsUndefined: false } data
                        ? Realm.FromData(Realm.ToData(data, "Failed to construct 'Notification': "))
                        : JsValue.Null,
                    PropertyFlags.Enumerable
                );
                if (HasRoomForTask)
                    QueueTask(
                        () =>
                        {
                            if (IsRunnable)
                                FireAt(notice, EventInterface.Event, "error");
                        },
                        notice
                    );
                return notice.AsValue();
            },
            length: 1
        );
        foreach (string type in new[] { "click", "show", "error", "close" })
            AddHandler(p, type);
        Method(p, "close", 0, static (_, _, _) => JsValue.Undefined);
        Getter(constructor, "permission", static (_, _, _) => "denied");
        Getter(constructor, "maxActions", static (_, _, _) => 2);
        Method(
            constructor,
            "requestPermission",
            0,
            static (realm, _, arguments) =>
            {
                DomBindings dom = Of(realm);
                if (Argument(arguments, 0).ObjectOrNull is JsFunction told && dom.HasRoomForTask)
                    dom.QueueTask(
                        () =>
                        {
                            if (dom.IsRunnable)
                                dom.Call(told, ["denied"]);
                        },
                        told
                    );
                return Settled(realm, static () => "denied");
            }
        );
    }
}
