using System.Globalization;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// fetch and navigator.sendBeacon.
internal sealed partial class DomBindings
{
    private static readonly string[] Conditions =
    [
        "If-Modified-Since",
        "If-None-Match",
        "If-Unmodified-Since",
        "If-Match",
        "If-Range",
    ];

    private void AddFetch()
    {
        Method(
            Realm.GlobalObject,
            "fetch",
            1,
            static (realm, _, arguments) =>
            {
                JsValue[] given = [.. arguments];
                DomBindings dom = Of(realm);
                return dom.Promised(promise => dom.Fetch(promise, given));
            }
        );
        Method(
            (JsObject)Realm.GlobalObject.Get("navigator").AsObject.Prototype!,
            "sendBeacon",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "sendBeacon", "Navigator");
                return Of(realm).SendBeacon(WellFormed(realm, arguments[0]), Argument(arguments, 1));
            }
        );
    }

    private void Fetch(JsPromise promise, JsValue[] arguments)
    {
        const string Doing = "Failed to execute 'fetch' on 'Window': ";
        RequireArguments(arguments, 1, "fetch", "Window");
        DomRequest request = NewRequest(_requestPrototype, arguments[0], Argument(arguments, 1), Doing);
        var call = new FetchCall(this, promise, request);
        DomAbortSignal? signal = request.Followed;
        if (signal?.IsAborted == true)
        {
            // A body that a script streams is ended too.
            if (request.Body is { } unsent && unsent.Bytes is null && !unsent.IsLocked)
                unsent.Stream.Cancel(signal.Reason);
            throw new JsException(signal.Reason);
        }
        call.Follow(signal);
        if (request.Body is { } body)
            // Read whole also where a script streams it: servers take no request without a length from a page.
            body.ReadAll(
                bytes => call.Start(bytes),
                error => call.Refuse(request.Address, "the script's stream for its body failed.", error),
                call
            );
        else
            call.Start(null);
    }

    /// <summary>What the network is to do for a script's request.</summary>
    private NetworkRequest NetworkRequestOf(DomRequest request, ReadOnlyMemory<byte>? body, HeldLoad held) =>
        new()
        {
            Address = held.Address.ToString(),
            Destination = NetworkDestination.Fetch,
            Initiator = Page.Identity.Initiator,
            Method = request.Method,
            Headers = [.. request.Headers.List],
            Body = body ?? (request.Method is "POST" or "PUT" ? ReadOnlyMemory<byte>.Empty : (ReadOnlyMemory<byte>?)null),
            Referrer = request.Referrer switch
            {
                "about:client" => OwnReferrer,
                "" => null,
                var other => other,
            },
            ReferrerPolicy =
                request.ReferrerPolicy.Length > 0 ? NetworkReferrerPolicies.Of(request.ReferrerPolicy)!.Value : PagePolicy,
            Mode = request.Mode switch
            {
                "no-cors" => NetworkMode.NoCors,
                "same-origin" => NetworkMode.SameOrigin,
                _ => NetworkMode.Cors,
            },
            Credentials = request.Credentials switch
            {
                "include" => NetworkCredentials.Include,
                "omit" => NetworkCredentials.Omit,
                _ => NetworkCredentials.SameOrigin,
            },
            Redirect = request.Redirect switch
            {
                "error" => NetworkRedirect.Error,
                "manual" => NetworkRedirect.Manual,
                _ => NetworkRedirect.Follow,
            },
            MayRedirectTo = held.MayRedirectTo,
            Upgraded = held.Upgraded,
            CacheMode = request.Cache switch
            {
                "no-store" => NetworkCacheMode.NoStore,
                "reload" => NetworkCacheMode.Reload,
                "no-cache" => NetworkCacheMode.Revalidate,
                "force-cache" => NetworkCacheMode.PreferKept,
                "only-if-cached" => NetworkCacheMode.OnlyKept,
                // A script that asks with a condition of its own is given the server's answer to it.
                _ when Conditions.Any(name => request.Headers.Get(name) is not null) => NetworkCacheMode.NoStore,
                _ => NetworkCacheMode.Default,
            },
        };

    // The network shortens it for each server by the policy.
    internal string? OwnReferrer => Page.Identity.ReferrerTo(Page.Identity.Address, ReferrerPolicy.Default);

    internal NetworkReferrerPolicy PagePolicy =>
        Page.Identity.ReferrerPolicy switch
        {
            ReferrerPolicy.None => NetworkReferrerPolicy.NoReferrer,
            ReferrerPolicy.SameOrigin => NetworkReferrerPolicy.SameOrigin,
            ReferrerPolicy.Origin => NetworkReferrerPolicy.StrictOrigin,
            ReferrerPolicy.OriginWhenCrossOrigin => NetworkReferrerPolicy.OriginWhenCrossOrigin,
            _ => NetworkReferrerPolicy.StrictOriginWhenCrossOrigin,
        };

    /// <summary>Asks the page's policies about an address that a script asks now, and tells of what goes against them.</summary>
    internal HeldLoad HoldConnection(WebAddress address) =>
        Page.Identity.Guard is { } guard
            ? guard.Hold(guard.GateNow(PolicyDirective.Connect), address)
            : new HeldLoad(address, null, null, null);

    private bool SendBeacon(string text, JsValue data)
    {
        const string Doing = "Failed to execute 'sendBeacon' on 'Navigator': ";
        WebAddress address =
            ReadUrl(text, Page.Identity.BaseAddress)
            ?? throw JsException.Type($"{Doing}The URL argument is ill-formed or unsupported.");
        if (address.Scheme is not ("http" or "https"))
            throw JsException.Type($"{Doing}Beacons are only supported over HTTP(S).");
        if (data.ObjectOrNull is DomStream)
            throw JsException.Type($"{Doing}sendBeacon cannot have a ReadableStream body.");
        (DomBody? body, string? type) = BodyOf(data);
        ReadOnlyMemory<byte> bytes = body?.Bytes ?? default;
        var request = new DomRequest(_requestPrototype, NewHeaders(HeadersGuard.Request), address)
        {
            Method = "POST",
            Credentials = "include",
            // One whose type a form could not send needs the server's word first.
            Mode = type is null || CrossOriginRules.IsSafe("Content-Type", type) ? "no-cors" : "cors",
            KeepsAlive = true,
        };
        if (type is not null)
            request.Headers.Add("Content-Type", type);
        HeldLoad held = HoldConnection(address);
        if (held.Refusal is { } refusal)
        {
            // As a server that is not there: the script is not told.
            Page.Report(PageIssueKind.Network, ScriptRequests.Refusal(address, refusal));
            return true;
        }
        ScriptRequests requests = Page.Requests!;
        return requests.MayOutlive(bytes.Length)
            && requests.Send(_ => NetworkRequestOf(request, bytes, held), new Beacon(), outlivesPage: true) is not null;
    }

    /// <summary>
    /// Answers a request for an address that no network is asked for: <c>data:</c>, the page's own <c>blob:</c>, of which a
    /// <c>Range</c> header takes a part; null with a reason for any other.
    /// </summary>
    internal NetworkResponse? OwnAnswer(
        WebAddress address,
        string method,
        DomHeaders headers,
        out ReadOnlyMemory<byte> bytes,
        out string? reason
    )
    {
        bytes = default;
        reason = null;
        if (address.Scheme == "data")
        {
            string text = (address with { Fragment = null }).ToString();
            Heap.StepText(text.Length);
            Heap.Allocate(4L * text.Length);
            ResourceLoadResult read = DataUri.Decode(text, MaxBodyBytes);
            if (read.Failure == ResourceFailure.None)
            {
                bytes = read.Content;
                return Answer(200, read.MediaType, []);
            }
            reason = read.Reason;
        }
        else if (address.Scheme == "blob")
        {
            if (method != "GET")
                reason = "a blob: address is only read with GET.";
            else if (ObjectAt((address with { Fragment = null }).ToString()) is { } blob)
            {
                bytes = blob.Content;
                int whole = bytes.Length;
                if (headers.Get("Range") is not { } range)
                    return Answer(200, blob.MediaType, [new("Content-Length", Number(whole))]);
                if (ByteRange.Of(range, whole) is { } part)
                {
                    bytes = bytes.Slice(part.Start, part.Length);
                    return Answer(
                        206,
                        blob.MediaType,
                        [
                            new("Content-Length", Number(part.Length)),
                            new("Content-Range", $"bytes {part.Start}-{part.Start + part.Length - 1}/{whole}"),
                        ]
                    );
                }
                reason = "the object has no such range of bytes.";
            }
            else
                reason = "the page has no such object.";
        }
        else
            reason = $"scripts ask for no address of the kind \"{address.Scheme}\".";
        return null;

        static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

        NetworkResponse Answer(int status, string? type, NetworkHeader[] more)
        {
            (string? mediaType, string? charset) = PageMediaType.Parse(type ?? "");
            return new NetworkResponse((address with { Fragment = null }).ToString(), status, Stream.Null)
            {
                StatusText = status == 206 ? "Partial Content" : "OK",
                MediaType = mediaType,
                Charset = charset,
                Headers = [new("Content-Type", type ?? ""), .. more],
            };
        }
    }

    internal static bool IsAskedOfNetwork(WebAddress address) => address.Scheme is "http" or "https";

    private JsValue FetchFailed(string message = "Failed to fetch") => Realm.Materialize(JsException.Type(message));

    // Nobody hears how it went.
    private sealed class Beacon : IScriptExchangeClient
    {
        public void Sent(long bytes) { }

        public void Answered(NetworkResponse response) { }

        public void Arrived(long bytes) { }

        public void Read(byte[] part) { }

        public void Ended(byte[] rest) { }

        public void Failed() { }

        public void TimedOut() { }
    }

    /// <summary>One call of fetch: its promise, then the body of its answer.</summary>
    private sealed class FetchCall(DomBindings dom, JsPromise promise, DomRequest request)
        : HeapItem(2 * Heap.ObjectBytes),
            IScriptExchangeClient,
            IBodySource
    {
        private ScriptExchange? _exchange;
        private LinkedListNode<(Action Run, HeapItem Held)>? _step;
        private NetworkResponse? _head;
        private bool _isSettled;

        // The body: what waits for all of it, the stream that waits for some, and what came before either asked.
        private Action<ReadOnlyMemory<byte>>? _done;
        private Action<JsValue>? _failed;
        private HeapItem? _reader;
        private DomStream? _stream;
        private byte[]? _rest;
        private JsValue? _error;

        ~FetchCall() => _exchange?.Abandon();

        public void Follow(DomAbortSignal? signal)
        {
            if (signal is not null)
                _step = signal.Follow(() => Abort(signal.Reason), this);
        }

        public void Start(ReadOnlyMemory<byte>? body)
        {
            // Aborted while a script's stream was read.
            if (_isSettled)
                return;
            HeldLoad held = dom.HoldConnection(request.Address);
            WebAddress address = held.Address;
            if (held.Refusal is { } refusal)
            {
                Refuse(address, refusal, dom.FetchFailed());
                return;
            }
            if (!IsAskedOfNetwork(address))
            {
                if (
                    dom.OwnAnswer(address, request.Method, request.Headers, out ReadOnlyMemory<byte> bytes, out string? reason) is
                    { } own
                )
                    AnswerOwn(address, own, bytes);
                else
                    Refuse(address, reason!, dom.FetchFailed());
                return;
            }
            ScriptRequests requests = dom.Page.Requests!;
            if (request.KeepsAlive && !requests.MayOutlive(body?.Length ?? 0))
            {
                Refuse(
                    address,
                    "there are too many requests that are to outlive the page, or they have more than 64 KiB.",
                    dom.FetchFailed()
                );
                return;
            }
            _exchange = requests.Send(_ => dom.NetworkRequestOf(request, body, held), this, outlivesPage: request.KeepsAlive);
            if (_exchange is null)
                Reject(dom.FetchFailed());
        }

        public void Refuse(WebAddress address, string reason, JsValue error)
        {
            if (_isSettled)
                return;
            dom.Page.Report(PageIssueKind.Network, ScriptRequests.Refusal(address, reason));
            Reject(error);
        }

        public void Sent(long bytes) { }

        public void Arrived(long bytes) { }

        public void TimedOut() { }

        public void Answered(NetworkResponse response)
        {
            _head = response;
            // One whose bytes are to be checked is answered once they are.
            if (request.Integrity.Length > 0)
                _exchange!.ReadWhole();
            else
                dom.RunTask(() => Resolve(response, new DomBody(dom, this)));
        }

        public void Read(byte[] part) => dom.RunTask(() => Give(part, isEnd: false));

        public void Ended(byte[] rest)
        {
            if (!_isSettled)
            {
                dom.RunTask(() =>
                {
                    if (_head!.Type != NetworkResponseType.Opaque && SubresourceIntegrity.Matches(request.Integrity, rest))
                        Resolve(_head, new DomBody(dom, rest));
                    else
                        Refuse(request.Address, "it has not the bytes that the script expects.", dom.FetchFailed());
                });
                return;
            }
            End();
            _rest = rest;
            if (_done is { } done)
                dom.RunTask(() =>
                {
                    Heap.Allocate(rest.Length);
                    done(rest);
                });
            else if (_stream is not null)
                dom.RunTask(() => Give(rest, isEnd: true));
        }

        public void Failed() => dom.RunTask(() => Break(dom.FetchFailed(_isSettled ? "network error" : "Failed to fetch")));

        // The body.

        public void ReadAll(Action<ReadOnlyMemory<byte>> done, Action<JsValue> failed, HeapItem held)
        {
            if (_error is { } error)
                failed(error);
            else if (_rest is { } rest)
                done(rest);
            else
            {
                (_done, _failed, _reader) = (done, failed, held);
                _exchange!.ReadWhole();
            }
        }

        public void Pull(DomStream stream)
        {
            _stream = stream;
            if (_error is { } error)
                stream.Fail(error);
            else if (_rest is { } rest)
                Give(rest, isEnd: true);
            else
                _exchange!.ReadPart();
        }

        public void Cancel()
        {
            _exchange?.Cancel();
            End();
        }

        void IBodySource.Trace(HeapTracer tracer) => tracer.Visit(this);

        internal override void Trace(HeapTracer tracer)
        {
            tracer.Add(2 * Heap.ObjectBytes + (_rest?.Length ?? 0));
            tracer.Visit(_stream);
            tracer.Visit(_reader);
            tracer.Visit(promise);
            tracer.Visit(request);
            if (_error is { } error)
                tracer.Visit(error);
        }

        private void Give(byte[] part, bool isEnd)
        {
            if (_stream is not { } stream)
                return;
            if (part.Length > 0)
            {
                Heap.Allocate(Heap.HeaderBytes + part.Length);
                stream.Enqueue(NewBytes(dom.Realm, part).AsValue());
            }
            if (isEnd)
                stream.Close();
        }

        private void AnswerOwn(WebAddress address, NetworkResponse own, ReadOnlyMemory<byte> bytes)
        {
            if (request.Integrity.Length > 0 && !SubresourceIntegrity.Matches(request.Integrity, bytes.Span))
            {
                Refuse(address, "it has not the bytes that the script expects.", dom.FetchFailed());
                return;
            }
            var response = new DomResponse(dom._responsePrototype, dom.NewHeaders(HeadersGuard.Immutable))
            {
                Type = "basic",
                Url = own.Address,
                Status = own.Status,
                StatusText = own.StatusText,
                Body = new DomBody(dom, bytes),
            };
            response.Headers.Take(own.Headers);
            End();
            _isSettled = true;
            dom.Realm.ResolvePromise(promise, response.AsValue());
        }

        private void Resolve(NetworkResponse answer, DomBody body)
        {
            bool isHidden = answer.Type is NetworkResponseType.Opaque or NetworkResponseType.OpaqueRedirect;
            bool isEmpty = isHidden || request.Method == "HEAD" || HasNoBody(answer.Status);
            var response = new DomResponse(dom._responsePrototype, dom.NewHeaders(HeadersGuard.Immutable))
            {
                Type = answer.Type switch
                {
                    NetworkResponseType.Cors => "cors",
                    NetworkResponseType.Opaque => "opaque",
                    NetworkResponseType.OpaqueRedirect => "opaqueredirect",
                    _ => "basic",
                },
                Url = answer.Type == NetworkResponseType.Opaque ? "" : answer.Address.Split('#')[0],
                IsRedirected = !isHidden && answer.IsRedirected,
                Status = isHidden ? 0 : answer.Status,
                StatusText = isHidden ? "" : answer.StatusText,
                Body = isEmpty ? null : body,
            };
            if (!isHidden)
                response.Headers.Take(ReadableHeaders(answer));
            _isSettled = true;
            if (isEmpty)
                Cancel();
            dom.Realm.ResolvePromise(promise, response.AsValue());
        }

        private void Reject(JsValue error)
        {
            End();
            _isSettled = true;
            dom.Realm.RejectPromise(promise, error);
        }

        // The answer or its body ends with an error.
        private void Break(JsValue error)
        {
            if (!_isSettled)
            {
                Reject(error);
                return;
            }
            End();
            if (_rest is not null || _error is not null)
                return;
            _error = error;
            _failed?.Invoke(error);
            _stream?.Fail(error);
        }

        private void Abort(JsValue reason)
        {
            _exchange?.Cancel();
            Break(reason);
        }

        private void End()
        {
            if (_step is not null)
                request.Followed?.Leave(_step);
            _step = null;
        }
    }

    /// <summary>The headers of an answer that a script may read: never the cookies.</summary>
    internal static IEnumerable<NetworkHeader> ReadableHeaders(NetworkResponse answer) =>
        answer.Headers.Where(static header =>
            !header.Name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
            && !header.Name.Equals("Set-Cookie2", StringComparison.OrdinalIgnoreCase)
        );
}
