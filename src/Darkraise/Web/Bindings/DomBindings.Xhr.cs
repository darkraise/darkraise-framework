using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// XMLHttpRequest, its upload and what both inherit.
internal sealed partial class DomBindings
{
    private static readonly string[] XhrEvents = ["loadstart", "progress", "abort", "error", "load", "timeout", "loadend"];

    private static readonly (string, int)[] XhrStates =
    [
        ("UNSENT", 0),
        ("OPENED", 1),
        ("HEADERS_RECEIVED", 2),
        ("LOADING", 3),
        ("DONE", 4),
    ];

    private void AddXhr()
    {
        var targets = new JsObject(EventTargetPrototype);
        NativeFunction target = Interface(
            "XMLHttpRequestEventTarget",
            targets,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            null
        );
        foreach (string type in XhrEvents)
            AddHandler(targets, type);
        var uploads = new JsObject(targets);
        Interface("XMLHttpRequestUpload", uploads, target, null);
        var p = new JsObject(targets);
        NativeFunction constructor = Interface(
            "XMLHttpRequest",
            p,
            target,
            (_, _, newTarget) => new DomXhr(Realm.PrototypeFor(newTarget, p), this, new ListenerTarget(uploads)).AsValue()
        );
        foreach (JsObject holder in new[] { constructor, p })
            AddConstants(holder, XhrStates);
        AddHandler(p, "readystatechange");
        Getter(p, "readyState", static (_, self, _) => (int)Receiver<DomXhr>(self).State);
        Getter(p, "status", static (_, self, _) => Receiver<DomXhr>(self).Status);
        Getter(p, "statusText", static (_, self, _) => Receiver<DomXhr>(self).StatusText);
        Getter(p, "responseURL", static (_, self, _) => Receiver<DomXhr>(self).Address);
        Getter(p, "responseText", static (_, self, _) => Receiver<DomXhr>(self).ResponseText());
        Getter(p, "response", static (_, self, _) => Receiver<DomXhr>(self).Response());
        // A page has one document, and an answer cannot become another.
        Getter(p, "responseXML", static (_, self, _) => Receiver<DomXhr>(self) is null ? JsValue.Undefined : JsValue.Null);
        Getter(p, "upload", static (_, self, _) => Receiver<DomXhr>(self).Upload.AsValue());
        Getter(
            p,
            "withCredentials",
            static (_, self, _) => Receiver<DomXhr>(self).HasCredentials,
            static (_, self, arguments) =>
            {
                Receiver<DomXhr>(self).SetCredentials(Operations.ToBoolean(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "timeout",
            static (_, self, _) => Receiver<DomXhr>(self).Timeout,
            static (realm, self, arguments) =>
            {
                Receiver<DomXhr>(self).SetTimeout((uint)Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0))));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "responseType",
            static (_, self, _) => Receiver<DomXhr>(self).ResponseType,
            static (realm, self, arguments) =>
            {
                DomXhr xhr = Receiver<DomXhr>(self);
                // Any other name leaves it as it is, "document" too: a script sees that there is none.
                string type = Text(realm, Argument(arguments, 0));
                if (type is "" or "text" or "json" or "blob" or "arraybuffer")
                    xhr.SetResponseType(type);
                return JsValue.Undefined;
            }
        );
        Method(p, "open", 2, static (realm, self, arguments) => Of(realm).OpenXhr(Receiver<DomXhr>(self), arguments));
        Method(
            p,
            "setRequestHeader",
            2,
            static (realm, self, arguments) =>
            {
                DomXhr xhr = Receiver<DomXhr>(self);
                RequireArguments(arguments, 2, "setRequestHeader", "XMLHttpRequest");
                const string Doing = "Failed to execute 'setRequestHeader' on 'XMLHttpRequest': ";
                string name = ByteText(realm, arguments[0], Doing);
                xhr.SetHeader(name, ByteText(realm, arguments[1], Doing));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "send",
            0,
            static (_, self, arguments) =>
            {
                Receiver<DomXhr>(self).Send(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "abort",
            0,
            static (_, self, _) =>
            {
                Receiver<DomXhr>(self).Abort();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "getResponseHeader",
            1,
            static (realm, self, arguments) =>
            {
                DomXhr xhr = Receiver<DomXhr>(self);
                RequireArguments(arguments, 1, "getResponseHeader", "XMLHttpRequest");
                return xhr.Header(Text(realm, arguments[0])) is { } value ? value : JsValue.Null;
            }
        );
        Method(p, "getAllResponseHeaders", 0, static (_, self, _) => Receiver<DomXhr>(self).AllHeaders());
        Method(
            p,
            "overrideMimeType",
            1,
            static (realm, self, arguments) =>
            {
                DomXhr xhr = Receiver<DomXhr>(self);
                RequireArguments(arguments, 1, "overrideMimeType", "XMLHttpRequest");
                xhr.OverrideMimeType(Text(realm, arguments[0]));
                return JsValue.Undefined;
            }
        );
    }

    private JsValue OpenXhr(DomXhr xhr, ReadOnlySpan<JsValue> arguments)
    {
        const string Doing = "Failed to execute 'open' on 'XMLHttpRequest': ";
        RequireArguments(arguments, 2, "open", "XMLHttpRequest");
        string method = ByteText(Realm, arguments[0], Doing);
        string text = WellFormed(Realm, arguments[1]);
        bool isAsync = arguments.Length < 3 || Operations.ToBoolean(arguments[2]);
        if (!PageRequestHeaders.IsToken(method))
            throw Realm.DomException("SyntaxError", $"{Doing}'{RuntimeIssues.Cut(method)}' is not a valid HTTP method.");
        if (HttpPageNetwork.IsForbiddenMethod(method))
            throw Realm.DomException("SecurityError", $"{Doing}'{method}' HTTP method is unsupported.");
        WebAddress address =
            ReadUrl(text, Page.Identity.BaseAddress) ?? throw Realm.DomException("SyntaxError", $"{Doing}Invalid URL");
        if (!isAsync && (xhr.Timeout != 0 || xhr.ResponseType.Length > 0))
            throw Realm.DomException(
                "InvalidAccessError",
                $"{Doing}Synchronous requests from a document must not set {(xhr.Timeout != 0 ? "a timeout" : "a response type")}."
            );
        string upper = method.ToUpperInvariant();
        string user = Uri.UnescapeDataString(address.Username);
        string password = Uri.UnescapeDataString(address.Password);
        if (user.Length + password.Length > 0)
            address = address.With("username", "")?.With("password", "") ?? address;
        if (Argument(arguments, 3) is { IsNullish: false } name)
            user = WellFormed(Realm, name);
        if (Argument(arguments, 4) is { IsNullish: false } word)
            password = WellFormed(Realm, word);
        xhr.Open(
            KnownMethods.Contains(upper) ? upper : method,
            address,
            isAsync,
            user.Length + password.Length > 0 ? $"{user}:{password}" : null
        );
        return JsValue.Undefined;
    }

    internal JsValue NewBlob(byte[] bytes, string type) => new DomBlob(_blobPrototype, bytes, MediaType(type)).AsValue();
}
