using System.Buffers;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// WebSocket, EventSource and Worker of a page with a network. None of them is opened here: each fails as one whose server is
// not there, so that a script goes on as it does then.
internal sealed partial class DomBindings
{
    private const string NoSockets = "WebSocket connections are not made here.";
    private const string NoEventStreams = "event streams are not read here.";
    private const string NoWorkers = "workers are not run here.";

    private static readonly SearchValues<char> NotInProtocols = SearchValues.Create("()<>@,;:\\\"/[]?={} \t");

    private void AddConnections()
    {
        AddWebSocket();
        AddEventSource();
        AddWorker();
    }

    private JsObject ConnectionPrototype(string name, NativeConstruct construct, params (string, int)[] states)
    {
        var p = new JsObject(EventTargetPrototype);
        NativeFunction constructor = Interface(
            name,
            p,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            (realm, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, name);
                return construct(realm, arguments, newTarget);
            },
            length: 1
        );
        foreach (JsObject holder in new[] { constructor, p })
            AddConstants(holder, states);
        AddHandler(p, "error");
        return p;
    }

    // Tells of the failure in a task of its own.
    private void Fail(DomConnection connection, WebAddress address, string reason, Action told)
    {
        Page.Report(PageIssueKind.Network, ScriptRequests.Refusal(address, reason));
        if (HasRoomForTask)
            QueueTask(
                () =>
                {
                    if (IsRunnable)
                        told();
                },
                connection
            );
    }

    private void FireAt(ListenerTarget target, EventInterface kind, string type, params ReadOnlySpan<(string, JsValue)> values) =>
        Dispatch(Make(kind, type, bubbles: false, cancelable: false, trusted: true, values), null, target);

    private void AddWebSocket()
    {
        JsObject p = null!;
        p = ConnectionPrototype(
            "WebSocket",
            (_, arguments, newTarget) => NewSocket(Realm.PrototypeFor(newTarget, p), arguments).AsValue(),
            ("CONNECTING", 0),
            ("OPEN", 1),
            ("CLOSING", 2),
            ("CLOSED", 3)
        );
        foreach (string type in new[] { "open", "message", "close" })
            AddHandler(p, type);
        Getter(p, "url", static (_, self, _) => Receiver<DomSocket>(self).Address);
        Getter(p, "readyState", static (_, self, _) => Receiver<DomSocket>(self).State);
        Getter(p, "bufferedAmount", static (_, self, _) => Receiver<DomSocket>(self).Unsent);
        Getter(p, "extensions", static (_, self, _) => Receiver<DomSocket>(self) is null ? JsValue.Undefined : "");
        Getter(p, "protocol", static (_, self, _) => Receiver<DomSocket>(self) is null ? JsValue.Undefined : "");
        Getter(
            p,
            "binaryType",
            static (_, self, _) => Receiver<DomSocket>(self).BinaryType,
            static (realm, self, arguments) =>
            {
                DomSocket socket = Receiver<DomSocket>(self);
                if (Text(realm, Argument(arguments, 0)) is ("blob" or "arraybuffer") and var type)
                    socket.BinaryType = type;
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "send",
            1,
            static (realm, self, arguments) =>
            {
                DomSocket socket = Receiver<DomSocket>(self);
                RequireArguments(arguments, 1, "send", "WebSocket");
                if (socket.State == 0)
                    throw Of(realm).Error("InvalidStateError", "send", "WebSocket", "Still in CONNECTING state.");
                socket.Unsent +=
                    Realm.TryGetBytes(arguments[0], out ReadOnlySpan<byte> bytes) ? bytes.Length
                    : arguments[0].ObjectOrNull is DomBlob blob ? blob.Bytes.Length
                    : Utf8(WellFormed(realm, arguments[0])).Length;
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "close",
            0,
            static (realm, self, arguments) =>
            {
                DomSocket socket = Receiver<DomSocket>(self);
                if (Argument(arguments, 0) is { IsUndefined: false } given)
                {
                    double number = Operations.ToNumber(realm, given);
                    int code = double.IsNaN(number) ? 0 : (int)Math.Clamp(number, 0, 0xFFFF);
                    if (code != 1000 && code is < 3000 or > 4999)
                        throw Of(realm)
                            .Error(
                                "InvalidAccessError",
                                "close",
                                "WebSocket",
                                $"The close code must be either 1000, or between 3000 and 4999. {code} is neither."
                            );
                }
                if (Argument(arguments, 1) is { IsUndefined: false } reason && Utf8(WellFormed(realm, reason)).Length > 123)
                    throw Of(realm)
                        .Error("SyntaxError", "close", "WebSocket", "The close reason must not be greater than 123 UTF-8 bytes.");
                if (socket.State == 0)
                    socket.State = 2;
                return JsValue.Undefined;
            }
        );
    }

    private DomSocket NewSocket(JsObject prototype, ReadOnlySpan<JsValue> arguments)
    {
        string href = WellFormed(Realm, arguments[0]);
        if (WebAddress.Parse(href, Page.Identity.BaseAddress) is not { } address)
            throw Refused("SyntaxError", $"The URL '{RuntimeIssues.Cut(href)}' is invalid.");
        string text = address.ToString();
        string? scheme = address.Scheme switch
        {
            "ws" or "http" => "ws",
            "wss" or "https" => "wss",
            _ => null,
        };
        if (scheme is null)
            throw Refused(
                "SyntaxError",
                $"The URL's scheme must be either 'http', 'https', 'ws', or 'wss'. '{RuntimeIssues.Cut(address.Scheme)}' is not allowed."
            );
        if (address.Fragment is { } fragment)
            throw Refused(
                "SyntaxError",
                $"The URL contains a fragment identifier ('{RuntimeIssues.Cut(fragment)}'). Fragment identifiers are not allowed in WebSocket URLs."
            );
        var protocols = new HashSet<string>(StringComparer.Ordinal);
        JsValue given = Argument(arguments, 1);
        if (given.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction iterate)
            IteratorRecord.From(Realm, given, iterate).ForEach(value => Take(Text(Realm, value)));
        else if (!given.IsUndefined)
            Take(Text(Realm, given));
        if (scheme == "ws" && Page.Identity.Origin.ToString().StartsWith("https:", StringComparison.Ordinal))
            throw Refused(
                "SecurityError",
                "An insecure WebSocket connection may not be initiated from a page loaded over HTTPS."
            );

        var socket = new DomSocket(prototype, scheme + text[address.Scheme.Length..]);
        Fail(
            socket,
            address,
            NoSockets,
            () =>
            {
                socket.State = 3;
                FireAt(socket, EventInterface.Event, "error");
                if (IsRunnable)
                    FireAt(socket, EventInterface.Close, "close", ("code", 1006));
            }
        );
        return socket;

        void Take(string protocol)
        {
            Heap.Step();
            Heap.Allocate(Heap.StringBytes(protocol.Length) + IntPtr.Size);
            if (
                protocol.Length == 0
                || protocol.AsSpan().IndexOfAny(NotInProtocols) >= 0
                || protocol.Any(c => c is < '!' or > '~')
            )
                throw Refused("SyntaxError", $"The subprotocol '{RuntimeIssues.Cut(protocol)}' is invalid.");
            if (!protocols.Add(protocol))
                throw Refused("SyntaxError", $"The subprotocol '{RuntimeIssues.Cut(protocol)}' is duplicated.");
        }

        JsException Refused(string name, string message) =>
            Realm.DomException(name, "Failed to construct 'WebSocket': " + message);
    }

    private void AddEventSource()
    {
        JsObject p = null!;
        p = ConnectionPrototype(
            "EventSource",
            (_, arguments, newTarget) =>
            {
                string href = WellFormed(Realm, arguments[0]);
                if (WebAddress.Parse(href, Page.Identity.BaseAddress) is not { } address)
                    throw Realm.DomException(
                        "SyntaxError",
                        $"Failed to construct 'EventSource': Cannot open an EventSource to '{RuntimeIssues.Cut(href)}'. The URL is invalid."
                    );
                bool sends = Operations.ToBoolean(Argument(arguments, 1).ObjectOrNull?.Get("withCredentials") ?? false);
                var source = new DomEventSource(Realm.PrototypeFor(newTarget, p), address.ToString(), sends);
                Fail(
                    source,
                    address,
                    NoEventStreams,
                    () =>
                    {
                        if (source.State == 2)
                            return;
                        source.State = 2;
                        FireAt(source, EventInterface.Event, "error");
                    }
                );
                return source.AsValue();
            },
            ("CONNECTING", 0),
            ("OPEN", 1),
            ("CLOSED", 2)
        );
        AddHandler(p, "open");
        AddHandler(p, "message");
        Getter(p, "url", static (_, self, _) => Receiver<DomEventSource>(self).Address);
        Getter(p, "readyState", static (_, self, _) => Receiver<DomEventSource>(self).State);
        Getter(p, "withCredentials", static (_, self, _) => Receiver<DomEventSource>(self).HasCredentials);
        Method(
            p,
            "close",
            0,
            static (_, self, _) =>
            {
                Receiver<DomEventSource>(self).State = 2;
                return JsValue.Undefined;
            }
        );
    }

    private void AddWorker()
    {
        JsObject p = null!;
        p = ConnectionPrototype(
            "Worker",
            (_, arguments, newTarget) =>
            {
                string href = WellFormed(Realm, arguments[0]);
                if (WebAddress.Parse(href, Page.Identity.BaseAddress) is not { } address)
                    throw Realm.DomException(
                        "SyntaxError",
                        $"Failed to construct 'Worker': '{RuntimeIssues.Cut(href)}' is not a valid URL."
                    );
                // A blob: address has the origin of the page that made it after its scheme.
                string place = address.Scheme == "blob" ? address.ToString()["blob:".Length..] : address.ToString();
                if (address.Scheme != "data" && !WebOrigin.Of(place).Equals(Page.Identity.Origin))
                    throw Realm.DomException(
                        "SecurityError",
                        $"Failed to construct 'Worker': Script at '{RuntimeIssues.Cut(address.ToString())}' cannot be accessed from origin '{Page.Identity.Origin}'."
                    );
                var worker = new DomConnection(Realm.PrototypeFor(newTarget, p), "");
                Fail(
                    worker,
                    address,
                    NoWorkers,
                    () =>
                    {
                        if (worker.State == 0)
                            FireAt(worker, EventInterface.Event, "error");
                    }
                );
                return worker.AsValue();
            }
        );
        AddHandler(p, "message");
        AddHandler(p, "messageerror");
        Method(
            p,
            "postMessage",
            1,
            static (realm, self, arguments) =>
            {
                Receiver<DomConnection>(self);
                RequireArguments(arguments, 1, "postMessage", "Worker");
                DomBindings dom = Of(realm);
                const string Refusal = "Failed to execute 'postMessage' on 'Worker': ";
                dom.Pack(arguments[0], dom.PortsIn(dom.TransferOf(Argument(arguments, 1)), Refusal), Refusal).Drop(isTold: false);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "terminate",
            0,
            static (_, self, _) =>
            {
                Receiver<DomConnection>(self).State = 1;
                return JsValue.Undefined;
            }
        );
    }
}

/// <summary>Something that would speak with a server: its address, and how far it came by its own numbers.</summary>
internal class DomConnection : ListenerTarget
{
    public DomConnection(JsObject prototype, string address)
        : base(prototype)
    {
        Heap.Allocate(Heap.StringBytes(address.Length));
        Address = address;
    }

    public string Address { get; }

    public int State { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Address);
    }
}

internal sealed class DomSocket(JsObject prototype, string address) : DomConnection(prototype, address)
{
    public string BinaryType { get; set; } = "blob";

    /// <summary>Gets or sets how many bytes a script gave to a connection that is closed.</summary>
    public double Unsent { get; set; }
}

internal sealed class DomEventSource(JsObject prototype, string address, bool hasCredentials) : DomConnection(prototype, address)
{
    public bool HasCredentials { get; } = hasCredentials;
}
