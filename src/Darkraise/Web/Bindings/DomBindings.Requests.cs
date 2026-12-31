using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// Request and Response (Fetch §5.3 to §5.5). A page without a network has none of them, nor fetch and XMLHttpRequest.
internal sealed partial class DomBindings
{
    private static readonly string[] Modes = ["cors", "no-cors", "same-origin", "navigate"];
    private static readonly string[] CredentialModes = ["include", "same-origin", "omit"];
    private static readonly string[] RedirectModes = ["follow", "error", "manual"];
    private static readonly string[] CacheModes = ["default", "no-store", "reload", "no-cache", "force-cache", "only-if-cached"];
    private static readonly string[] KnownMethods = ["DELETE", "GET", "HEAD", "OPTIONS", "POST", "PUT"];

    private JsObject _requestPrototype = null!;
    private JsObject _responsePrototype = null!;

    private void AddRequests()
    {
        if (!Page.Identity.HasNetwork)
            return;
        AddHeaders();
        AddRequest();
        AddResponse();
        AddFetch();
        AddXhr();
        AddConnections();
    }

    // A data: address is as long as a script likes.
    internal static void TraceAddress(HeapTracer tracer, WebAddress? address)
    {
        tracer.VisitReference(address?.Path);
        tracer.VisitReference(address?.Query);
        tracer.VisitReference(address?.Fragment);
    }

    private void AddRequest()
    {
        JsObject p = _requestPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            "Request",
            p,
            null,
            (_, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, "Request");
                return NewRequest(
                        Realm.PrototypeFor(newTarget, p),
                        arguments[0],
                        Argument(arguments, 1),
                        "Failed to construct 'Request': "
                    )
                    .AsValue();
            },
            length: 1
        );
        Property("method", static request => request.Method);
        Property("url", static request => request.Address.ToString());
        Property("headers", static request => request.Headers.AsValue());
        Property("destination", static _ => "");
        Property("referrer", static request => request.Referrer);
        Property("referrerPolicy", static request => request.ReferrerPolicy);
        Property("mode", static request => request.Mode);
        Property("credentials", static request => request.Credentials);
        Property("cache", static request => request.Cache);
        Property("redirect", static request => request.Redirect);
        Property("integrity", static request => request.Integrity);
        Property("keepalive", static request => request.KeepsAlive);
        Property("isHistoryNavigation", static _ => false);
        Property("isReloadNavigation", static _ => false);
        Property("duplex", static _ => "half");
        Property("signal", request => SignalOf(request).AsValue());
        AddBody(p, "Request");
        Method(
            p,
            "clone",
            0,
            (_, self, _) =>
            {
                DomRequest request = Receiver<DomRequest>(self);
                if (request.Body?.IsUnusable == true)
                    throw JsException.Type("Failed to execute 'clone' on 'Request': Request body is already used");
                DomRequest clone = CopyOf(request, _requestPrototype, HeadersGuard.Request);
                clone.Headers.Take(request.Headers.List);
                clone.Headers.Guard = request.Headers.Guard;
                clone.Body = request.Body?.Clone();
                clone.Followed = SignalOf(request);
                return clone.AsValue();
            }
        );

        void Property(string name, Func<DomRequest, JsValue> get) =>
            Getter(p, name, (_, self, _) => get(Receiver<DomRequest>(self)));
    }

    private DomAbortSignal SignalOf(DomRequest request) =>
        request.Signal ??= request.Followed is { } followed ? Following([followed]) : new DomAbortSignal(_signalPrototype);

    private DomRequest CopyOf(DomRequest from, JsObject prototype, HeadersGuard guard) =>
        new(prototype, NewHeaders(guard), from.Address)
        {
            Method = from.Method,
            Mode = from.Mode,
            Credentials = from.Credentials,
            Cache = from.Cache,
            Redirect = from.Redirect,
            Referrer = from.Referrer,
            ReferrerPolicy = from.ReferrerPolicy,
            Integrity = from.Integrity,
            KeepsAlive = from.KeepsAlive,
        };

    // The constructor's steps, which fetch takes too.
    private DomRequest NewRequest(JsObject prototype, JsValue input, JsValue options, string doing)
    {
        JsObject? init = Options(options, $"{doing}The provided value is not of type 'RequestInit'.");
        DomRequest request;
        var given = input.ObjectOrNull as DomRequest;
        if (given is null)
        {
            string text = WellFormed(Realm, input);
            WebAddress address =
                ReadUrl(text, Page.Identity.BaseAddress)
                ?? throw JsException.Type($"{doing}Failed to parse URL from {RuntimeIssues.Cut(text)}");
            if (address.Username.Length > 0 || address.Password.Length > 0)
                throw JsException.Type(
                    $"{doing}Request cannot be constructed from a URL that includes credentials: {RuntimeIssues.Cut(text)}"
                );
            request = new DomRequest(prototype, NewHeaders(HeadersGuard.Request), address);
        }
        else
        {
            request = CopyOf(given, prototype, HeadersGuard.Request);
            request.Followed = given.Signal ?? given.Followed;
        }
        JsValue body = JsValue.Undefined;
        JsValue headers = JsValue.Undefined;
        if (init is not null)
            (body, headers) = ReadInit(request, init, doing);
        if (request.Mode == "navigate")
            throw JsException.Type(
                $"{doing}Cannot construct a Request with a RequestInit whose mode member is set as 'navigate'."
            );
        if (request.Cache == "only-if-cached" && request.Mode != "same-origin")
            throw JsException.Type($"{doing}'only-if-cached' can be set only with 'same-origin' mode");
        if (request.Mode == "no-cors")
        {
            if (!CrossOriginRules.IsSafe(request.Method))
                throw JsException.Type($"{doing}'{request.Method}' is unsupported in no-cors mode.");
            request.Headers.Guard = HeadersGuard.RequestNoCors;
        }
        if (!headers.IsUndefined)
            FillHeaders(request.Headers, headers, doing);
        else if (given is not null)
            foreach ((string name, string value) in given.Headers.List)
                request.Headers.Append(name, value, doing);
        TakeBody(request, given, body, init, doing);
        return request;
    }

    private void TakeBody(DomRequest request, DomRequest? given, JsValue body, JsObject? init, string doing)
    {
        bool hasBody = !body.IsNullish || body.IsUndefined && given?.Body is not null;
        if (hasBody && request.Method is "GET" or "HEAD" && hasBody)
            throw JsException.Type($"{doing}Request with GET/HEAD method cannot have body.");
        if (!body.IsNullish)
        {
            if (body.ObjectOrNull is DomStream)
            {
                if (request.KeepsAlive)
                    throw JsException.Type($"{doing}Keepalive request cannot have a ReadableStream body.");
                if (init!.Get("duplex").IsUndefined)
                    throw JsException.Type($"{doing}The `duplex` member must be specified for a request with a streaming body");
            }
            (request.Body, string? type) = BodyOf(body);
            if (type is not null && request.Headers.Get("Content-Type") is null)
                request.Headers.Append("Content-Type", type, doing);
        }
        else if (body.IsUndefined && given?.Body is { } taken)
        {
            if (taken.IsUnusable)
                throw JsException.Type($"{doing}Cannot construct a Request with a Request object that has already been used.");
            request.Body = taken.Take();
        }
    }

    private (JsValue Body, JsValue Headers) ReadInit(DomRequest request, JsObject init, string doing)
    {
        JsValue body = init.Get("body");
        string? cache = OneOf(init, "cache", CacheModes, "RequestCache", doing);
        string? credentials = OneOf(init, "credentials", CredentialModes, "RequestCredentials", doing);
        OneOf(init, "duplex", ["half"], "RequestDuplex", doing);
        JsValue headers = init.Get("headers");
        JsValue integrity = init.Get("integrity");
        JsValue keepalive = init.Get("keepalive");
        JsValue method = init.Get("method");
        string? mode = OneOf(init, "mode", Modes, "RequestMode", doing);
        string? redirect = OneOf(init, "redirect", RedirectModes, "RequestRedirect", doing);
        JsValue referrer = init.Get("referrer");
        JsValue policy = init.Get("referrerPolicy");
        JsValue signal = init.Get("signal");
        if (init.Get("window") is { IsNullish: false })
            throw JsException.Type($"{doing}RequestInit's window is not null.");
        if (!referrer.IsUndefined)
            request.Referrer = ReferrerOf(WellFormed(Realm, referrer), doing);
        if (!policy.IsUndefined)
        {
            string name = Text(Realm, policy);
            if (name.Length > 0 && NetworkReferrerPolicies.Of(name) is null)
                throw NotOne(name, "referrerPolicy", "ReferrerPolicy", doing);
            request.ReferrerPolicy = name;
        }
        request.Mode = mode ?? request.Mode;
        request.Credentials = credentials ?? request.Credentials;
        request.Cache = cache ?? request.Cache;
        request.Redirect = redirect ?? request.Redirect;
        if (!integrity.IsUndefined)
            request.Integrity = Text(Realm, integrity);
        if (!keepalive.IsUndefined)
            request.KeepsAlive = Operations.ToBoolean(keepalive);
        if (!method.IsUndefined)
            request.Method = MethodOf(ByteText(Realm, method, doing), doing);
        if (!signal.IsUndefined)
            request.Followed = signal.IsNull
                ? null
                : signal.ObjectOrNull as DomAbortSignal
                    ?? throw JsException.Type(
                        $"{doing}Failed to read the 'signal' property from 'RequestInit': Failed to convert value to 'AbortSignal'."
                    );
        return (body, headers);
    }

    private static string MethodOf(string method, string doing)
    {
        if (!PageRequestHeaders.IsToken(method))
            throw JsException.Type($"{doing}'{RuntimeIssues.Cut(method)}' is not a valid HTTP method.");
        if (HttpPageNetwork.IsForbiddenMethod(method))
            throw JsException.Type($"{doing}'{method}' HTTP method is unsupported.");
        string upper = method.ToUpperInvariant();
        return KnownMethods.Contains(upper) ? upper : method;
    }

    // One of another origin stands for the page, as the standard has it.
    private string ReferrerOf(string text, string doing)
    {
        if (text.Length == 0)
            return "";
        WebAddress address =
            ReadUrl(text, Page.Identity.BaseAddress)
            ?? throw JsException.Type($"{doing}Referrer '{RuntimeIssues.Cut(text)}' is not a valid URL.");
        return address.Scheme == "about" && address.Path == "client" || address.Origin != Page.Identity.Origin.ToString()
            ? "about:client"
            : address.ToString();
    }

    private string? OneOf(JsObject init, string member, string[] names, string type, string doing)
    {
        if (init.Get(member) is not { IsUndefined: false } value)
            return null;
        string name = Text(Realm, value);
        return names.Contains(name) ? name : throw NotOne(name, member, type, doing);
    }

    private static JsException NotOne(string name, string member, string type, string doing) =>
        JsException.Type(
            $"{doing}Failed to read the '{member}' property from 'RequestInit': The provided value '{RuntimeIssues.Cut(name)}' is not a valid enum value of type {type}."
        );

    private void AddResponse()
    {
        JsObject p = _responsePrototype = new JsObject(Realm.ObjectPrototype);
        const string Doing = "Failed to construct 'Response': ";
        NativeFunction constructor = Interface(
            "Response",
            p,
            null,
            (_, arguments, newTarget) =>
            {
                (DomBody? body, string? type) = BodyOf(Argument(arguments, 0));
                return NewResponse(Realm.PrototypeFor(newTarget, p), body, type, Argument(arguments, 1), Doing).AsValue();
            }
        );
        Property("type", static response => response.Type);
        Property("url", static response => response.Url);
        Property("redirected", static response => response.IsRedirected);
        Property("status", static response => response.Status);
        Property("ok", static response => response.Status is >= 200 and < 300);
        Property("statusText", static response => response.StatusText);
        Property("headers", static response => response.Headers.AsValue());
        AddBody(p, "Response");
        Method(
            p,
            "clone",
            0,
            (_, self, _) =>
            {
                DomResponse response = Receiver<DomResponse>(self);
                if (response.Body?.IsUnusable == true)
                    throw JsException.Type("Failed to execute 'clone' on 'Response': Response body is already used");
                var clone = new DomResponse(_responsePrototype, NewHeaders(response.Headers.Guard))
                {
                    Type = response.Type,
                    Url = response.Url,
                    IsRedirected = response.IsRedirected,
                    Status = response.Status,
                    StatusText = response.StatusText,
                    Body = response.Body?.Clone(),
                };
                clone.Headers.Take(response.Headers.List);
                return clone.AsValue();
            }
        );
        Method(
            constructor,
            "error",
            0,
            (_, _, _) =>
                new DomResponse(_responsePrototype, NewHeaders(HeadersGuard.Immutable)) { Type = "error", Status = 0 }.AsValue()
        );
        Method(
            constructor,
            "redirect",
            1,
            (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "redirect", "Response");
                const string Doing = "Failed to execute 'redirect' on 'Response': ";
                string text = WellFormed(realm, arguments[0]);
                WebAddress to =
                    ReadUrl(text, Page.Identity.BaseAddress)
                    ?? throw JsException.Type($"{Doing}Failed to parse URL from {RuntimeIssues.Cut(text)}");
                int status = Argument(arguments, 1) is { IsUndefined: false } given
                    ? Operations.ToInt32(Operations.ToNumber(realm, given)) & 0xFFFF
                    : 302;
                if (status is not (301 or 302 or 303 or 307 or 308))
                    throw JsException.Range($"{Doing}Invalid status code");
                var response = new DomResponse(_responsePrototype, NewHeaders(HeadersGuard.Immutable)) { Status = status };
                response.Headers.Add("Location", to.ToString());
                return response.AsValue();
            }
        );
        Method(
            constructor,
            "json",
            1,
            (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "json", "Response");
                JsValue written = Realm.Stringify(realm, arguments[..1]);
                string text = written.IsUndefined
                    ? throw JsException.Type("Failed to execute 'json' on 'Response': The data is not JSON serializable")
                    : written.AsString();
                return NewResponse(
                        _responsePrototype,
                        new DomBody(this, Utf8(text)),
                        "application/json",
                        Argument(arguments, 1),
                        "Failed to execute 'json' on 'Response': "
                    )
                    .AsValue();
            }
        );

        void Property(string name, Func<DomResponse, JsValue> get) =>
            Getter(p, name, (_, self, _) => get(Receiver<DomResponse>(self)));
    }

    private DomResponse NewResponse(JsObject prototype, DomBody? body, string? type, JsValue options, string doing)
    {
        JsObject? init = Options(options, $"{doing}The provided value is not of type 'ResponseInit'.");
        JsValue headers = init?.Get("headers") ?? JsValue.Undefined;
        JsValue given = init?.Get("status") ?? JsValue.Undefined;
        int status = given.IsUndefined ? 200 : Operations.ToInt32(Operations.ToNumber(Realm, given)) & 0xFFFF;
        JsValue text = init?.Get("statusText") ?? JsValue.Undefined;
        string statusText = text.IsUndefined ? "" : ByteText(Realm, text, doing);
        if (status is < 200 or > 599)
            throw JsException.Range($"{doing}The status provided ({status}) is outside the range [200, 599].");
        if (statusText.AsSpan().ContainsAnyInRange('\0', '\b') || statusText.AsSpan().ContainsAnyInRange('\n', '\u001F'))
            throw JsException.Type($"{doing}Invalid statusText");
        var response = new DomResponse(prototype, NewHeaders(HeadersGuard.Response)) { Status = status, StatusText = statusText };
        if (!headers.IsUndefined)
            FillHeaders(response.Headers, headers, doing);
        if (body is null)
            return response;
        if (HasNoBody(status))
            throw JsException.Type($"{doing}Response with null body status cannot have body");
        response.Body = body;
        if (type is not null && response.Headers.Get("Content-Type") is null)
            response.Headers.Add("Content-Type", type);
        return response;
    }

    private static bool HasNoBody(int status) => status is 101 or 103 or 204 or 205 or 304;
}
