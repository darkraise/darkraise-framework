using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Events (D11): the event interfaces with their constructors, dispatchEvent, the dispatch itself (DOM §2.9: capture,
// target, bubble) and the events the page queues for its next update. One dispatch is one task: its listeners share the
// task's time, each followed by the microtask checkpoint unless a script is running around it.
internal sealed partial class DomBindings
{
    private readonly Dictionary<EventInterface, JsObject> _eventPrototypes = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<QueuedEvent> _events = new();

    // The code of the javascript: links that scripts followed, each a task.
    private readonly Queue<(string Address, HtmlElement? Link)> _linkTasks = new();
    private bool _reportingError;

    // The event whose listener runs, which window.event gives; undefined between events.
    private JsValue _currentEvent;

    // An event waiting for its task: dispatched at a node, at another target, or at the window (neither), when the page next updates, unless
    // what it tells of no longer stands by then.
    private readonly record struct QueuedEvent(
        HtmlNode? Target,
        DomEvent Event,
        Func<bool>? Stands = null,
        ListenerTarget? Other = null
    );

    private void AddEvents()
    {
        var constructors = new Dictionary<EventInterface, JsObject>(ReferenceEqualityComparer.Instance);
        foreach (EventInterface kind in EventInterface.All)
        {
            var prototype = new JsObject(kind.Parent is { } parent ? _eventPrototypes[parent] : Realm.ObjectPrototype);
            _eventPrototypes[kind] = prototype;
            constructors[kind] = Interface(
                kind.Name,
                prototype,
                kind.Parent is { } extended ? constructors[extended] : null,
                (realm, arguments, newTarget) => Of(realm).NewEvent(kind, arguments, newTarget)
            );
            for (int i = 0; i < kind.Members.Length; i++)
            {
                int at = kind.Start + i;
                Getter(prototype, kind.Members[i].Name, (_, self, _) => EventThis(self, kind).Values[at]);
            }
        }
        // Replaceable: a script that assigns to it, or declares a variable of the name, has its own value from then on.
        Getter(
            Realm.GlobalObject,
            "event",
            static (realm, _, _) => Of(realm)._currentEvent,
            static (realm, _, arguments) =>
            {
                realm.GlobalObject.DefineOwnProperty("event", PropertyDescriptor.Data(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        AddEventMembers(_eventPrototypes[EventInterface.Event]);
        Getter(
            _eventPrototypes[EventInterface.BeforeUnload],
            "returnValue",
            static (_, self, _) => EventThis(self, EventInterface.BeforeUnload).Values[EventInterface.BeforeUnload.Start],
            static (realm, self, arguments) =>
            {
                EventThis(self, EventInterface.BeforeUnload).Set("returnValue", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        AddRejections();
        foreach (JsObject target in new[] { constructors[EventInterface.Event], _eventPrototypes[EventInterface.Event] })
            AddConstants(target, ("NONE", 0), ("CAPTURING_PHASE", 1), ("AT_TARGET", 2), ("BUBBLING_PHASE", 3));
        AddMouseMembers(_eventPrototypes[EventInterface.Mouse]);
        ModifierState(_eventPrototypes[EventInterface.Keyboard], EventInterface.Keyboard);
        Getter(_eventPrototypes[EventInterface.Ui], "which", static (_, self, _) => Which(EventThis(self, EventInterface.Ui)));
        Method(
            EventTargetPrototype,
            "dispatchEvent",
            1,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                dom.ListenersOf(self, create: false);
                RequireArguments(arguments, 1, "dispatchEvent", "EventTarget");
                if (arguments[0].ObjectOrNull is not DomEvent e)
                    throw JsException.Type(
                        "Failed to execute 'dispatchEvent' on 'EventTarget': parameter 1 is not of type 'Event'."
                    );
                if (e.IsDispatched || e.IsUnnamed)
                    throw dom.Error(
                        "InvalidStateError",
                        "dispatchEvent",
                        "EventTarget",
                        e.IsUnnamed ? "The event provided is uninitialized." : "The event is already being dispatched."
                    );
                HtmlNode? node = (self.ObjectOrNull as DomNode)?.Node;
                // A script's own click activates what the user's does (DOM §2.9 step 5).
                return e.Type == "click" && e.Kind.Is(EventInterface.Mouse) && node is HtmlElement element
                    ? dom.Page.Click(element, () => dom.Dispatch(e, node))
                    : dom.Dispatch(e, node, self.ObjectOrNull as ListenerTarget);
            }
        );
    }

    private static DomEvent EventThis(JsValue self, EventInterface kind) =>
        self.ObjectOrNull is DomEvent e && e.Kind.Is(kind) ? e : throw JsException.Type("Illegal invocation");

    private JsValue NewEvent(EventInterface kind, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        if (arguments.Length == 0)
            throw JsException.Type($"Failed to construct '{kind.Name}': 1 argument required, but only 0 present.");
        var e = new DomEvent(Realm.PrototypeFor(newTarget, _eventPrototypes[kind]), kind, Text(Realm, arguments[0]))
        {
            TimeStamp = Milliseconds(Page.Now),
            Scroll = Page.Scroll,
        };
        JsValue options = Argument(arguments, 1);
        if (options.IsUndefined || options.IsNull)
            return e.AsValue();
        if (options.ObjectOrNull is not { } init)
            throw JsException.Type($"Failed to construct '{kind.Name}': The provided value is not of type '{kind.Name}Init'.");
        e.Bubbles = Operations.ToBoolean(init.Get("bubbles"));
        e.Cancelable = Operations.ToBoolean(init.Get("cancelable"));
        e.Composed = Operations.ToBoolean(init.Get("composed"));
        for (EventInterface? part = kind; part is not null; part = part.Parent)
        for (int i = 0; i < part.Members.Length; i++)
        {
            (string name, JsValue initial) = part.Members[i];
            JsValue value = init.Get(name);
            if (value.IsUndefined)
                continue;
            value = InitValue(initial, value);
            if (name == "disposition" && value.AsString() is not ("enforce" or "report"))
                throw JsException.Type(
                    $"Failed to construct '{kind.Name}': Failed to read the 'disposition' property from '{kind.Name}Init': "
                        + "The provided value is not a valid enum value of type SecurityPolicyViolationEventDisposition."
                );
            e.Values[part.Start + i] = value;
        }
        return e.AsValue();
    }

    // A member's value as its default's type.
    private JsValue InitValue(JsValue initial, JsValue value) =>
        initial.IsNumber ? Operations.ToNumber(Realm, value)
        : initial.IsBoolean ? Operations.ToBoolean(value)
        : initial.IsString ? Text(Realm, value)
        : value;

    private void AddEventMembers(JsObject p)
    {
        EventMember(p, "type", static e => e.Type);
        EventMember(p, "target", static e => e.Target);
        EventMember(p, "srcElement", static e => e.Target);
        EventMember(p, "currentTarget", static e => e.CurrentTarget);
        EventMember(p, "eventPhase", static e => e.Phase);
        EventMember(p, "bubbles", static e => e.Bubbles);
        EventMember(p, "cancelable", static e => e.Cancelable);
        EventMember(p, "composed", static e => e.Composed);
        EventMember(p, "defaultPrevented", static e => e.IsCanceled);
        EventMember(p, "isTrusted", static e => e.IsTrusted);
        EventMember(p, "timeStamp", static e => e.TimeStamp);
        Getter(
            p,
            "returnValue",
            static (_, self, _) => !EventThis(self, EventInterface.Event).IsCanceled,
            static (_, self, arguments) =>
            {
                if (!Operations.ToBoolean(Argument(arguments, 0)))
                    EventThis(self, EventInterface.Event).Cancel();
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "cancelBubble",
            static (_, self, _) => EventThis(self, EventInterface.Event).PropagationStopped,
            static (_, self, arguments) =>
            {
                if (Operations.ToBoolean(Argument(arguments, 0)))
                    EventThis(self, EventInterface.Event).PropagationStopped = true;
                return JsValue.Undefined;
            }
        );
        EventAction(p, "preventDefault", static e => e.Cancel());
        EventAction(p, "stopPropagation", static e => e.PropagationStopped = true);
        EventAction(p, "stopImmediatePropagation", static e => e.PropagationStopped = e.ListenersStopped = true);
        Method(
            p,
            "composedPath",
            0,
            static (realm, self, _) =>
            {
                DomEvent e = EventThis(self, EventInterface.Event);
                Heap.Step(e.Path.Count);
                var path = new JsArray(realm.ArrayPrototype);
                foreach (HtmlNode node in ShownPath(e))
                    path.Append(Of(realm).Wrap(node));
                if (e.CurrentTarget.ObjectOrNull is ListenerTarget)
                    path.Append(e.CurrentTarget);
                if (e.ReachesWindow)
                    path.Append(realm.GlobalThis.AsValue());
                return path.AsValue();
            }
        );
    }

    private void EventMember(JsObject p, string name, Func<DomEvent, JsValue> read) =>
        Getter(p, name, (_, self, _) => read(EventThis(self, EventInterface.Event)));

    private void EventAction(JsObject p, string name, Action<DomEvent> act) =>
        Method(
            p,
            name,
            0,
            (_, self, _) =>
            {
                act(EventThis(self, EventInterface.Event));
                return JsValue.Undefined;
            }
        );

    private void AddMouseMembers(JsObject p)
    {
        int x = EventInterface.Mouse.IndexOf("clientX");
        int y = EventInterface.Mouse.IndexOf("clientY");
        void Position(string name, Func<DomBindings, DomEvent, double> read) =>
            Getter(p, name, (realm, self, _) => read(Of(realm), EventThis(self, EventInterface.Mouse)));
        Position("x", (_, e) => e.Values[x].AsNumber());
        Position("y", (_, e) => e.Values[y].AsNumber());
        Position("pageX", (_, e) => e.Values[x].AsNumber() + e.Scroll.X);
        Position("pageY", (_, e) => e.Values[y].AsNumber() + e.Scroll.Y);
        // From the target's padding edge, of the layout as it is when read, as Chrome computes them.
        Position("offsetX", (dom, e) => e.Values[x].AsNumber() - dom.PaddingEdge(e).X);
        Position("offsetY", (dom, e) => e.Values[y].AsNumber() - dom.PaddingEdge(e).Y);
        ModifierState(p, EventInterface.Mouse);
    }

    private (float X, float Y) PaddingEdge(DomEvent e)
    {
        if ((e.Target.ObjectOrNull as DomNode)?.Node is not HtmlElement target || Page.Layout() is not { } layout)
            return default;
        return PaddingEdge(layout, target) ?? default;
    }

    internal static (float X, float Y)? PaddingEdge(Layout.DocumentLayout layout, HtmlElement target)
    {
        if (layout.BorderBox(target) is not { } box)
            return null;
        // A shape's is that of the svg it is in.
        if (layout.SvgAround(target) is { Element: { } svg } && layout.BorderBox(svg) is { } around)
            (target, box) = (svg, around);
        Layout.BoxEdges border = layout.BoxOf(target)?.Border ?? default;
        return (box.X + border.Left, box.Y + border.Top);
    }

    private void ModifierState(JsObject p, EventInterface kind) =>
        Method(
            p,
            "getModifierState",
            1,
            (realm, self, arguments) =>
            {
                DomEvent e = EventThis(self, kind);
                string member = Text(realm, Argument(arguments, 0)) switch
                {
                    "Control" => "ctrlKey",
                    "Shift" => "shiftKey",
                    "Alt" => "altKey",
                    "Meta" => "metaKey",
                    _ => "",
                };
                return member.Length > 0 && Operations.ToBoolean(e.Values[kind.IndexOf(member)]);
            }
        );

    // The legacy key code or button number, from 1.
    private static JsValue Which(DomEvent e)
    {
        if (e.Kind.Is(EventInterface.Keyboard))
            return e.Values[EventInterface.Keyboard.IndexOf("keyCode")];
        if (!e.Kind.Is(EventInterface.Mouse))
            return 0;
        bool pressed = e.Values[EventInterface.Mouse.IndexOf("buttons")].AsNumber() != 0;
        return pressed || !e.Type.EndsWith("move", StringComparison.Ordinal)
            ? e.Values[EventInterface.Mouse.IndexOf("button")].AsNumber() + 1
            : 0;
    }

    // An event of the page itself.
    internal DomEvent Make(
        EventInterface kind,
        string type,
        bool bubbles,
        bool cancelable,
        bool trusted = true,
        params ReadOnlySpan<(string Name, JsValue Value)> values
    )
    {
        var e = new DomEvent(_eventPrototypes[kind], kind, type)
        {
            Bubbles = bubbles,
            Cancelable = cancelable,
            IsTrusted = trusted,
            TimeStamp = Milliseconds(Page.Now),
            Scroll = Page.Scroll,
            Composed =
                kind.Is(EventInterface.Ui)
                || type is "input" or "command" or "copy" or "cut" or "paste" or "securitypolicyviolation",
        };
        if (kind.Is(EventInterface.Ui))
            e.Set("view", Realm.GlobalThis.AsValue());
        foreach ((string name, JsValue value) in values)
            e.Set(name, value);
        return e;
    }

    // Whether a listener or a handler on a node, one of its ancestors or, unless the event stays below it, the window
    // would hear an event: what nobody hears is not made.
    internal bool Hears(HtmlNode? target, string type)
    {
        if (Engine.StoppedBy is not null)
            return false;
        for (HtmlNode? node = target; node is not null; node = FlatTree.EventParent(node))
        {
            if (WrapperOf(node)?.Listeners?.Of(type) is not null)
                return true;
            if (node is HtmlElement element && element.HasAttribute("on" + type) && !IsWindows(element, type))
                return true;
        }
        if (target is not null && type == "load")
            return false;
        return _windowListeners.Of(type) is not null
            || BodyWindowEvents.Contains(type) && BodyOf(Document)?.HasAttribute("on" + type) == true;
    }

    // Fires an event at a node, or at the window; false when a listener canceled it.
    internal bool Fire(
        HtmlNode? target,
        EventInterface kind,
        string type,
        bool bubbles,
        bool cancelable,
        params ReadOnlySpan<(string Name, JsValue Value)> values
    ) => !Hears(target, type) || Dispatch(Make(kind, type, bubbles, cancelable, trusted: true, values), target);

    // Leaves an event for a task of its own at the page's next update.
    internal void Queue(
        HtmlNode? target,
        EventInterface kind,
        string type,
        bool bubbles = false,
        params ReadOnlySpan<(string Name, JsValue Value)> values
    )
    {
        if (Engine.StoppedBy is null)
            _events.Enqueue(new QueuedEvent(target, Make(kind, type, bubbles, cancelable: false, trusted: true, values)));
    }

    internal void QueueWhile(Func<bool>? stands, HtmlNode target, string type)
    {
        if (Engine.StoppedBy is null)
            _events.Enqueue(
                new QueuedEvent(
                    target,
                    Make(EventInterface.Event, type, bubbles: false, cancelable: false, trusted: true),
                    stands
                )
            );
    }

    internal void QueueLink(string address, HtmlElement? link)
    {
        if (Engine.StoppedBy is not null)
            return;
        Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(address.Length));
        _linkTasks.Enqueue((address, link));
    }

    // A details element opened or closed: one toggle event tells of all the changes made before it is dispatched.
    private void DetailsChanged(HtmlElement details, bool wasOpen)
    {
        bool isOpen = details.HasAttribute("open");
        if (isOpen != wasOpen)
            QueueToggle(details, wasOpen, isOpen, null);
    }

    internal static string ToggleState(bool open) => open ? "open" : "closed";

    internal void QueueToggle(HtmlElement element, bool wasOpen, bool isOpen, HtmlElement? source)
    {
        if (Engine.StoppedBy is not null)
            return;
        var node = (DomNode)Wrap(element).AsObject;
        if (node.Toggle is { } waiting)
        {
            waiting.Set("newState", ToggleState(isOpen));
            waiting.Set("source", Wrap(source));
            return;
        }
        node.Toggle = Make(
            EventInterface.Toggle,
            "toggle",
            bubbles: false,
            cancelable: false,
            trusted: true,
            ("oldState", ToggleState(wasOpen)),
            ("newState", ToggleState(isOpen)),
            ("source", Wrap(source))
        );
        _events.Enqueue(new QueuedEvent(element, node.Toggle));
    }

    // Details elements made open, by the page's markup, a parse or a copy, tell of it as those that are opened.
    internal void DetailsMade(HtmlNode root)
    {
        foreach (HtmlElement element in Elements(root))
            if (element.LocalName == "details")
                DetailsChanged(element, wasOpen: false);
    }

    // The document's scripts have run: it is told so, then its images one by one, and the window once those the scripts
    // asked for are read too.
    public void Loaded()
    {
        if (!IsRunnable)
            return;
        _times.ContentStart = Time;
        Fire(Document, EventInterface.Event, "DOMContentLoaded", bubbles: true, cancelable: false);
        _times.ContentEnd = Time;
        if (!IsRunnable)
            return;
        Page.Images.SettleNamed();
        _awaitsLoad = true;
    }

    // Dispatches an event at a node, another target or the window; false when a listener canceled it.
    internal bool Dispatch(DomEvent e, HtmlNode? target, ListenerTarget? other = null)
    {
        if (Engine.StoppedBy is not null)
            return true;
        e.IsDispatched = true;
        ScriptResult result;
        try
        {
            result = Engine.RunTask(() =>
            {
                Deliver(e, target, other);
                return JsValue.Undefined;
            });
        }
        finally
        {
            e.IsDispatched = false;
            e.PropagationStopped = e.ListenersStopped = e.InPassiveListener = false;
            e.Phase = 0;
            e.CurrentTarget = JsValue.Null;
            e.Path = [];
            e.ReachesWindow = false;
        }
        if (result.Error is { } error)
        {
            e.HasThrown = true;
            Failed(error);
        }
        return !e.IsCanceled;
    }

    private void Deliver(DomEvent e, HtmlNode? target, ListenerTarget? other)
    {
        JsValue window = Realm.GlobalThis.AsValue();
        if (other is not null)
        {
            Deliver(e, other);
            return;
        }
        // The window's load event has the document for its target and does not pass through it.
        bool isLoad = e.Type == "load";
        List<EventStep> path = target is null ? [] : PathOf(e, target);
        e.Target = target is null ? (isLoad && e.IsTrusted ? DocumentValue : window) : Wrap(target);
        if (target is not null && path.Count == 0)
            return;
        e.Path = path;
        e.ReachesWindow = target is null || path[^1].Node is HtmlDocument && !isLoad;
        // The window's handlers that the body's attributes set; its other handlers are its own.
        HtmlElement? owner = BodyWindowEvents.Contains(e.Type) ? BodyOf(Document) : null;
        if (e.ReachesWindow)
        {
            e.Phase = target is null ? 2 : 1;
            if (target is not null)
                Show(e, path[^1]);
            Invoke(e, _windowListeners, owner, window, capturing: true);
        }
        for (int i = path.Count - 1; i >= 0; i--)
        {
            e.Phase = path[i].IsAtTarget ? 2 : 1;
            Invoke(e, path[i], capturing: true);
        }
        foreach (EventStep step in path)
        {
            if (!step.IsAtTarget && !e.Bubbles)
                continue;
            e.Phase = step.IsAtTarget ? 2 : 3;
            Invoke(e, step, capturing: false);
        }
        if (target is not null)
            Show(e, path[^1]);
        if (e.ReachesWindow && (target is null || e.Bubbles))
        {
            e.Phase = target is null ? 2 : 3;
            Invoke(e, _windowListeners, owner, window, capturing: false);
        }
        // What is in a shadow tree is not left behind for those outside.
        if (path.Count > 0 && path.FindLast(static step => step.IsAtTarget) is var last)
            if (RootOf(last.Target) is HtmlShadowRoot || last.Related is { } beside && RootOf(beside) is HtmlShadowRoot)
            {
                e.Target = JsValue.Null;
                if (e.RelatedAt >= 0)
                    e.Values[e.RelatedAt] = JsValue.Null;
            }
    }

    private void Deliver(DomEvent e, ListenerTarget target)
    {
        e.Target = target.AsValue();
        var path = new List<ListenerTarget>();
        for (ListenerTarget? item = target; item is not null; item = item.EventParent)
            path.Add(item);
        for (int i = path.Count - 1; i >= 0; i--)
        {
            e.Phase = i == 0 ? 2 : 1;
            Invoke(e, path[i].Listeners, null, path[i].AsValue(), capturing: true);
        }
        for (int i = 0; i < (e.Bubbles ? path.Count : 1); i++)
        {
            e.Phase = i == 0 ? 2 : 3;
            Invoke(e, path[i].Listeners, null, path[i].AsValue(), capturing: false);
        }
    }

    // What an event at a node passes: up the tree, through the slot that shows a node and, for one that is composed, from a
    // shadow tree to its host (DOM §2.9, step 5). Empty for one that would go from an element to itself, as its tree sees it.
    private static List<EventStep> PathOf(DomEvent e, HtmlNode target)
    {
        var path = new List<EventStep>();
        bool hasShadowTrees = target.OwnerDocument is { HasShadowTrees: true };
        HtmlNode? related = e.RelatedAt >= 0 ? (e.Values[e.RelatedAt].ObjectOrNull as DomNode)?.Node : null;
        HtmlNode? shownRelated = related is null ? null : Retarget(related, target);
        if (related is not null && ReferenceEquals(shownRelated, target) && !ReferenceEquals(related, target))
            return path;
        HtmlNode shown = target;
        HtmlNode? ownRoot = hasShadowTrees ? RootOf(target) : null;
        HtmlNode? shownRoot = ownRoot;
        bool inShadowTree = ownRoot is HtmlShadowRoot;
        bool isSlotOfClosed = false;
        for (HtmlNode? node = target; node is not null; )
        {
            Heap.Step();
            Heap.Allocate(EventStepBytes);
            path.Add(new EventStep(node, shown, shownRelated, inShadowTree, isSlotOfClosed));
            isSlotOfClosed = false;
            if (!hasShadowTrees)
            {
                node = node.ParentNode;
                continue;
            }
            if (node is HtmlShadowRoot root)
            {
                if (!e.Composed && ReferenceEquals(root, ownRoot))
                    break;
                node = root.Host;
                HtmlNode around = RootOf(node);
                inShadowTree = around is HtmlShadowRoot;
                if (related is not null)
                    shownRelated = Retarget(related, node);
                if (!ReferenceEquals(root, shownRoot))
                    continue;
                if (ReferenceEquals(node, shownRelated))
                    break;
                (shown, shownRoot) = (node, around);
            }
            else if (node.ParentNode is HtmlElement { ShadowRoot: { } inner } && inner.SlotOf(node) is { } slot)
            {
                (node, inShadowTree, isSlotOfClosed) = (slot, true, !inner.IsOpen);
                if (related is not null)
                    shownRelated = Retarget(related, slot);
            }
            else
                node = node.ParentNode;
        }
        return path;
    }

    private const int EventStepBytes = 5 * 8;

    // A node as another's tree may know of it: itself, or the host of the shadow tree it is in, and so on out.
    internal static HtmlNode Retarget(HtmlNode node, HtmlNode? seenFrom)
    {
        if (node.OwnerDocument is not { HasShadowTrees: true })
            return node;
        while (RootOf(node) is HtmlShadowRoot root && !IsInOrBelow(seenFrom, root))
            node = root.Host;
        return node;
    }

    // Whether a node is in a shadow tree or in one of a host in it.
    private static bool IsInOrBelow(HtmlNode? node, HtmlShadowRoot root)
    {
        while (node is not null)
        {
            HtmlNode top = RootOf(node);
            if (ReferenceEquals(top, root))
                return true;
            node = (top as HtmlShadowRoot)?.Host;
        }
        return false;
    }

    // The nodes of an event's path that the target it is at may know of: those of closed trees it is not in are left out (DOM
    // §2.2, composedPath).
    private static List<HtmlNode> ShownPath(DomEvent e)
    {
        IReadOnlyList<EventStep> path = e.Path;
        HtmlNode? at = (e.CurrentTarget.ObjectOrNull as DomNode)?.Node;
        int current = path.Count - 1;
        int hidden = 0;
        for (int i = path.Count - 1; at is not null && i >= 0; i--)
        {
            hidden += path[i].IsClosedRoot ? 1 : 0;
            if (ReferenceEquals(path[i].Node, at))
            {
                current = i;
                break;
            }
            hidden -= path[i].IsSlotOfClosed ? 1 : 0;
        }
        if (path.Count == 0)
            return [];
        var shown = new List<HtmlNode> { path[current].Node };
        for (int i = current - 1, level = hidden, least = hidden; i >= 0; i--)
        {
            level += path[i].IsClosedRoot ? 1 : 0;
            if (level <= least)
                shown.Add(path[i].Node);
            level -= path[i].IsSlotOfClosed ? 1 : 0;
            least = Math.Min(least, level);
        }
        shown.Reverse();
        for (int i = current + 1, level = hidden, least = hidden; i < path.Count; i++)
        {
            level += path[i].IsSlotOfClosed ? 1 : 0;
            if (level <= least)
                shown.Add(path[i].Node);
            level -= path[i].IsClosedRoot ? 1 : 0;
            least = Math.Min(least, level);
        }
        return shown;
    }

    // Says of an event what the tree of a node may know.
    private void Show(DomEvent e, in EventStep step)
    {
        if (!ReferenceEquals((e.Target.ObjectOrNull as DomNode)?.Node, step.Target))
            e.Target = Wrap(step.Target);
        if (
            step.Related is { } related
            && e.RelatedAt is >= 0 and var at
            && !ReferenceEquals((e.Values[at].ObjectOrNull as DomNode)?.Node, related)
        )
            e.Values[at] = Wrap(related);
    }

    private void Invoke(DomEvent e, in EventStep step, bool capturing)
    {
        HtmlNode node = step.Node;
        var element = node as HtmlElement;
        // A body's handlers of the window's events are the window's.
        if (element is not null && (IsWindows(element, e.Type) || !element.HasAttribute("on" + e.Type)))
            element = null;
        EventListeners? listeners = WrapperOf(node)?.Listeners;
        if (listeners is null && element is not null)
            listeners = ListenersOf(Wrap(node), create: true);
        if (listeners is null)
            return;
        Show(e, step);
        Invoke(e, listeners, element, Wrap(node), capturing, step.InShadowTree);
    }

    // Calls a target's listeners of the event's type and phase, those there when it reaches the target.
    private void Invoke(
        DomEvent e,
        EventListeners listeners,
        HtmlElement? owner,
        JsValue current,
        bool capturing,
        bool isHidden = false
    )
    {
        if (e.PropagationStopped)
            return;
        // The markup's own handler takes its place among the listeners.
        if (!capturing && owner is not null)
            HandlerOf(listeners, owner, e.Type);
        if (listeners.Of(e.Type) is not { } heard)
            return;
        Heap.Allocate((long)heard.Count * IntPtr.Size);
        e.CurrentTarget = current;
        foreach (EventListener listener in heard.ToArray())
        {
            Heap.Step();
            if (listener.IsRemoved || listener.Capture != capturing)
                continue;
            if (listener.Once)
                listeners.Remove(listener);
            JsObject? callback = listener.IsHandler ? HandlerOf(listeners, owner, e.Type) : listener.Callback;
            if (callback is null)
                continue;
            e.InPassiveListener = listener.Passive;
            JsValue outer = _currentEvent;
            _currentEvent = isHidden ? JsValue.Undefined : e.AsValue();
            try
            {
                Call(callback, e, current, listener.IsHandler);
            }
            finally
            {
                _currentEvent = outer;
            }
            e.InPassiveListener = false;
            if (e.ListenersStopped)
                return;
        }
    }

    // One callback: an exception of it is reported and the others still run (Web IDL's "report" exception behaviour).
    private void Call(JsObject callback, DomEvent e, JsValue current, bool isHandler)
    {
        try
        {
            if (isHandler)
                CallHandler(callback, e, current);
            else if (callback is JsFunction function)
                function.Call(current, [e.AsValue()]);
            else if (callback.Get("handleEvent").ObjectOrNull is JsFunction method)
                method.Call(callback.AsValue(), [e.AsValue()]);
            else
                throw JsException.Type("The provided callback is not callable.");
        }
        catch (JsException exception)
        {
            e.HasThrown = true;
            Failed(Engine.ErrorOf(exception));
        }
        Checkpoint();
    }

    // A handler cancels its event by returning false; the window's error handler takes the error's parts and cancels by
    // returning true (HTML §8.1.8.1).
    private void CallHandler(JsObject callback, DomEvent e, JsValue current)
    {
        if (callback is not JsFunction function)
            return;
        if (e.Kind == EventInterface.BeforeUnload)
        {
            // Whatever it returns asks to stay, but for null.
            JsValue asked = function.Call(current, [e.AsValue()]);
            if (asked.IsUndefined || asked.IsNull)
                return;
            e.Cancel();
            if (e.Values[^1].ToString().Length == 0)
                e.Set("returnValue", Text(Realm, asked));
            return;
        }
        bool isError = e.Kind == EventInterface.Error && ReferenceEquals(current.ObjectOrNull, Realm.GlobalThis);
        JsValue result = function.Call(current, isError ? e.Values : [e.AsValue()]);
        if (isError ? result.IsBoolean && Operations.ToBoolean(result) : result.IsBoolean && !Operations.ToBoolean(result))
            e.Cancel();
    }

    // The microtask checkpoint after a callback, unless a script is still running around it.
    internal void Checkpoint()
    {
        // The error event of a job that failed comes back here, and the jobs after it wait for its end.
        if (Realm.Interpreter.IsRunning || _isInCheckpoint)
            return;
        ScriptError? late;
        _isInCheckpoint = true;
        try
        {
            late = Engine.RunMicrotasks();
        }
        finally
        {
            _isInCheckpoint = false;
        }
        if (late is not null)
            Failed(late);
    }

    private bool _isInCheckpoint;

    // An error no script caught: the window's error event first, whose cancelling keeps it out of the report.
    internal void Failed(ScriptError error)
    {
        if (error.Kind is ScriptErrorKind.Exception or ScriptErrorKind.Syntax && !_reportingError && Hears(null, "error"))
        {
            _reportingError = true;
            try
            {
                string name = error.Name.Length > 0 ? error.Name + ": " : "";
                bool isMuted = Page.IsMuted(error.Origin);
                (string file, int line, int column) = isMuted ? ("", 0, 0) : Page.PlaceOf(error);
                if (
                    !Fire(
                        null,
                        EventInterface.Error,
                        "error",
                        bubbles: false,
                        cancelable: true,
                        ("message", isMuted ? "Script error." : $"Uncaught {name}{error.Message}"),
                        ("filename", file),
                        ("lineno", line),
                        ("colno", column),
                        ("error", isMuted ? JsValue.Null : ValueOf(error))
                    )
                )
                    return;
            }
            finally
            {
                _reportingError = false;
            }
        }
        Page.Failed(error);
    }

    // A script that is not JavaScript threw nothing, and the window is told as if it had.
    private JsValue ValueOf(ScriptError error) =>
        error.Kind == ScriptErrorKind.Syntax && error.Thrown.IsUndefined
            ? Realm.CreateError(ErrorType.SyntaxError, error.Message, default).AsValue()
            : error.Thrown;

    private void TraceEvents(HeapTracer tracer)
    {
        tracer.Visit(_currentEvent);
        foreach ((HtmlNode? target, DomEvent e, _, ListenerTarget? other) in _events)
        {
            tracer.Visit(e);
            tracer.Visit(other);
            if (target is not null)
                TraceTree(tracer, target);
        }
        foreach ((string address, HtmlElement? link) in _linkTasks)
        {
            tracer.Add(Heap.ObjectBytes + Heap.StringBytes(address.Length));
            if (link is not null)
                TraceTree(tracer, link);
        }
        tracer.Add(Page.CodeAhead);
        foreach (string text in Page.InsertedTexts)
            tracer.Add(Heap.ObjectBytes + Heap.StringBytes(text.Length));
        foreach (HtmlElement waiting in Page.Images.Waiting.Concat(Page.InsertedScripts))
            TraceTree(tracer, waiting);
    }
}
