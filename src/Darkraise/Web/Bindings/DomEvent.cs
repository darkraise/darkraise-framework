using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// An event interface: the members it adds to its parent's, each with the value it has when neither the page nor a
/// script's init dictionary gives one, whose type is the member's.
/// </summary>
internal sealed class EventInterface
{
    public static readonly EventInterface Event = new("Event", null);
    public static readonly EventInterface Ui = new("UIEvent", Event, ("detail", 0), ("view", JsValue.Null));

    public static readonly EventInterface Mouse = new(
        "MouseEvent",
        Ui,
        ("screenX", 0),
        ("screenY", 0),
        ("clientX", 0),
        ("clientY", 0),
        ("movementX", 0),
        ("movementY", 0),
        ("button", 0),
        ("buttons", 0),
        ("ctrlKey", false),
        ("shiftKey", false),
        ("altKey", false),
        ("metaKey", false),
        ("relatedTarget", JsValue.Null)
    );

    public static readonly EventInterface Pointer = new(
        "PointerEvent",
        Mouse,
        ("pointerId", 0),
        ("width", 1),
        ("height", 1),
        ("pressure", 0),
        ("pointerType", ""),
        ("isPrimary", false)
    );

    public static readonly EventInterface Wheel = new(
        "WheelEvent",
        Mouse,
        ("deltaX", 0),
        ("deltaY", 0),
        ("deltaZ", 0),
        ("deltaMode", 0)
    );

    public static readonly EventInterface Keyboard = new(
        "KeyboardEvent",
        Ui,
        ("key", ""),
        ("code", ""),
        ("location", 0),
        ("repeat", false),
        ("isComposing", false),
        ("keyCode", 0),
        ("charCode", 0),
        ("ctrlKey", false),
        ("shiftKey", false),
        ("altKey", false),
        ("metaKey", false)
    );

    public static readonly EventInterface Input = new(
        "InputEvent",
        Ui,
        ("data", JsValue.Null),
        ("inputType", ""),
        ("isComposing", false)
    );

    public static readonly EventInterface Focus = new("FocusEvent", Ui, ("relatedTarget", JsValue.Null));
    public static readonly EventInterface Custom = new("CustomEvent", Event, ("detail", JsValue.Null));
    public static readonly EventInterface Submit = new("SubmitEvent", Event, ("submitter", JsValue.Null));
    public static readonly EventInterface Toggle = new(
        "ToggleEvent",
        Event,
        ("oldState", ""),
        ("newState", ""),
        ("source", JsValue.Null)
    );
    public static readonly EventInterface Command = new("CommandEvent", Event, ("source", JsValue.Null), ("command", ""));

    public static readonly EventInterface Animation = new(
        "AnimationEvent",
        Event,
        ("animationName", ""),
        ("elapsedTime", 0),
        ("pseudoElement", "")
    );

    public static readonly EventInterface AnimationPlayback = new(
        "AnimationPlaybackEvent",
        Event,
        ("currentTime", JsValue.Null),
        ("timelineTime", JsValue.Null)
    );

    public static readonly EventInterface FontFaceSetLoad = new("FontFaceSetLoadEvent", Event, ("fontfaces", JsValue.Null));

    public static readonly EventInterface Transition = new(
        "TransitionEvent",
        Event,
        ("propertyName", ""),
        ("elapsedTime", 0),
        ("pseudoElement", "")
    );
    public static readonly EventInterface Progress = new(
        "ProgressEvent",
        Event,
        ("lengthComputable", false),
        ("loaded", 0),
        ("total", 0)
    );
    public static readonly EventInterface FormData = new("FormDataEvent", Event, ("formData", JsValue.Null));
    public static readonly EventInterface HashChange = new("HashChangeEvent", Event, ("oldURL", ""), ("newURL", ""));
    public static readonly EventInterface PageTransition = new("PageTransitionEvent", Event, ("persisted", false));
    public static readonly EventInterface VersionChange = new(
        "IDBVersionChangeEvent",
        Event,
        ("oldVersion", 0),
        ("newVersion", JsValue.Null)
    );

    public static readonly EventInterface Storage = new(
        "StorageEvent",
        Event,
        ("key", JsValue.Null),
        ("oldValue", JsValue.Null),
        ("newValue", JsValue.Null),
        ("url", ""),
        ("storageArea", JsValue.Null)
    );
    public static readonly EventInterface Message = new(
        "MessageEvent",
        Event,
        ("data", JsValue.Null),
        ("origin", ""),
        ("lastEventId", ""),
        ("source", JsValue.Null),
        ("ports", JsValue.Null)
    );
    public static readonly EventInterface Rejection = new(
        "PromiseRejectionEvent",
        Event,
        ("promise", JsValue.Undefined),
        ("reason", JsValue.Undefined)
    );
    public static readonly EventInterface BeforeUnload = new("BeforeUnloadEvent", Event, ("returnValue", ""));
    public static readonly EventInterface PopState = new(
        "PopStateEvent",
        Event,
        ("state", JsValue.Null),
        ("hasUAVisualTransition", false)
    );
    public static readonly EventInterface MediaChange = new("MediaQueryListEvent", Event, ("media", ""), ("matches", false));

    public static readonly EventInterface Close = new("CloseEvent", Event, ("wasClean", false), ("code", 0), ("reason", ""));

    public static readonly EventInterface Error = new(
        "ErrorEvent",
        Event,
        ("message", ""),
        ("filename", ""),
        ("lineno", 0),
        ("colno", 0),
        ("error", JsValue.Undefined)
    );

    public static readonly EventInterface SecurityPolicyViolation = new(
        "SecurityPolicyViolationEvent",
        Event,
        ("documentURI", ""),
        ("referrer", ""),
        ("blockedURI", ""),
        ("violatedDirective", ""),
        ("effectiveDirective", ""),
        ("originalPolicy", ""),
        ("sourceFile", ""),
        ("sample", ""),
        ("disposition", "enforce"),
        ("statusCode", 0),
        ("lineNumber", 0),
        ("columnNumber", 0)
    );

    // Each after its parent.
    public static readonly EventInterface[] All =
    [
        Event,
        Ui,
        Mouse,
        Pointer,
        Wheel,
        Keyboard,
        Input,
        Focus,
        Custom,
        Submit,
        Toggle,
        Command,
        Animation,
        AnimationPlayback,
        FontFaceSetLoad,
        VersionChange,
        Transition,
        Progress,
        FormData,
        HashChange,
        PageTransition,
        PopState,
        Rejection,
        BeforeUnload,
        Message,
        Storage,
        MediaChange,
        Error,
        Close,
        SecurityPolicyViolation,
    ];

    private EventInterface(string name, EventInterface? parent, params (string Name, JsValue Default)[] members)
    {
        Name = name;
        Parent = parent;
        Members = members;
        Start = parent is null ? 0 : parent.Start + parent.Members.Length;
    }

    public string Name { get; }

    public EventInterface? Parent { get; }

    public (string Name, JsValue Default)[] Members { get; }

    // Where its own members stand among an event's values, after its parents'.
    public int Start { get; }

    public bool Is(EventInterface other)
    {
        for (EventInterface? kind = this; kind is not null; kind = kind.Parent)
            if (ReferenceEquals(kind, other))
                return true;
        return false;
    }

    public int IndexOf(string member)
    {
        for (EventInterface? kind = this; kind is not null; kind = kind.Parent)
        {
            int at = Array.FindIndex(kind.Members, m => m.Name == member);
            if (at >= 0)
                return kind.Start + at;
        }
        throw new ArgumentException($"{Name} has no member {member}.", nameof(member));
    }

    public JsValue DefaultOf(string member) => Defaults()[IndexOf(member)];

    public JsValue[] Defaults()
    {
        var values = new JsValue[Start + Members.Length];
        for (EventInterface? kind = this; kind is not null; kind = kind.Parent)
        for (int i = 0; i < kind.Members.Length; i++)
            values[kind.Start + i] = kind.Members[i].Default;
        return values;
    }
}

/// <summary>
/// A node an event passes, with the target and the related element that its tree may know of: a shadow tree's own are its host's to
/// what is outside (DOM §2.9).
/// </summary>
/// <param name="Node">The node.</param>
/// <param name="Target">The target as the node's tree sees it.</param>
/// <param name="Related">The related element as the node's tree sees it.</param>
/// <param name="InShadowTree">Whether the node is in a shadow tree.</param>
/// <param name="IsSlotOfClosed">Whether it is a slot of a closed tree that shows the node before it.</param>
internal readonly record struct EventStep(
    HtmlNode Node,
    HtmlNode Target,
    HtmlNode? Related,
    bool InShadowTree,
    bool IsSlotOfClosed
)
{
    public bool IsAtTarget => ReferenceEquals(Node, Target);

    public bool IsClosedRoot => Node is HtmlShadowRoot { IsOpen: false };
}

/// <summary>An event as scripts see it, and where its dispatch stands (DOM §2.2).</summary>
internal sealed class DomEvent : JsObject
{
    public DomEvent(JsObject prototype, EventInterface kind, string type)
        : base(prototype)
    {
        Kind = kind;
        Type = type;
        Values = kind.Defaults();
        Heap.Allocate((long)Values.Length * Heap.ValueBytes);
    }

    public EventInterface Kind { get; }

    public string Type { get; private set; }

    // createEvent made it, and no init method has given it a type yet.
    public bool IsUnnamed { get; set; }

    // The values of the interface's members, its parents' first.
    public JsValue[] Values { get; }

    public bool Bubbles { get; set; }

    public bool Cancelable { get; set; }

    public bool Composed { get; set; }

    // Made by the page, not by a script.
    public bool IsTrusted { get; init; }

    // An exception came out of a listener, or a limit ended one; either was reported already.
    public bool HasThrown { get; set; }

    public double TimeStamp { get; init; }

    // The page's scroll offset when a mouse event was made, which pageX and pageY add.
    public (float X, float Y) Scroll { get; init; }

    public JsValue Target { get; set; } = JsValue.Null;

    public JsValue CurrentTarget { get; set; } = JsValue.Null;

    // 0 for none, 1 capturing, 2 at the target, 3 bubbling.
    public int Phase { get; set; }

    // The nodes it passes from the target up to the root while it is dispatched, and whether the window follows them.
    public IReadOnlyList<EventStep> Path { get; set; } = [];

    // The member that names a second element, which each tree learns of as the target: where it stands among the values, or -1.
    public int RelatedAt =>
        Kind.Is(EventInterface.Mouse) ? EventInterface.Mouse.IndexOf("relatedTarget")
        : Kind.Is(EventInterface.Focus) ? EventInterface.Focus.IndexOf("relatedTarget")
        : Kind.Is(EventInterface.Toggle) ? EventInterface.Toggle.IndexOf("source")
        : Kind.Is(EventInterface.Command) ? EventInterface.Command.IndexOf("source")
        : -1;

    public bool ReachesWindow { get; set; }

    public bool IsDispatched { get; set; }

    public bool PropagationStopped { get; set; }

    public bool ListenersStopped { get; set; }

    public bool InPassiveListener { get; set; }

    public bool IsCanceled { get; private set; }

    public void Cancel()
    {
        if (Cancelable && !InPassiveListener)
            IsCanceled = true;
    }

    // An init method was called: the event starts anew (DOM §2.2, "initialize").
    public void Renew(string type, bool bubbles, bool cancelable)
    {
        (Type, Bubbles, Cancelable) = (type, bubbles, cancelable);
        IsUnnamed = PropagationStopped = ListenersStopped = IsCanceled = false;
        Target = JsValue.Null;
    }

    public void Set(string member, JsValue value) => Values[Kind.IndexOf(member)] = value;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)Values.Length * Heap.ValueBytes);
        tracer.VisitReference(Type);
        tracer.Visit(Target);
        tracer.Visit(CurrentTarget);
        foreach (ref readonly JsValue value in Values.AsSpan())
            tracer.Visit(value);
        foreach (EventStep step in Path)
            DomBindings.TraceTree(tracer, step.Node);
    }
}
