using System.Buffers;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>Where the bytes of an answer come from while the network still sends them.</summary>
internal interface IBodySource
{
    /// <summary>Reads what is left of the body, for one reader; <paramref name="held"/> is what the two calls hold.</summary>
    void ReadAll(Action<ReadOnlyMemory<byte>> done, Action<JsValue> failed, HeapItem held);

    /// <summary>Gives the stream a chunk or its end, now or later.</summary>
    void Pull(DomStream stream);

    void Cancel();

    void Trace(HeapTracer tracer);
}

/// <summary>
/// The body of a request or an answer (Fetch §5.2): bytes that are there, a source that still gives some, or a stream, which
/// the first two become when a script asks for one.
/// </summary>
internal sealed class DomBody
{
    private readonly DomBindings _dom;
    private ReadOnlyMemory<byte> _bytes;
    private IBodySource? _source;
    private DomStream? _stream;
    private bool _isUsed;

    public DomBody(DomBindings dom, ReadOnlyMemory<byte> bytes) => (_dom, _bytes) = (dom, bytes);

    public DomBody(DomBindings dom, IBodySource source) => (_dom, _source) = (dom, source);

    public DomBody(DomBindings dom, DomStream stream) => (_dom, _stream) = (dom, stream);

    public bool IsUsed => _stream?.IsDisturbed ?? _isUsed;

    public bool IsLocked => _stream?.IsLocked ?? false;

    public bool IsUnusable => IsUsed || IsLocked;

    /// <summary>The bytes when they are there and nobody has read them; null for a body that comes from elsewhere.</summary>
    public ReadOnlyMemory<byte>? Bytes => _stream is null && _source is null ? _bytes : (ReadOnlyMemory<byte>?)null;

    public DomStream Stream
    {
        get
        {
            if (_stream is not null)
                return _stream;
            DomStream stream = _stream = _dom.NewByteStream(0);
            StreamSource source = _source is { } network ? new SourceOfBody(network) : new BytesSource(_dom, _bytes);
            if (_isUsed)
            {
                stream.Close();
                stream.Cancel(JsValue.Undefined);
            }
            else
                stream.Start(source);
            (_source, _bytes) = (null, default);
            return stream;
        }
    }

    /// <summary>Moves the body to another request; this one is used up.</summary>
    public DomBody Take()
    {
        var taken = new DomBody(_dom, _bytes) { _source = _source, _stream = _stream };
        (_source, _bytes, _isUsed, _stream) = (null, default, true, null);
        return taken;
    }

    /// <summary>Splits the body: both this one and the one it gives have all of it.</summary>
    public DomBody Clone()
    {
        if (Bytes is { } bytes)
            return new DomBody(_dom, bytes);
        (DomStream first, DomStream second) = new StreamTee(_dom, Stream, copies: true).Branches;
        _stream = first;
        return new DomBody(_dom, second);
    }

    /// <summary>Reads all of it, for one of two calls, which hold <paramref name="held"/>.</summary>
    public void ReadAll(Action<ReadOnlyMemory<byte>> done, Action<JsValue> failed, HeapItem held)
    {
        if (_stream is { } stream)
        {
            var reading = new ReadingAll(_dom, stream, done, failed, held);
            _dom.ReaderOf(stream);
            stream.Read(reading);
            return;
        }
        _isUsed = true;
        (IBodySource? source, ReadOnlyMemory<byte> bytes) = (_source, _bytes);
        (_source, _bytes) = (null, default);
        if (source is null)
            done(bytes);
        else
            source.ReadAll(done, failed, held);
    }

    public void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes);
        DomBindings.TraceBytes(tracer, _bytes);
        _source?.Trace(tracer);
        tracer.Visit(_stream);
    }

    private sealed class SourceOfBody(IBodySource source) : StreamSource
    {
        public override JsPromise? Pull(DomStream stream)
        {
            source.Pull(stream);
            return null;
        }

        public override JsPromise? Cancel(JsValue reason)
        {
            source.Cancel();
            return null;
        }

        public override void Trace(HeapTracer tracer) => source.Trace(tracer);
    }

    // Reads a stream to its end (Fetch's fully reading a body).
    private sealed class ReadingAll(
        DomBindings dom,
        DomStream stream,
        Action<ReadOnlyMemory<byte>> done,
        Action<JsValue> failed,
        HeapItem held
    ) : ReadRequest
    {
        private readonly ArrayBufferWriter<byte> _all = new();

        public override void Chunk(JsValue chunk)
        {
            if (chunk.ObjectOrNull is not JsTypedArray { Kind: ElementKind.Uint8 } bytes)
            {
                failed(dom.Realm.Materialize(JsException.Type("Received a chunk that is not a Uint8Array")));
                return;
            }
            Heap.Step(1 + bytes.ByteLength / 4096);
            if (_all.WrittenCount + bytes.ByteLength > dom.MaxBodyBytes)
            {
                stream.Cancel(JsValue.Undefined);
                failed(dom.Realm.Materialize(JsException.Range("Array buffer allocation failed")));
                return;
            }
            Heap.Allocate(2L * bytes.ByteLength);
            _all.Write(bytes.Bytes);
            // Not from here, where a stream with many chunks would call without end.
            dom.After(null, _ => stream.Read(this), static _ => { }, this);
        }

        public override void Close() => done(_all.WrittenMemory);

        public override void Fail(JsValue error) => failed(error);

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Add(_all.Capacity);
            tracer.Visit(stream);
            tracer.Visit(held);
        }
    }
}

/// <summary>A <c>Request</c> or a <c>Response</c>, as far as their bodies go.</summary>
internal abstract class DomBodied(JsObject prototype, DomHeaders headers) : JsObject(prototype)
{
    public DomHeaders Headers { get; } = headers;

    public DomBody? Body { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes);
        tracer.Visit(Headers);
        Body?.Trace(tracer);
    }
}

/// <summary>A <c>Request</c>.</summary>
internal sealed class DomRequest(JsObject prototype, DomHeaders headers, WebAddress address) : DomBodied(prototype, headers)
{
    public WebAddress Address { get; } = address;

    public string Method { get; set; } = "GET";

    public string Mode { get; set; } = "cors";

    public string Credentials { get; set; } = "same-origin";

    public string Cache { get; set; } = "default";

    public string Redirect { get; set; } = "follow";

    /// <summary>The referrer: <c>about:client</c> for the page, "" for none, or an address.</summary>
    public string Referrer { get; set; } = "about:client";

    public string ReferrerPolicy { get; set; } = "";

    public string Integrity { get; set; } = "";

    public bool KeepsAlive { get; set; }

    /// <summary>The signal a script gave, and the request's own, which follows it, once a script asked for that.</summary>
    public DomAbortSignal? Followed { get; set; }

    public DomAbortSignal? Signal { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceAddress(tracer, Address);
        tracer.Visit(Followed);
        tracer.Visit(Signal);
        tracer.VisitReference(Referrer);
        tracer.VisitReference(Integrity);
    }
}

/// <summary>A <c>Response</c>.</summary>
internal sealed class DomResponse(JsObject prototype, DomHeaders headers) : DomBodied(prototype, headers)
{
    public string Type { get; init; } = "default";

    /// <summary>The address it came from, without a fragment; "" for one that a script made or may not read.</summary>
    public string Url { get; init; } = "";

    public bool IsRedirected { get; init; }

    public int Status { get; init; } = 200;

    public string StatusText { get; init; } = "";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Url);
    }
}
