using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// The CSS namespace, idle callbacks and crypto.randomUUID.
internal sealed partial class DomBindings
{
    // As long as a browser gives an idle callback at most.
    private static readonly TimeSpan IdleTime = TimeSpan.FromMilliseconds(50);

    private readonly Dictionary<int, IdleCallback> _idle = [];
    private readonly Queue<int> _idleOrder = new();
    private JsObject _deadlinePrototype = null!;
    private JsObject _crypto = null!;
    private int _nextIdle = 1;
    private long _updates;
    private bool _isUpdating;

    // `From` is the first update that may run it: the page is painted once before.
    private readonly record struct IdleCallback(JsFunction Callback, long From, TimeSpan? Latest);

    private void AddUtilities(JsObject global)
    {
        AddCss(global);
        AddIdle(global);
        AddCrypto(global);
    }

    private void AddCss(JsObject global)
    {
        var css = new JsObject(Realm.ObjectPrototype);
        css.Add(Realm.SymbolToStringTag, "CSS", PropertyFlags.Configurable);
        Method(
            css,
            "escape",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "escape", "CSS");
                return EscapeCss(Text(realm, arguments[0]));
            }
        );
        Method(
            css,
            "supports",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "supports", "CSS");
                string first = Text(realm, arguments[0]);
                ChargeCss(first);
                if (arguments.Length > 1)
                {
                    string value = Text(realm, arguments[1]);
                    ChargeCss(value);
                    return SupportsCondition.Declares(CssName(first), CssDeclarationParser.Components(value));
                }
                return (
                        SupportsCondition.Evaluate(CssDeclarationParser.Components(first))
                        ?? SupportsCondition.Evaluate(CssDeclarationParser.Components($"({first})"))
                    ) == true;
            }
        );
        AddHighlights(css);
        global.Add("CSS", css.AsValue(), PropertyFlags.Hidden);
    }

    // CSSOM §2.1, serialize an identifier.
    private static string EscapeCss(string text)
    {
        // At most a backslash, two digits and a space for each.
        Heap.Allocate(Heap.StringBytes(4L * text.Length));
        var escaped = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            char c = text[i];
            if (c == '\0')
                escaped.Append('\uFFFD');
            else if (c is < ' ' or '\u007F' || char.IsAsciiDigit(c) && (i == 0 || i == 1 && text[0] == '-'))
                escaped.Append(CultureInfo.InvariantCulture, $"\\{(int)c:x} ");
            else if (c >= '\u0080' || char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-' && text.Length > 1)
                escaped.Append(c);
            else
                escaped.Append('\\').Append(c);
        }
        return escaped.ToString();
    }

    private void AddIdle(JsObject global)
    {
        JsObject p = _deadlinePrototype = new JsObject(Realm.ObjectPrototype);
        Interface("IdleDeadline", p, null, null);
        Getter(p, "didTimeout", static (_, self, _) => ObserverThis<DomIdleDeadline>(self).DidTimeout);
        Method(
            p,
            "timeRemaining",
            0,
            static (realm, self, _) =>
                Math.Max(0, (ObserverThis<DomIdleDeadline>(self).End - Of(realm).Page.Now).TotalMilliseconds)
        );
        Method(
            global,
            "requestIdleCallback",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "requestIdleCallback", "Window");
                if (arguments[0].ObjectOrNull is not JsFunction callback)
                    throw JsException.Type(
                        "Failed to execute 'requestIdleCallback' on 'Window': parameter 1 is not of type 'Function'."
                    );
                DomBindings dom = Of(realm);
                TimeSpan? latest = null;
                if (
                    Argument(arguments, 1).ObjectOrNull?.Get("timeout") is { IsUndefined: false } given
                    && Operations.ToUint32(Operations.ToNumber(realm, given)) is > 0 and var timeout
                )
                    latest = dom.Page.Now + TimeSpan.FromMilliseconds(timeout);
                Heap.Allocate(Heap.ValueBytes + 24);
                int id = dom._nextIdle++;
                dom._idle.Add(id, new IdleCallback(callback, dom._updates + (dom._isUpdating ? 1 : 2), latest));
                dom._idleOrder.Enqueue(id);
                return id;
            }
        );
        Method(
            global,
            "cancelIdleCallback",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "cancelIdleCallback", "Window");
                Of(realm)._idle.Remove(Operations.ToInt32(Operations.ToNumber(realm, arguments[0])));
                return JsValue.Undefined;
            }
        );
    }

    // What waits for the page to be idle runs in the time an update has left, and once its timeout has passed in any case.
    private void RunIdle(TimeSpan until)
    {
        for (int waiting = _idleOrder.Count; waiting > 0 && IsRunnable; waiting--)
        {
            int id = _idleOrder.Dequeue();
            if (!_idle.TryGetValue(id, out IdleCallback idle))
                continue;
            TimeSpan now = Page.Now;
            bool isLate = idle.Latest <= now;
            if (!isLate && (now >= until || idle.From > _updates))
            {
                _idleOrder.Enqueue(id);
                continue;
            }
            _idle.Remove(id);
            // An animation is not to miss its next frame.
            TimeSpan end =
                isLate ? now
                : _frames.Count > 0 ? until
                : now + IdleTime;
            if (_queue.TryPeek(out _, out (TimeSpan Due, long Sequence) key) && key.Due < end)
                end = key.Due;
            Call(idle.Callback, [new DomIdleDeadline(_deadlinePrototype, end, isLate).AsValue()]);
        }
    }

    private void TraceUtilities(HeapTracer tracer)
    {
        tracer.Visit(_crypto);
        tracer.Visit(_subtle);
        foreach (JsObject item in _shared)
            tracer.Visit(item);
        foreach (DomBroadcastChannel channel in _channels)
            tracer.Visit(channel);
        foreach (DomTimeObserver observer in _timing)
            tracer.Visit(observer);
        tracer.Add((long)_idleOrder.Count * (Heap.ValueBytes + 24));
        foreach (IdleCallback idle in _idle.Values)
            tracer.Visit(idle.Callback);
    }

    private void AddCrypto(JsObject global)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("Crypto", p, null, null);
        JsObject crypto = _crypto = new JsObject(p);
        // As the clipboard, for pages that nobody on the way can change.
        if (Page.IsSecure)
        {
            AddDigests(p);
            Method(
                p,
                "randomUUID",
                0,
                (realm, self, _) =>
                {
                    if (!ReferenceEquals(self.ObjectOrNull, crypto))
                        throw JsException.Type("Illegal invocation");
                    return Of(realm).NewUuid();
                }
            );
        }
        Getter(global, "crypto", Always(crypto));
    }

    // The turn keeps the ones made for a purpose apart where a host's random bytes, a test's, come round again.
    private string NewUuid(int turn = 0)
    {
        Span<byte> bytes = stackalloc byte[16];
        Page.FillRandom(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[12..], BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]) ^ turn);
        // Version 4 and the variant of RFC 9562.
        bytes[6] = (byte)(bytes[6] & 0x0F | 0x40);
        bytes[8] = (byte)(bytes[8] & 0x3F | 0x80);
        return new Guid(bytes, bigEndian: true).ToString("D");
    }
}

/// <summary>What an idle callback is given: when it should end.</summary>
internal sealed class DomIdleDeadline(JsObject prototype, TimeSpan end, bool didTimeout) : JsObject(prototype)
{
    public TimeSpan End { get; } = end;

    public bool DidTimeout { get; } = didTimeout;
}
