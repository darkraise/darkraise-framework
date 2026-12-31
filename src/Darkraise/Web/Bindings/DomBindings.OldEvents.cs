using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// document.createEvent and the init methods of events (DOM §4.5 and §2.2, UI Events §8), which older scripts make events with.
internal sealed partial class DomBindings
{
    private static readonly Dictionary<string, EventInterface> OldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CustomEvent"] = EventInterface.Custom,
        ["Event"] = EventInterface.Event,
        ["Events"] = EventInterface.Event,
        ["HTMLEvents"] = EventInterface.Event,
        ["SVGEvents"] = EventInterface.Event,
        ["KeyboardEvent"] = EventInterface.Keyboard,
        ["MessageEvent"] = EventInterface.Message,
        ["MouseEvent"] = EventInterface.Mouse,
        ["MouseEvents"] = EventInterface.Mouse,
        ["UIEvent"] = EventInterface.Ui,
        ["UIEvents"] = EventInterface.Ui,
    };

    private void AddOldEvents()
    {
        Method(
            DocumentPrototype,
            "createEvent",
            1,
            static (realm, self, arguments) =>
            {
                DocumentThis(self);
                RequireArguments(arguments, 1, "createEvent", "Document");
                string name = Text(realm, arguments[0]);
                DomBindings dom = Of(realm);
                if (!OldNames.TryGetValue(name, out EventInterface? kind))
                    throw dom.Error(
                        "NotSupportedError",
                        "createEvent",
                        "Document",
                        $"The provided event type ('{Operations.Shortened(name)}') is invalid."
                    );
                return new DomEvent(dom._eventPrototypes[kind], kind, "")
                {
                    TimeStamp = dom.Time,
                    Scroll = dom.Page.Scroll,
                    IsUnnamed = true,
                }.AsValue();
            }
        );
        AddInit(EventInterface.Event, "initEvent");
        AddInit(EventInterface.Custom, "initCustomEvent", "detail");
        AddInit(EventInterface.Ui, "initUIEvent", "view", "detail");
        AddInit(
            EventInterface.Mouse,
            "initMouseEvent",
            "view",
            "detail",
            "screenX",
            "screenY",
            "clientX",
            "clientY",
            "ctrlKey",
            "altKey",
            "shiftKey",
            "metaKey",
            "button",
            "relatedTarget"
        );
    }

    // After the type and whether it bubbles and can be canceled, a method takes the members in this order.
    private void AddInit(EventInterface kind, string method, params string[] members) =>
        Method(
            _eventPrototypes[kind],
            method,
            1,
            (realm, self, arguments) =>
            {
                DomEvent e = EventThis(self, kind);
                RequireArguments(arguments, 1, method, kind.Name);
                string type = Text(realm, arguments[0]);
                bool bubbles = Operations.ToBoolean(Argument(arguments, 1));
                bool cancelable = Operations.ToBoolean(Argument(arguments, 2));
                JsValue[] values = kind.Defaults();
                for (int i = 0; i < members.Length; i++)
                {
                    JsValue initial = kind.DefaultOf(members[i]);
                    JsValue given = Argument(arguments, 3 + i);
                    values[i] = given.IsUndefined ? initial : InitValue(initial, given);
                }
                if (e.IsDispatched)
                    return JsValue.Undefined;
                e.Renew(type, bubbles, cancelable);
                for (int i = 0; i < members.Length; i++)
                    e.Set(members[i], values[i]);
                return JsValue.Undefined;
            }
        );
}
