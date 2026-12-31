using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// BroadcastChannel (HTML §9.5) between this page and the frames of its window that are of its origin. A channel is a port
// without another end, to which all of its name post.
internal sealed partial class DomBindings
{
    private readonly List<DomBroadcastChannel> _channels = [];

    private void AddBroadcast()
    {
        var p = new JsObject(EventTargetPrototype);
        Interface(
            "BroadcastChannel",
            p,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            (_, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, "BroadcastChannel");
                string name = Text(Realm, arguments[0]);
                Heap.Allocate(Heap.StringBytes(name.Length) + IntPtr.Size);
                var end = new PortEnd { Dom = this };
                var channel = new DomBroadcastChannel(Realm.PrototypeFor(newTarget, p), end, name);
                end.Owner = channel;
                end.Start();
                _channels.Add(channel);
                return channel.AsValue();
            },
            length: 1
        );
        AddHandler(p, "message");
        AddHandler(p, "messageerror");
        Getter(p, "name", static (_, self, _) => Receiver<DomBroadcastChannel>(self).Name);
        Method(
            p,
            "postMessage",
            1,
            static (realm, self, arguments) =>
            {
                DomBroadcastChannel channel = Receiver<DomBroadcastChannel>(self);
                RequireArguments(arguments, 1, "postMessage", "BroadcastChannel");
                Of(realm).Broadcast(channel, arguments[0]);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "close",
            0,
            static (realm, self, _) =>
            {
                DomBroadcastChannel channel = Receiver<DomBroadcastChannel>(self);
                Heap.Step(1 + Of(realm)._channels.Count / 16);
                Of(realm)._channels.Remove(channel);
                channel.End?.Leave();
                return JsValue.Undefined;
            }
        );
    }

    private void Broadcast(DomBroadcastChannel from, JsValue value)
    {
        const string Refusal = "Failed to execute 'postMessage' on 'BroadcastChannel': ";
        if (from.End is null)
            throw Realm.DomException("InvalidStateError", Refusal + "Channel is closed");
        ClonedData data = Realm.ToData(value, Refusal, []);
        foreach (DomBindings page in Page.PagesOfOrigin)
        foreach (DomBroadcastChannel channel in page._channels)
        {
            Heap.Step();
            if (channel == from || channel.Name != from.Name)
                continue;
            var message = new PortMessage(data, []) { Sender = (Page.Identity.Origin.ToString(), Page.Window) };
            if (!channel.End!.TakeFrom(message, this))
                Page.TellLimit("A message was left out: too many wait there.");
        }
    }
}

internal sealed class DomBroadcastChannel(JsObject prototype, PortEnd end, string name) : DomMessagePort(prototype, end)
{
    public string Name { get; } = name;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Name);
    }
}
