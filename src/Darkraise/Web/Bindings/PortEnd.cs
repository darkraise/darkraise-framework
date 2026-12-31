using System.Diagnostics.CodeAnalysis;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>What was posted: a copy of the data and the ports that go along.</summary>
internal sealed class PortMessage
{
    public PortMessage(ClonedData data, PortEnd[] ports)
    {
        (Data, Ports) = (data, ports);
        foreach (PortEnd port in ports)
            port.Carrier = this;
    }

    public static PortMessage Of(ClonedData data) => new(data, []);

    public ClonedData Data { get; }

    public PortEnd[] Ports { get; }

    /// <summary>Gets or sets where the message waits; null while it waits nowhere.</summary>
    public MessageQueue? Place { get; set; }

    /// <summary>Gets the page that a window's message came from and its origin then.</summary>
    public (string Origin, WebPage Page)? Sender { get; init; }

    /// <summary>Gets how much memory the message takes, with all that waits in its ports.</summary>
    public long Bytes => Data.Bytes + (2 + Ports.Length) * Heap.ObjectBytes + Ports.Sum(static port => port.Bytes);

    /// <summary>Gets how deep ports lie in the messages of ports here.</summary>
    public int Height => Ports.Length == 0 ? 0 : 1 + Ports.Max(static port => port.Height);

    /// <summary>The message has arrived: its ports belong to a page.</summary>
    public void GiveUpPorts()
    {
        foreach (PortEnd port in Ports)
            port.Carrier = null;
    }

    /// <summary>
    /// The message arrives nowhere, and neither do its ports: their other ends, which a script may hold, hear that they are
    /// closed and keep nothing of it. That is told only when a script closed the port that the message went to: anything else
    /// would tell what a page of another site did with a message, or whether it is there.
    /// </summary>
    public void Drop(bool isTold)
    {
        GiveUpPorts();
        // As deep as messages of ports may lie in each other.
        foreach (PortEnd port in Ports)
        {
            port.Clear(isTold);
            port.Close(isTold);
        }
    }
}

/// <summary>
/// Messages that wait. A port may lie in a message that waits itself, and what is posted to it meanwhile counts at each place
/// around it too.
/// </summary>
internal class MessageQueue(int maxMessages, long maxBytes)
{
    // Ports in the messages of ports, however they came to lie there.
    private const int MaxHeight = 16;

    private readonly int _maxMessages = maxMessages;
    private readonly long _maxBytes = maxBytes;
    private readonly Queue<PortMessage> _waiting = new();

    /// <summary>Gets or sets the message that this port is under way in.</summary>
    public PortMessage? Carrier { get; set; }

    /// <summary>Gets how much memory the messages take that wait here.</summary>
    public long Bytes { get; private set; }

    /// <summary>Gets how deep ports lie in the messages here, or lay in one that is gone.</summary>
    public int Height { get; private set; }

    public int Count => _waiting.Count;

    /// <summary>Gets the queue that all this waits in, which may be this one.</summary>
    public MessageQueue Outermost
    {
        get
        {
            MessageQueue at = this;
            while (at.Carrier?.Place is { } around)
                at = around;
            return at;
        }
    }

    // Whether no cap holds for what this page leaves here: what waits in its own ports counts for its memory.
    protected virtual bool IsOwn(DomBindings sender) => false;

    /// <summary>Leaves a message here; false when there is no room for it, or when it would lie in itself.</summary>
    public bool Take(PortMessage message, DomBindings sender)
    {
        long bytes = message.Bytes;
        int height = message.Height;
        for (MessageQueue? at = this; at is not null; at = at.Carrier?.Place)
        {
            if (!at.IsOwn(sender) && (at.Bytes + bytes > at._maxBytes || at == this && Count >= _maxMessages))
                return false;
            if (height > MaxHeight || message.Ports.Contains(at))
                return false;
            height++;
        }
        message.Place = this;
        _waiting.Enqueue(message);
        height = message.Height;
        for (MessageQueue? at = this; at is not null; at = at.Carrier?.Place)
        {
            at.Bytes += bytes;
            at.Height = Math.Max(at.Height, height++);
        }
        return true;
    }

    public bool TryTake([NotNullWhen(true)] out PortMessage? message)
    {
        if (!_waiting.TryDequeue(out message))
            return false;
        long bytes = message.Bytes;
        for (MessageQueue? at = this; at is not null; at = at.Carrier?.Place)
            at.Bytes -= bytes;
        message.Place = null;
        if (_waiting.Count == 0)
            Height = 0;
        return true;
    }

    /// <summary>Drops all that waits here.</summary>
    public void Clear(bool isTold)
    {
        while (TryTake(out PortMessage? message))
            message.Drop(isTold);
    }
}

/// <summary>
/// One end of a channel, which belongs to no page while it is under way to one: the messages that wait for the page's port are
/// here. All pages of a window have one thread.
/// </summary>
internal sealed class PortEnd() : MessageQueue(MaxMessages, MaxBytes)
{
    // Of those that another page may leave here; a page's own count for its memory alone.
    private const int MaxMessages = 1000;
    private const long MaxBytes = 64L * 1024 * 1024;

    private bool _isStarted;

    /// <summary>Gets or sets the other end; null once one of the two was closed.</summary>
    public PortEnd? Peer { get; set; }

    /// <summary>Gets whether the other end went away without a word: this one goes on as if it were there.</summary>
    public bool IsLeftAlone { get; private set; }

    public DomMessagePort? Owner { get; set; }

    public DomBindings? Dom { get; set; }

    protected override bool IsOwn(DomBindings sender) => Dom == sender;

    /// <summary>
    /// Leaves a message here; false when there is no room for it. A page that is gone takes none, and what waited for it goes.
    /// </summary>
    public bool TakeFrom(PortMessage message, DomBindings sender)
    {
        if (Dom is { IsRunnable: false })
        {
            Clear(isTold: false);
            return true;
        }
        // Before the message is here: a script that ends for its memory leaves none without a task.
        if (_isStarted)
            Heap.Allocate(Heap.ObjectBytes);
        if (!Take(message, sender))
            return false;
        if (_isStarted)
            Dom?.QueueFor(this);
        return true;
    }

    public void Start()
    {
        if (_isStarted)
            return;
        Heap.Allocate((long)Count * Heap.ObjectBytes);
        _isStarted = true;
        for (int i = 0; i < Count; i++)
            Dom?.QueueFor(this);
    }

    public bool TryNext([NotNullWhen(true)] out PortMessage? message)
    {
        message = null;
        return _isStarted && TryTake(out message);
    }

    /// <summary>Takes the end from the page's port, which is one no more, with what waits; it starts anew where it arrives.</summary>
    public void Leave()
    {
        if (Owner is { } port)
            port.End = null;
        (Owner, Dom, _isStarted) = (null, null, false);
    }

    /// <summary>What was posted before still arrives, on both sides.</summary>
    public void Close(bool isTold = true)
    {
        // A script that closes its own end has a closed one, whatever became of the other.
        if (isTold)
            IsLeftAlone = false;
        if (Peer is not { } peer)
            return;
        (Peer, peer.Peer) = (null, null);
        if (!isTold)
            peer.IsLeftAlone = true;
        else if (peer is { Owner: { } port, Dom: { } dom })
            dom.QueueClosed(port);
    }
}
