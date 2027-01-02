using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

internal enum XhrState
{
    Unsent,
    Opened,
    HeadersReceived,
    Loading,
    Done,
}

/// <summary>
/// An <c>XMLHttpRequest</c> (XMLHttpRequest §3), asynchronous only. A listener may open, send or abort it again: what follows
/// an event is left out then, which <see cref="_run"/> tells.
/// </summary>
internal sealed class DomXhr(JsObject prototype, DomBindings dom, ListenerTarget upload)
    : ListenerTarget(prototype),
        IScriptExchangeClient
{
    // How often a script hears of what has arrived.
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(50);

    private ScriptExchange? _exchange;
    private int _run;
    private WebAddress? _address;
    private string _method = "GET";
    private DomHeaders? _headers;
    private bool _isSent;
    private string? _signIn;
    private ReadOnlyMemory<byte>? _sentBody;

    // The bytes of an address that no network is asked for, until the task that gives them.
    private ReadOnlyMemory<byte> _ownBytes;
    private TimeSpan _sentAt;
    private double _timeout;

    // What is sent: how much, and whether its listeners heard of its end.
    private long _uploadBytes;
    private bool _isUploadHeard;
    private bool _isUploaded;
    private TimeSpan _uploadToldAt;

    // The answer: its bytes as a script read them while they came, or whole; and what a script made of them.
    private NetworkResponse? _answer;
    private byte[] _body = [];
    private Decoder? _decoder;
    private StringBuilder? _soFar;
    private int _read;
    private string? _text;
    private JsValue? _object;
    private long _arrived;
    private long _arrivedTold = -1;
    private TimeSpan _toldAt;
    private string _responseType = "";
    private string? _mimeType;

    public ListenerTarget Upload { get; } = upload;

    public XhrState State { get; private set; }

    public bool IsAsync { get; private set; } = true;

    public bool HasCredentials { get; private set; }

    public string ResponseType => _responseType;

    public double Timeout => _timeout;

    public string Address => _answer?.Address.Split('#')[0] ?? "";

    public int Status => _answer?.Status ?? 0;

    public string StatusText => _answer?.StatusText ?? "";

    private Realm Realm => dom.Realm;

    /// <param name="method">The method.</param>
    /// <param name="address">The address.</param>
    /// <param name="isAsync">Whether it is asynchronous, as any that is sent has to be.</param>
    /// <param name="signIn">The user's name and password with a colon between them, for a server that asks; null for none.</param>
    public void Open(string method, WebAddress address, bool isAsync, string? signIn)
    {
        Stop();
        _signIn = signIn;
        (_method, _address, IsAsync) = (method, address, isAsync);
        _headers = dom.NewHeaders(HeadersGuard.Request);
        Forget();
        if (State == XhrState.Opened)
            return;
        State = XhrState.Opened;
        Tell("readystatechange");
    }

    public void SetHeader(string name, string value)
    {
        const string Doing = "Failed to execute 'setRequestHeader' on 'XMLHttpRequest': ";
        if (State != XhrState.Opened || _isSent)
            throw Realm.DomException("InvalidStateError", $"{Doing}The object's state must be OPENED.");
        value = DomHeaders.Normalized(value);
        if (!PageRequestHeaders.IsToken(name))
            throw Realm.DomException("SyntaxError", $"{Doing}'{RuntimeIssues.Cut(name)}' is not a valid HTTP header field name.");
        if (value.AsSpan().ContainsAny('\0', '\r', '\n'))
            throw Realm.DomException(
                "SyntaxError",
                $"{Doing}'{RuntimeIssues.Cut(value)}' is not a valid HTTP header field value."
            );
        _headers!.Append(name, value, Doing);
    }

    public void SetCredentials(bool value)
    {
        if (State > XhrState.Opened || _isSent)
            throw Realm.DomException(
                "InvalidStateError",
                "Failed to set the 'withCredentials' property on 'XMLHttpRequest': The value may only be set if the object's state is UNSENT or OPENED."
            );
        HasCredentials = value;
    }

    public void SetTimeout(double milliseconds)
    {
        if (!IsAsync && State != XhrState.Unsent)
            throw Realm.DomException(
                "InvalidAccessError",
                "Failed to set the 'timeout' property on 'XMLHttpRequest': Timeouts cannot be set for synchronous requests made from a document."
            );
        _timeout = milliseconds;
        if (_exchange is not null)
            _exchange.TimesOutAt = milliseconds > 0 ? _sentAt + TimeSpan.FromMilliseconds(milliseconds) : null;
    }

    public void SetResponseType(string type)
    {
        if (State >= XhrState.Loading)
            throw Realm.DomException(
                "InvalidStateError",
                "Failed to set the 'responseType' property on 'XMLHttpRequest': The response type cannot be set if the object's state is LOADING or DONE."
            );
        if (!IsAsync && State != XhrState.Unsent)
            throw Realm.DomException(
                "InvalidAccessError",
                "Failed to set the 'responseType' property on 'XMLHttpRequest': The response type cannot be changed for synchronous requests made from a document."
            );
        _responseType = type;
    }

    public void OverrideMimeType(string type)
    {
        if (State >= XhrState.Loading)
            throw Realm.DomException(
                "InvalidStateError",
                "Failed to execute 'overrideMimeType' on 'XMLHttpRequest': MimeType cannot be overridden when the state is LOADING or DONE."
            );
        _mimeType = PageMediaType.Parse(type).Type is null ? "application/octet-stream" : type;
    }

    public void Send(JsValue given)
    {
        const string Doing = "Failed to execute 'send' on 'XMLHttpRequest': ";
        // First of all, since a script's own text may open, send or end this very object.
        bool isText = !given.IsNullish && !IsBody(given);
        if (isText)
            given = DomBindings.WellFormed(Realm, given);
        if (State != XhrState.Opened || _isSent)
            throw Realm.DomException("InvalidStateError", $"{Doing}The object's state must be OPENED.");
        WebAddress address = _address!;
        if (!IsAsync)
        {
            dom.Page.Report(
                PageIssueKind.Network,
                ScriptRequests.Refusal(address, "a synchronous request would stop the page, which none may here.")
            );
            State = XhrState.Done;
            throw Realm.DomException("NetworkError", $"{Doing}Failed to load '{RuntimeIssues.Cut(address.ToString())}'.");
        }
        ReadOnlyMemory<byte>? body = null;
        if (_method is not ("GET" or "HEAD") && !given.IsNullish)
            body = BodyOf(given, isText);
        _isSent = true;
        _uploadBytes = body?.Length ?? 0;
        _isUploaded = body is null;
        _isUploadHeard = Upload.Listeners.HasAny;
        _uploadToldAt = _toldAt = TimeSpan.MinValue;
        int run = ++_run;
        TellProgress("loadstart", 0, 0);
        if (!_isUploaded && _isUploadHeard && run == _run)
            TellUpload("loadstart", 0, _uploadBytes);
        if (run != _run || State != XhrState.Opened || !_isSent)
            return;
        _sentAt = dom.Page.Now;
        _sentBody = body;
        HeldLoad held = dom.HoldConnection(address);
        if (held.Refusal is not null || DomBindings.IsAskedOfNetwork(address))
        {
            SendNow(held);
            return;
        }
        string? reason = "too many requests wait.";
        NetworkResponse? own = dom.HasRoomForTask ? dom.OwnAnswer(address, _method, _headers!, out _ownBytes, out reason) : null;
        if (own is null)
            dom.Page.Report(PageIssueKind.Network, ScriptRequests.Refusal(address, reason));
        dom.QueueTask(
            () =>
            {
                if (own is null)
                    FailIn(run, "error");
                else if (run == _run)
                    AnswerOwn(own);
            },
            this
        );
    }

    private void SendNow(HeldLoad held)
    {
        int run = _run;
        if (held.Refusal is { } refusal)
        {
            _exchange = null;
            dom.Page.Report(PageIssueKind.Network, ScriptRequests.Refusal(held.Address, refusal));
            dom.QueueTask(() => FailIn(run, "error"), this);
            return;
        }
        _exchange = dom.Page.Requests!.Send(
            exchange => RequestOf(held, _sentBody, exchange),
            this,
            _timeout > 0 ? _sentAt + TimeSpan.FromMilliseconds(_timeout) - dom.Page.Now : null,
            tellsProgress: true
        );
        if (_exchange is null)
            dom.QueueTask(() => FailIn(run, "error"), this);
    }

    // A server of the page's own origin asks for the name and the password that the script gave to open(): it gets them once.
    private bool AnswersChallenge(NetworkResponse response)
    {
        if (
            response.Status != 401
            || _signIn is not { } signIn
            || _headers!.Get("Authorization") is not null
            || !WebOrigin.Of(response.Address).Equals(dom.Page.Identity.Origin)
            || response.Header("WWW-Authenticate") is not { } challenge
            || !challenge.TrimStart().StartsWith("Basic", StringComparison.OrdinalIgnoreCase)
        )
            return false;
        _signIn = null;
        _headers.Take([new("Authorization", "Basic " + Convert.ToBase64String(DomBindings.Utf8(signIn)))]);
        _exchange?.Cancel();
        SendNow(dom.HoldConnection(_address!));
        return true;
    }

    public void Abort()
    {
        _exchange?.Cancel();
        _exchange = null;
        if (State == XhrState.Opened && _isSent || State is XhrState.HeadersReceived or XhrState.Loading)
        {
            int run = ++_run;
            Fail(run, "abort");
            if (run != _run)
                return;
        }
        else if (!_isSent)
            _run++;
        if (State == XhrState.Done)
        {
            State = XhrState.Unsent;
            Forget();
        }
    }

    public string? Header(string name) => Headers().Get(name);

    public string AllHeaders()
    {
        var all = new StringBuilder();
        foreach ((string name, string value) in Headers().Sorted())
        {
            Heap.Allocate(2L * (name.Length + value.Length + 4));
            all.Append(name).Append(": ").Append(value).Append("\r\n");
        }
        return all.ToString();
    }

    public string ResponseText()
    {
        if (_responseType is not ("" or "text"))
            throw Realm.DomException(
                "InvalidStateError",
                $"Failed to read the 'responseText' property from 'XMLHttpRequest': The value is only accessible if the object's 'responseType' is '' or 'text' (was '{_responseType}')."
            );
        return TextNow();
    }

    public JsValue Response()
    {
        if (_responseType is "" or "text")
            return TextNow();
        if (State != XhrState.Done || _answer is null)
            return JsValue.Null;
        if (_object is { } made)
            return made;
        JsValue response = _responseType switch
        {
            "json" => Json(),
            "document" => DocumentOf(_answer),
            "blob" => dom.NewBlob(_body, _mimeType ?? _answer.Header("Content-Type") ?? _answer.MediaType ?? "text/xml"),
            _ => Realm.NewBuffer(DomBindings.Copy(_body)).AsValue(),
        };
        _object = response;
        return response;
    }

    public JsValue ResponseXml()
    {
        if (_responseType is not ("" or "document"))
            throw Realm.DomException(
                "InvalidStateError",
                $"Failed to read the 'responseXML' property from 'XMLHttpRequest': The value is only accessible if the object's 'responseType' is '' or 'document' (was '{_responseType}')."
            );
        if (State != XhrState.Done || _answer is null)
            return JsValue.Null;
        if (_object is not { } made)
            _object = made = DocumentOf(_answer);
        return made;
    }

    // XHR §3.7.5: markup of another type makes no document, and HTML only when the script asked for a document.
    private JsValue DocumentOf(NetworkResponse answer)
    {
        string type = DomBindings.EssenceOf(_mimeType ?? answer.Header("Content-Type") ?? answer.MediaType ?? "text/xml");
        bool isXml = type is "text/xml" or "application/xml" || type.EndsWith("+xml", StringComparison.Ordinal);
        if (_body.Length == 0 || !isXml && (type != "text/html" || _responseType.Length == 0))
            return JsValue.Null;
        var kind = new InertDocument(type, Address);
        HtmlDocument document = dom.ParseDocument(TextNow(), kind, out bool isWhole);
        return isWhole ? dom.Wrap(document) : JsValue.Null;
    }

    // What the network tells.

    public void Sent(long bytes)
    {
        if (_isUploaded || !_isUploadHeard || bytes >= _uploadBytes)
            return;
        TimeSpan now = dom.Page.Now;
        if (_uploadToldAt != TimeSpan.MinValue && now - _uploadToldAt < ProgressInterval)
            return;
        _uploadToldAt = now;
        TellUpload("progress", bytes, _uploadBytes);
    }

    public void Answered(NetworkResponse response)
    {
        if (AnswersChallenge(response))
            return;
        int run = _run;
        if (!_isUploaded)
        {
            _isUploaded = true;
            foreach (string type in _isUploadHeard ? new[] { "progress", "load", "loadend" } : [])
            {
                TellUpload(type, _uploadBytes, _uploadBytes);
                if (run != _run)
                    return;
            }
        }
        _answer = response;
        State = XhrState.HeadersReceived;
        _exchange?.ReadWhole();
        Tell("readystatechange");
    }

    public void Arrived(long bytes)
    {
        _arrived = bytes;
        TimeSpan now = dom.Page.Now;
        if (_toldAt != TimeSpan.MinValue && now - _toldAt < ProgressInterval)
            return;
        _toldAt = now;
        int run = _run;
        State = XhrState.Loading;
        Tell("readystatechange");
        if (run == _run)
            TellArrived();
    }

    public void Read(byte[] part) { }

    public void Ended(byte[] rest)
    {
        int run = _run;
        (_exchange, _sentBody, _ownBytes) = (null, null, default);
        dom.RunTask(() => Heap.Allocate(Heap.HeaderBytes + rest.Length));
        if (run != _run)
            return;
        (_body, _arrived) = (rest, rest.Length);
        if (_arrived > 0 && _arrivedTold != _arrived)
        {
            if (State == XhrState.HeadersReceived)
            {
                State = XhrState.Loading;
                Tell("readystatechange");
                if (run != _run)
                    return;
            }
            TellArrived();
            if (run != _run)
                return;
        }
        (State, _isSent) = (XhrState.Done, false);
        Tell("readystatechange");
        if (run == _run)
            TellProgress("load", _arrived, Length);
        if (run == _run)
            TellProgress("loadend", _arrived, Length);
    }

    public void Failed() => FailIn(_run, "error");

    public void TimedOut() => FailIn(_run, "timeout");

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes + 2L * (_soFar?.Capacity ?? 0));
        DomBindings.TraceBytes(tracer, _body);
        DomBindings.TraceBytes(tracer, _sentBody ?? default);
        DomBindings.TraceBytes(tracer, _ownBytes);
        DomBindings.TraceAddress(tracer, _address);
        tracer.VisitReference(_text);
        tracer.Visit(Upload);
        tracer.Visit(_headers);
        if (_object is { } made)
            tracer.Visit(made);
    }

    private NetworkRequest RequestOf(HeldLoad held, ReadOnlyMemory<byte>? body, ScriptExchange exchange) =>
        new()
        {
            Address = held.Address.ToString(),
            Destination = NetworkDestination.Fetch,
            Initiator = dom.Page.Identity.Initiator,
            Method = _method,
            Headers = [.. _headers!.List],
            Body = body ?? (_method is "POST" or "PUT" ? ReadOnlyMemory<byte>.Empty : (ReadOnlyMemory<byte>?)null),
            BodySent = body is null ? null : exchange.BodySent,
            Referrer = dom.OwnReferrer,
            ReferrerPolicy = dom.PagePolicy,
            Mode = NetworkMode.Cors,
            MayRedirectTo = held.MayRedirectTo,
            Upgraded = held.Upgraded,
            Credentials = HasCredentials ? NetworkCredentials.Include : NetworkCredentials.SameOrigin,
            // What a page hears of its upload tells how far another server took it.
            AsksFirst = _isUploadHeard,
        };

    // What is sent as it is, and not as the text that a script's object gives.
    private static bool IsBody(JsValue given) =>
        given.ObjectOrNull
            is DomBlob
                or DomFormData
                or DomSearchParams
                or JsArrayBuffer
                or JsBufferView
                or DomNode { Node: HtmlDocument };

    // Runs no script.
    private ReadOnlyMemory<byte> BodyOf(JsValue given, bool isText)
    {
        string? type;
        ReadOnlyMemory<byte> bytes;
        if ((given.ObjectOrNull as DomNode)?.Node is HtmlDocument document)
        {
            isText = true;
            (bytes, type) = document.Inert is { IsHtml: false }
                ? (DomBindings.Utf8(XmlMarkup.Outer(document)), "application/xml;charset=UTF-8")
                : (
                    DomBindings.Utf8(document.DocumentElement is { } root ? DomMarkup.Outer(root) : ""),
                    "text/html;charset=UTF-8"
                );
        }
        else
        {
            (DomBody? body, type) = dom.BodyOf(given);
            bytes = body!.Bytes ?? default;
        }
        if (_headers!.Get("Content-Type") is not { } own)
        {
            if (type is not null)
                _headers.Add("Content-Type", type);
        }
        // Text goes out as UTF-8, whatever the script says of it.
        else if (
            isText
            && PageMediaType.Parse(own) is { Type: { } essence, Charset: { } charset }
            && !charset.Equals("UTF-8", StringComparison.OrdinalIgnoreCase)
        )
            _headers.Set("Content-Type", $"{essence};charset=UTF-8", "");
        return bytes;
    }

    private void AnswerOwn(NetworkResponse own)
    {
        int run = _run;
        ReadOnlyMemory<byte> bytes = _ownBytes;
        Answered(own);
        if (run == _run)
            Ended(bytes.ToArray());
    }

    private DomHeaders Headers()
    {
        DomHeaders headers = dom.NewHeaders(HeadersGuard.None);
        if (_answer is not null)
            headers.Take(DomBindings.ReadableHeaders(_answer));
        return headers;
    }

    private JsValue Json()
    {
        if (_body.Length == 0)
            return JsValue.Null;
        try
        {
            return new JsonParser(Realm, DomBindings.TextOf(_body)).Parse();
        }
        catch (JsException)
        {
            return JsValue.Null;
        }
    }

    private string? Charset => (_mimeType is null ? null : PageMediaType.Parse(_mimeType).Charset) ?? _answer?.Charset;

    private string TextNow()
    {
        if (State == XhrState.Done && _answer is not null)
        {
            if (_text is null)
            {
                DomBindings.Charge(_body.Length);
                _text = WebTextDecoder.Decode(_body, Charset, Encoding.UTF8);
            }
            return _text;
        }
        if (State != XhrState.Loading)
            return "";
        byte[] more = _exchange is { } exchange ? exchange.Peek(_read) : _body[Math.Min(_read, _body.Length)..];
        if (_decoder is null)
        {
            // The start of a mark that names the encoding.
            if (more is [] or [0xEF or 0xFE or 0xFF] or [0xEF, 0xBB])
                return "";
            _decoder = (WebTextDecoder.Choose(more, Charset) ?? Encoding.UTF8).GetDecoder();
            _soFar = new StringBuilder();
        }
        if (more.Length > 0)
        {
            Heap.Step(1 + more.Length / 1024);
            Heap.Allocate(2 * Heap.StringBytes(more.Length));
            char[] text = new char[_decoder.GetCharCount(more, flush: false)];
            int length = _decoder.GetChars(more, text, flush: false);
            int start = _read == 0 && length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            _soFar!.Append(text, start, length - start);
            _read += more.Length;
            _text = null;
        }
        if (_text is null)
        {
            Heap.Allocate(Heap.StringBytes(_soFar!.Length));
            _text = _soFar.ToString();
        }
        return _text;
    }

    // The bytes the server says there are; one that packs them says another number.
    private long Length =>
        _answer?.Header("Content-Encoding") is null && _answer?.Length is { } length && length >= _arrived ? length : 0;

    private void FailIn(int run, string type)
    {
        if (run == _run)
            Fail(run, type);
    }

    // The standard's request error steps.
    private void Fail(int run, string type)
    {
        (_exchange, State, _isSent) = (null, XhrState.Done, false);
        Forget();
        Tell("readystatechange");
        if (!_isUploaded && run == _run)
        {
            _isUploaded = true;
            if (_isUploadHeard)
            {
                TellUpload(type, 0, 0);
                if (run == _run)
                    TellUpload("loadend", 0, 0);
            }
        }
        if (run == _run)
            TellProgress(type, 0, 0);
        if (run == _run)
            TellProgress("loadend", 0, 0);
    }

    private void Stop()
    {
        _run++;
        _exchange?.Cancel();
        (_exchange, _isSent) = (null, false);
    }

    private void Forget()
    {
        (_sentBody, _ownBytes) = (null, default);
        (_answer, _body, _text, _object, _decoder, _soFar, _read) = (null, [], null, null, null, null, 0);
        (_arrived, _arrivedTold) = (0, -1);
    }

    private void TellArrived()
    {
        _arrivedTold = _arrived;
        TellProgress("progress", _arrived, Length);
    }

    private void Tell(string type) =>
        dom.Dispatch(dom.Make(EventInterface.Event, type, bubbles: false, cancelable: false, trusted: true), null, this);

    private void TellProgress(string type, long loaded, long total) =>
        dom.Dispatch(dom.Progress(type, loaded, total), null, this);

    private void TellUpload(string type, long loaded, long total) =>
        dom.Dispatch(dom.Progress(type, loaded, total), null, Upload);
}
