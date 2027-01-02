using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Event handlers (HTML §8.1.8): the on<event> properties of elements, the document and the window, and the on<event>
// attributes, whose text is compiled when the handler is first asked for, with the element, its form and the document
// in scope.
internal sealed partial class DomBindings
{
    // The events of the DOM surface that have a handler, and those of a form.
    private static readonly string[] HandlerEvents =
    [
        "animationcancel",
        "animationend",
        "animationiteration",
        "animationstart",
        "beforematch",
        "beforetoggle",
        "blur",
        "cancel",
        "change",
        "click",
        "close",
        "command",
        "contextmenu",
        "dblclick",
        "error",
        "focus",
        "formdata",
        "gotpointercapture",
        "input",
        "invalid",
        "keydown",
        "keyup",
        "load",
        "lostpointercapture",
        "mousedown",
        "mouseenter",
        "mouseleave",
        "mousemove",
        "mouseout",
        "mouseover",
        "mouseup",
        "pointercancel",
        "pointerdown",
        "pointerenter",
        "pointerleave",
        "pointermove",
        "pointerup",
        "reset",
        "resize",
        "scroll",
        "securitypolicyviolation",
        "select",
        "submit",
        "toggle",
        "transitioncancel",
        "transitionend",
        "transitionrun",
        "transitionstart",
        "wheel",
    ];

    // The window's own.
    private static readonly string[] WindowEvents =
    [
        "beforeunload",
        "hashchange",
        "message",
        "messageerror",
        "pagehide",
        "pageshow",
        "popstate",
        "rejectionhandled",
        "storage",
        "unhandledrejection",
        "unload",
    ];

    // The handlers of a body element that are the window's (HTML §8.1.8.2.1).
    private static readonly HashSet<string> BodyWindowEvents =
    [
        "blur",
        "error",
        "focus",
        "load",
        "resize",
        "scroll",
        .. WindowEvents,
    ];

    // focusin and focusout have an attribute, and no property, as in browsers.
    private static readonly HashSet<string> HandlerAttributes =
    [
        .. HandlerEvents.Concat(WindowEvents).Select(name => "on" + name),
        "onfocusin",
        "onfocusout",
    ];

    private static readonly string[] EventParameter = ["event"];
    private static readonly string[] ErrorParameters = ["event", "source", "lineno", "colno", "error"];

    // Whether an attribute's lowercase name is a handler the page runs.
    internal static bool IsHandler(string attribute) => HandlerAttributes.Contains(attribute);

    private void AddHandlers()
    {
        foreach (string type in HandlerEvents)
        {
            AddHandler(HtmlElementPrototype, type);
            AddHandler(DocumentPrototype, type);
            AddHandler(Realm.GlobalObject, type);
        }
        foreach (string type in WindowEvents)
            AddHandler(Realm.GlobalObject, type);
        AddHandler(DocumentPrototype, "readystatechange");
        AddHandler(_shadowRootPrototype, "slotchange");
        AddHandler(HtmlElementPrototype, "slotchange");
    }

    private void AddHandler(JsObject target, string type) =>
        Getter(
            target,
            "on" + type,
            (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                (EventListeners? listeners, HtmlElement? element) = dom.HandlerTarget(self, type, create: true);
                return dom.HandlerOf(listeners!, element, type)?.AsValue() ?? JsValue.Null;
            },
            (realm, self, arguments) =>
            {
                (EventListeners? listeners, HtmlElement? element) = Of(realm).HandlerTarget(self, type, create: true);
                // The attribute's handler takes its place first: null then empties it.
                if (listeners!.Handler(type) is null && element?.GetAttributeValue("on" + type) is { } text)
                    listeners.AddFirst(type, text, element);
                listeners.SetHandler(type, Argument(arguments, 0).ObjectOrNull, source: null, element: null);
                if (self.ObjectOrNull is MediaList list)
                    Of(realm).Watch(list);
                else if (type == "message" && self.ObjectOrNull is DomMessagePort port)
                    port.End?.Start();
                return JsValue.Undefined;
            }
        );

    // Where a target's handler of an event is kept, and the element whose attribute can set it.
    private (EventListeners? Listeners, HtmlElement? Element) HandlerTarget(JsValue self, string type, bool create)
    {
        if (self.ObjectOrNull is DomNode { Node: HtmlElement { LocalName: "body" or "frameset" } body } && IsWindows(body, type))
            return (_windowListeners, body);
        HtmlElement? element =
            (self.ObjectOrNull as DomNode)?.Node as HtmlElement
            ?? (self.ObjectOrNull is DomNode || !BodyWindowEvents.Contains(type) ? null : BodyOf(Document));
        return (ListenersOf(self, create), element);
    }

    private static bool IsWindows(HtmlElement element, string type) =>
        element.LocalName is "body" or "frameset" && BodyWindowEvents.Contains(type);

    // The handler of an event: what a script set, or the element's attribute, compiled now if it was not.
    internal JsObject? HandlerOf(EventListeners listeners, HtmlElement? element, string type)
    {
        if (listeners.Handler(type) is not { } handler)
        {
            if (
                element is null
                || !HandlerAttributes.Contains("on" + type)
                || element.GetAttributeValue("on" + type) is not { } text
            )
                return null;
            // The markup's own handler comes before the listeners scripts added.
            handler = listeners.AddFirst(type, text, element);
        }
        if (handler.Source is not { } source)
            return handler.Callback;
        // What a document without a page says of its handlers waits until the element is put into the page's.
        if (handler.Element!.OwnerDocument?.Inert is not null)
            return null;
        handler.Source = null;
        handler.Callback = Compile(source, type, handler.Element!, ReferenceEquals(listeners, _windowListeners));
        return handler.Callback;
    }

    // A change of an on<event> attribute replaces the handler; the text is compiled when it is next asked for.
    private void HandlerAttributeChanged(HtmlElement element, string attribute)
    {
        string name = attribute.ToLowerInvariant();
        if (!HandlerAttributes.Contains(name))
            return;
        string type = name[2..];
        EventListeners? listeners = HandlerTarget(Wrap(element), type, create: true).Listeners;
        string? text = element.GetAttributeValue(name);
        Page.Identity.Guard?.TakeHandler(element, name, text);
        listeners!.SetHandler(type, null, text, element);
    }

    private JsFunction? Compile(string source, string type, HtmlElement element, bool isWindow)
    {
        if (Page.Identity.Guard?.AllowsHandler(element, "on" + type, source) == false)
            return null;
        // What parsing and compiling the text makes, about, and the time they take.
        Heap.Allocate(64L * source.Length);
        Heap.Step(source.Length / 16);
        var scope = new List<JsObject> { Wrap(element).AsObject };
        if (FormOf(element) is { } form)
            scope.Add(Wrap(form).AsObject);
        scope.Add(DocumentValue.AsObject);
        (JsFunction? function, ScriptError? error) = Engine.CompileHandler(
            source,
            "on" + type,
            isWindow && type == "error" ? ErrorParameters : EventParameter,
            [.. scope],
            Page.OriginOf(element)
        );
        if (error is not null)
            Failed(error);
        return function;
    }
}
