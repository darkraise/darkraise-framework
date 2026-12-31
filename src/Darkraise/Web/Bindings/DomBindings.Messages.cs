using System.Diagnostics.CodeAnalysis;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// MessageChannel and MessagePort (HTML §9.4), and what a message carries besides its data. A port goes to another window with
// a message, and what is posted to it then arrives there. What is copied of an ArrayBuffer that is named to be transferred
// leaves the sender's as it was.
internal sealed partial class DomBindings
{
    private JsObject _portPrototype = null!;

    private void AddMessages()
    {
        JsObject ports = _portPrototype = new JsObject(EventTargetPrototype);
        Interface("MessagePort", ports, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        Method(
            ports,
            "postMessage",
            1,
            static (realm, self, arguments) =>
            {
                DomMessagePort port = PortThis(self);
                RequireArguments(arguments, 1, "postMessage", "MessagePort");
                Of(realm).Post(port, arguments[0], Argument(arguments, 1));
                return JsValue.Undefined;
            }
        );
        Method(
            ports,
            "start",
            0,
            static (_, self, _) =>
            {
                PortThis(self).End?.Start();
                return JsValue.Undefined;
            }
        );
        Method(
            ports,
            "close",
            0,
            static (_, self, _) =>
            {
                PortThis(self).End?.Close();
                return JsValue.Undefined;
            }
        );
        AddHandler(ports, "message");
        AddHandler(ports, "messageerror");
        AddHandler(ports, "close");

        var channels = new JsObject(Realm.ObjectPrototype);
        Interface(
            "MessageChannel",
            channels,
            null,
            (realm, _, newTarget) =>
            {
                var first = new PortEnd();
                var second = new PortEnd { Peer = first };
                first.Peer = second;
                DomBindings dom = Of(realm);
                return new DomMessageChannel(
                    Realm.PrototypeFor(newTarget, channels),
                    dom.PortOf(first),
                    dom.PortOf(second)
                ).AsValue();
            }
        );
        Getter(channels, "port1", static (_, self, _) => ChannelThis(self).First.AsValue());
        Getter(channels, "port2", static (_, self, _) => ChannelThis(self).Second.AsValue());
    }

    private static DomMessagePort PortThis(JsValue self) =>
        self.ObjectOrNull as DomMessagePort ?? throw JsException.Type("Illegal invocation");

    private static DomMessageChannel ChannelThis(JsValue self) =>
        self.ObjectOrNull as DomMessageChannel ?? throw JsException.Type("Illegal invocation");

    private DomMessagePort PortOf(PortEnd end)
    {
        var port = new DomMessagePort(_portPrototype, end);
        end.Owner = port;
        end.Dom = this;
        return port;
    }

    private void Post(DomMessagePort port, JsValue value, JsValue options)
    {
        const string Refusal = "Failed to execute 'postMessage' on 'MessagePort': ";
        List<DomMessagePort> given = PortsIn(TransferOf(options), Refusal);
        if (given.Contains(port))
            throw Realm.DomException("DataCloneError", Refusal + "Port at index 0 contains the source port.");
        PortMessage message = Pack(value, given, Refusal);
        if (port.End?.Peer is { } peer && !peer.Take(message, this))
            Page.TellLimit("A message was left out: too many wait there.");
    }

    // A list of what goes along, or an object that has one as `transfer`.
    private JsValue TransferOf(JsValue options) =>
        options.ObjectOrNull is { } given && given.Get(Realm.SymbolIterator).IsUndefined ? given.Get("transfer") : options;

    private List<DomMessagePort> PortsIn(JsValue transfer, string refusal)
    {
        var ports = new List<DomMessagePort>();
        if (transfer.IsUndefined || transfer.IsNull)
            return ports;
        if (transfer.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
            throw JsException.Type(refusal + "The provided value cannot be converted to a sequence.");
        int index = 0;
        IteratorRecord
            .From(Realm, transfer, iterate)
            .ForEach(value =>
            {
                Heap.Allocate(IntPtr.Size);
                switch (value.ObjectOrNull)
                {
                    case DomMessagePort { End: null }:
                        throw Realm.DomException("DataCloneError", $"{refusal}Port at index {index} is already neutered.");
                    case DomMessagePort port:
                        if (ports.Contains(port))
                            throw Realm.DomException(
                                "DataCloneError",
                                $"{refusal}Message port at index {index} is a duplicate of an earlier port."
                            );
                        if (ports.Count == MaxPorts)
                            throw Realm.DomException("DataCloneError", $"{refusal}More than {MaxPorts} ports.");
                        ports.Add(port);
                        break;
                    case JsArrayBuffer:
                        break;
                    default:
                        throw JsException.Type($"{refusal}Value at index {index} does not have a transferable type.");
                }
                index++;
            });
        return ports;
    }

    // Each is looked for among those before it.
    private const int MaxPorts = 100;

    // The data is copied before the ports leave this page: one that cannot be leaves all as it was.
    private PortMessage Pack(JsValue value, List<DomMessagePort> given, string refusal)
    {
        ClonedData data = Realm.ToData(value, refusal, given);
        PortEnd[] ends = new PortEnd[given.Count];
        for (int i = 0; i < ends.Length; i++)
        {
            ends[i] =
                given[i].End ?? throw Realm.DomException("DataCloneError", $"{refusal}Port at index {i} is already neutered.");
            ends[i].Leave();
        }
        return new PortMessage(data, ends);
    }

    // The message's data and ports as this page's own.
    private (JsValue Data, JsValue Ports) Unpack(PortMessage message)
    {
        JsObject[] ports = [.. message.Ports.Select(PortOf)];
        JsValue data = Realm.FromData(message.Data, ports);
        return (data, new JsArray(Realm.ArrayPrototype, [.. ports.Select(port => port.AsValue())]).AsValue());
    }

    /// <summary>Leaves a task that gives a port the message that has waited for the longest time.</summary>
    internal void QueueFor(PortEnd end)
    {
        if (IsRunnable)
            _requestTasks.Enqueue(() => Give(end));
    }

    private void Give(PortEnd end)
    {
        // A port that went elsewhere has its messages with it.
        if (end.Dom != this || end.Owner is not { } port || !end.TryNext(out PortMessage? message))
            return;
        (JsValue Data, JsValue Ports)? made = null;
        RunTask(() => made = Unpack(message));
        if (made is { } given && IsRunnable)
            Dispatch(
                Make(
                    EventInterface.Message,
                    "message",
                    bubbles: false,
                    cancelable: false,
                    trusted: true,
                    ("data", given.Data),
                    ("ports", given.Ports)
                ),
                null,
                port
            );
    }

    /// <summary>The other end of a port was closed.</summary>
    internal void QueueClosed(DomMessagePort port)
    {
        if (IsRunnable)
            _events.Enqueue(
                new QueuedEvent(
                    null,
                    Make(EventInterface.Event, "close", bubbles: false, cancelable: false, trusted: true),
                    null,
                    port
                )
            );
    }
}

/// <summary>What was posted: a copy of the data and the ports that go along.</summary>
internal sealed record PortMessage(ClonedData Data, PortEnd[] Ports)
{
    public static PortMessage Of(ClonedData data) => new(data, []);

    public long Bytes => Data.Bytes + (2 + Ports.Length) * Heap.ObjectBytes;
}

/// <summary>
/// One end of a channel, which belongs to no page while it is under way to one: the messages that wait for the page's port are
/// here. All pages of a window have one thread.
/// </summary>
internal sealed class PortEnd
{
    // Of those that another page may leave here; a page's own count for its memory alone.
    private const int MaxMessages = 1000;
    private const long MaxBytes = 64L * 1024 * 1024;

    private readonly Queue<PortMessage> _waiting = new();
    private bool _isStarted;

    /// <summary>Gets or sets the other end; null once one of the two was closed.</summary>
    public PortEnd? Peer { get; set; }

    public DomMessagePort? Owner { get; set; }

    public DomBindings? Dom { get; set; }

    /// <summary>Gets how much memory the messages take that wait here.</summary>
    public long Bytes { get; private set; }

    /// <summary>Leaves a message here; false when there is no room for it.</summary>
    public bool Take(PortMessage message, DomBindings sender)
    {
        if (Dom != sender && (_waiting.Count >= MaxMessages || Bytes + message.Bytes > MaxBytes))
            return false;
        if (Dom is { IsRunnable: false })
            return true;
        Bytes += message.Bytes;
        _waiting.Enqueue(message);
        if (_isStarted)
            Dom?.QueueFor(this);
        return true;
    }

    public void Start()
    {
        if (_isStarted)
            return;
        _isStarted = true;
        for (int i = 0; i < _waiting.Count; i++)
            Dom?.QueueFor(this);
    }

    public bool TryNext([NotNullWhen(true)] out PortMessage? message)
    {
        message = null;
        if (!_isStarted || !_waiting.TryDequeue(out message))
            return false;
        Bytes -= message.Bytes;
        return true;
    }

    /// <summary>Takes the end from the page's port, which is one no more, with what waits; it starts anew where it arrives.</summary>
    public void Leave()
    {
        if (Owner is { } port)
            port.End = null;
        (Owner, Dom, _isStarted) = (null, null, false);
    }

    /// <summary>What was posted before still arrives, on both sides.</summary>
    public void Close()
    {
        if (Peer is not { } peer)
            return;
        (Peer, peer.Peer) = (null, null);
        if (peer is { Owner: { } port, Dom: { } dom })
            dom.QueueClosed(port);
    }
}

internal sealed class DomMessagePort(JsObject prototype, PortEnd end) : ListenerTarget(prototype)
{
    /// <summary>Gets or sets the port's end of the channel; null once it was given to another window.</summary>
    public PortEnd? End { get; set; } = end;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        if (End is not { } own)
            return;
        tracer.Add(Heap.ObjectBytes + own.Bytes);
        // Of the other port what waits there counts where that is, and here while it is nowhere.
        if (own.Peer is { } peer)
            if (peer.Owner is { } other && peer.Dom == own.Dom)
                tracer.Visit(other);
            else
                tracer.Add(peer.Bytes);
    }
}

internal sealed class DomMessageChannel(JsObject prototype, DomMessagePort first, DomMessagePort second) : JsObject(prototype)
{
    public DomMessagePort First { get; } = first;

    public DomMessagePort Second { get; } = second;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(First);
        tracer.Visit(Second);
    }
}
