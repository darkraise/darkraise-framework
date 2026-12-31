using System.Globalization;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// The windows of a page's frames and of the pages around it: what HTML §7.2.3 lets a page of another origin have, whatever the
// origin is, and the messages between them.
internal sealed partial class DomBindings
{
    private const int MaxMessages = 1000;
    private const long MaxMessageBytes = 64L * 1024 * 1024;

    // By the page, so that a message's source is the same object as the frame's contentWindow.
    private readonly Dictionary<WebPage, DomWindow> _windows = [];

    private readonly MessageQueue _windowMessages = new(MaxMessages, MaxMessageBytes);

    internal JsValue WindowOf(WebPage? page)
    {
        if (page is null)
            return JsValue.Null;
        if (ReferenceEquals(page, Page.Window))
            return Realm.GlobalObject.AsValue();
        if (_windows.TryGetValue(page, out DomWindow? known))
            return known.AsValue();
        // Frames that scripts take out and put in again leave theirs behind.
        if (_windows.Count >= MaxNames)
            foreach (WebPage gone in _windows.Keys.Where(one => one.IsGone).ToList())
                _windows.Remove(gone);
        DomWindow window = _windows[page] = new DomWindow(this, page);
        AddWindowMembers(window, page);
        return window.AsValue();
    }

    private const int MaxNames = 256;

    // window[0] and window[name].
    internal JsValue? FrameWindow(string name)
    {
        if (
            char.IsAsciiDigit(name[0])
            && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && index.ToString(CultureInfo.InvariantCulture) == name
        )
            return Page.Frames is { } frames && index < frames.Count ? WindowOf(frames[index]) : (JsValue?)null;
        return Page.FrameNamed(name) is { } frame ? WindowOf(frame) : (JsValue?)null;
    }

    private void AddFrames(JsObject global)
    {
        WebPage own = Page.Window;
        global.Add("parent", WindowOf(own.Parent ?? own), PropertyFlags.Default);
        global.Add("top", WindowOf(own.Root), PropertyFlags.Enumerable);
        global.Add("frameElement", JsValue.Null, PropertyFlags.Default);
        global.Add("opener", JsValue.Null, PropertyFlags.Default);
        global.Add("closed", false, PropertyFlags.Default);
        Replaceable(global, "length", static (realm, _, _) => Of(realm).Page.Frames.Count);
        if (own.Parent is null)
            global.Add("name", "", PropertyFlags.Default);
        else
            Getter(
                global,
                "name",
                static (realm, _, _) => Of(realm).Page.WindowName,
                static (realm, _, arguments) =>
                {
                    Of(realm).Page.WindowName = Text(realm, Argument(arguments, 0));
                    return JsValue.Undefined;
                }
            );
        Method(global, "postMessage", 1, static (realm, _, arguments) => Of(realm).Post(Of(realm).Page.Window, arguments));
    }

    private void AddWindowMembers(DomWindow window, WebPage page)
    {
        foreach (string name in new[] { "window", "self", "frames" })
            window.Add(name, window.AsValue(), PropertyFlags.Configurable);
        Getter(window, "parent", (realm, _, _) => Of(realm).WindowOf(page.Parent ?? page));
        Getter(window, "top", (realm, _, _) => Of(realm).WindowOf(page.Root));
        Getter(window, "closed", (_, _, _) => page.IsGone);
        Getter(window, "length", (_, _, _) => page.FramePages.Count);
        window.Add("opener", JsValue.Null, PropertyFlags.Configurable);
        Method(window, "postMessage", 1, (realm, _, arguments) => Of(realm).Post(page, arguments));
        Method(
            window,
            "focus",
            0,
            (realm, _, _) =>
            {
                Of(realm).Page.FocusWindow(page);
                return JsValue.Undefined;
            }
        );
        Method(window, "blur", 0, static (_, _, _) => JsValue.Undefined);
        Method(window, "close", 0, static (_, _, _) => JsValue.Undefined);

        var location = new DomWindow(this, page);
        NativeCall lead = (realm, _, arguments) =>
        {
            RequireArguments(arguments, 1, "replace", "Location");
            string href = Text(realm, arguments[0]);
            DomBindings dom = Of(realm);
            if (WebAddress.Parse(href, dom.Page.Identity.BaseAddress) is null)
                throw dom.Error("SyntaxError", "replace", "Location", $"'{href}' is not a valid URL.");
            dom.Page.Lead(page, href);
            return JsValue.Undefined;
        };
        NativeCall refuse = (realm, _, _) => throw Of(realm).OtherOrigin("href");
        Getter(location, "href", refuse, lead);
        Method(location, "replace", 1, lead);
        Method(
            location,
            "assign",
            1,
            (realm, self, arguments) =>
                Of(realm).Page.IsOfOrigin(page) ? lead(realm, self, arguments) : throw Of(realm).OtherOrigin("assign")
        );
        Getter(window, "location", (_, _, _) => location.AsValue(), lead);
    }

    internal JsException OtherOrigin(string name) =>
        Realm.DomException(
            "SecurityError",
            $"Failed to read a named property '{name}' from 'Window': Blocked a frame with origin \"{Page.Identity.Origin}\" from accessing a cross-origin frame."
        );

    // postMessage(message, targetOrigin, transfer) and postMessage(message, { targetOrigin, transfer }).
    private JsValue Post(WebPage window, ReadOnlySpan<JsValue> arguments)
    {
        RequireArguments(arguments, 1, "postMessage", "Window");
        const string Refusal = "Failed to execute 'postMessage' on 'Window': ";
        JsValue target = Argument(arguments, 1);
        JsValue transfer = Argument(arguments, 2);
        if (target.ObjectOrNull is { } options)
            (target, transfer) = (options.Get("targetOrigin"), options.Get("transfer"));
        string wanted = target.IsUndefined || target.IsNull ? "/" : Text(Realm, target);
        WebOrigin? required = null;
        if (wanted == "/")
            required = Page.Identity.Origin;
        else if (wanted != "*")
        {
            if (WebAddress.Parse(wanted, null) is not { } address)
                throw Error(
                    "SyntaxError",
                    "postMessage",
                    "Window",
                    $"Invalid target origin '{wanted}' in a call to 'postMessage'."
                );
            required = WebOrigin.Of(address.ToString());
        }
        PortMessage message = Pack(
            arguments[0],
            PortsIn(transfer, Refusal),
            Refusal,
            (Page.Identity.Origin.ToString(), Page.Window)
        );
        Page.Post(window, message, required);
        if (message.Place is null)
            message.Drop(isTold: false);
        return JsValue.Undefined;
    }

    // Leaves a message for a task of its own; false when too many wait. What waits counts for the page that gets it only once
    // it is there, so its size has a cap.
    internal bool QueueMessage(PortMessage message)
    {
        if (!IsRunnable)
            return true;
        // Before the message is here: a script that ends for its memory leaves none without a task.
        Heap.Allocate(Heap.ObjectBytes);
        if (!_windowMessages.Take(message, this))
            return false;
        QueueCounted(() =>
        {
            if (!_windowMessages.TryTake(out PortMessage? message) || message.Sender is not { } sender)
                return;
            if (!Hears(null, "message"))
            {
                message.Drop(isTold: false);
                return;
            }
            (JsValue Value, JsValue Source, JsValue Ports)? made = null;
            RunTask(() =>
            {
                (JsValue data, JsValue ports) = Unpack(message);
                made = (data, WindowOf(sender.Page), ports);
            });
            if (made is null)
                message.Drop(isTold: false);
            if (made is { } given && IsRunnable)
                Fire(
                    null,
                    EventInterface.Message,
                    "message",
                    bubbles: false,
                    cancelable: false,
                    ("data", given.Value),
                    ("origin", sender.Origin),
                    ("source", given.Source),
                    ("ports", given.Ports)
                );
        });
        return true;
    }

    private void AddFrame(JsObject p)
    {
        Address(p, "src");
        foreach (string name in new[] { "srcdoc", "name", "width", "height", "allow", "scrolling", "align", "frameBorder" })
            Reflect(p, name, name.ToLowerInvariant());
        ReflectBoolean(p, "allowFullscreen", "allowfullscreen");
        Getter(
            p,
            "loading",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("loading")?.Equals("lazy", StringComparison.OrdinalIgnoreCase) == true
                    ? "lazy"
                    : "eager",
            static (realm, self, arguments) => SetText(realm, self, arguments, "loading")
        );
        Getter(
            p,
            "referrerPolicy",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("referrerpolicy") is { } policy && ReferrerPolicies.Of(policy) is not null
                    ? policy.ToLowerInvariant()
                    : "",
            static (realm, self, arguments) => SetText(realm, self, arguments, "referrerpolicy")
        );
        Getter(
            p,
            "sandbox",
            static (realm, self, _) =>
                (
                    ElementWrapper(self).Sandbox ??= new DomTokens(Of(realm)._tokenListPrototype, ElementThis(self), "sandbox")
                ).AsValue(),
            static (realm, self, arguments) => SetText(realm, self, arguments, "sandbox")
        );
        Getter(p, "contentWindow", static (realm, self, _) => Of(realm).WindowOf(Of(realm).Page.FrameOf(ElementThis(self))));
        Getter(p, "contentDocument", static (_, self, _) => ElementThis(self) is null ? JsValue.Undefined : JsValue.Null);
        Method(p, "getSVGDocument", 0, static (_, self, _) => ElementThis(self) is null ? JsValue.Undefined : JsValue.Null);
    }

    private static JsValue SetText(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments, string attribute)
    {
        SetAttribute(ElementThis(self), attribute, Text(realm, Argument(arguments, 0)));
        return JsValue.Undefined;
    }
}

/// <summary>
/// Another page's window, or its location, as this page's scripts have it: a member that a page of another origin may not read
/// is a SecurityError.
/// </summary>
internal sealed class DomWindow(DomBindings dom, WebPage page) : JsObject((JsObject?)null)
{
    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (base.TryGetOwnProperty(key, out descriptor))
            return true;
        // A promise that is given one asks whether it is a promise itself.
        if (key.IsSymbol || key.Name == "then")
            return false;
        if (
            int.TryParse(key.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && page.FramePages is { } frames
            && index < frames.Count
        )
        {
            descriptor = PropertyDescriptor.Data(dom.WindowOf(frames[index]), PropertyFlags.Configurable);
            return true;
        }
        throw dom.OtherOrigin(key.Name);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        throw dom.OtherOrigin(key.IsSymbol ? "Symbol()" : key.Name);

    public override bool Delete(in PropertyKey key) => throw dom.OtherOrigin(key.IsSymbol ? "Symbol()" : key.Name);
}
