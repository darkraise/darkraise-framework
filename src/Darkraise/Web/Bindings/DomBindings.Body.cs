using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// The bodies of requests and answers (Fetch §5.2): what a script gives for one, and what it makes of one.
internal sealed partial class DomBindings
{
    private const string TextBody = "text/plain;charset=UTF-8";
    private const string FormBody = "application/x-www-form-urlencoded;charset=UTF-8";

    internal int MaxBodyBytes => Page.Requests?.MaxBodyBytes ?? WebLimits.Default.MaxResourceBytes;

    private delegate JsValue BodyReader(string? contentType, ReadOnlyMemory<byte> bytes);

    private void AddBody(JsObject p, string type)
    {
        Getter(p, "body", static (_, self, _) => Receiver<DomBodied>(self).Body?.Stream.AsValue() ?? JsValue.Null);
        Getter(p, "bodyUsed", static (_, self, _) => Receiver<DomBodied>(self).Body?.IsUsed ?? false);
        Read("text", static (_, bytes) => TextOf(bytes.Span));
        Read("json", (_, bytes) => new JsonParser(Realm, TextOf(bytes.Span)).Parse());
        Read("arrayBuffer", (_, bytes) => Realm.NewBuffer(Own(bytes)).AsValue());
        Read("bytes", (_, bytes) => NewBytes(Realm, Own(bytes)).AsValue());
        Read("blob", (contentType, bytes) => new DomBlob(_blobPrototype, bytes, MediaType(contentType ?? "")).AsValue());
        Read("formData", (contentType, bytes) => FormDataOf(contentType, bytes).AsValue());

        void Read(string name, BodyReader make) =>
            Method(
                p,
                name,
                0,
                (_, self, _) =>
                    Promised(promise =>
                    {
                        DomBodied read = Receiver<DomBodied>(self);
                        string? contentType = read.Headers.Get("Content-Type");
                        if (read.Body is not { } body)
                        {
                            Realm.ResolvePromise(promise, make(contentType, default));
                            return;
                        }
                        if (body.IsUnusable)
                            throw JsException.Type(
                                $"Failed to execute '{name}' on '{type}': body stream "
                                    + (body.IsLocked ? "is locked" : "already read")
                            );
                        body.ReadAll(
                            bytes => Settle(promise, () => make(contentType, bytes)),
                            error => Realm.RejectPromise(promise, error),
                            promise
                        );
                    })
            );
    }

    private void Settle(JsPromise promise, Func<JsValue> make)
    {
        JsValue value;
        try
        {
            value = make();
        }
        catch (JsException e)
        {
            Realm.RejectPromise(promise, Realm.Materialize(e));
            return;
        }
        Realm.ResolvePromise(promise, value);
    }

    // Bytes that a script may change.
    private static byte[] Own(ReadOnlyMemory<byte> bytes) => Copy(bytes.Span);

    /// <summary>What a script gives for a body, with the type it implies (Fetch's extract); null for none.</summary>
    internal (DomBody? Body, string? Type) BodyOf(JsValue given)
    {
        if (given.IsNullish)
            return default;
        switch (given.ObjectOrNull)
        {
            case DomStream stream:
                return stream.IsDisturbed || stream.IsLocked
                    ? throw JsException.Type("Response body object should not be disturbed or locked")
                    : (new DomBody(this, stream), null);
            case DomBlob blob:
                return (new DomBody(this, blob.Bytes), blob.Type.Length == 0 ? null : blob.Type);
            case DomSearchParams pairs:
                return (new DomBody(this, Utf8(pairs.Serialize())), FormBody);
            case DomFormData data:
            {
                string boundary = FormSubmissionBody.NewBoundary(Page.FillRandom);
                var body = new FormSubmissionBody(Encoding.UTF8, MaxBodyBytes);
                body.WriteMultipart(EntriesOf(data), boundary);
                if (body.IsTooLarge)
                    throw JsException.Range("The form data is too large for a body");
                Heap.Allocate(body.Bytes.Length);
                return (new DomBody(this, body.Bytes), $"multipart/form-data; boundary={boundary}");
            }
        }
        return Realm.TryGetBytes(given, out ReadOnlySpan<byte> bytes)
            ? (new DomBody(this, Copy(bytes)), null)
            : (new DomBody(this, Utf8(WellFormed(Realm, given))), TextBody);
    }

    private static List<FormEntry> EntriesOf(DomFormData data) =>
        data.Entries.ConvertAll(static entry =>
            entry.Value.ObjectOrNull is DomFile file
                ? new FormEntry(entry.Name, file.Name, new FormFile(file.Type, file.Bytes))
                : new FormEntry(entry.Name, entry.Value.AsString())
        );

    private DomFormData FormDataOf(string? contentType, ReadOnlyMemory<byte> bytes)
    {
        var data = new DomFormData(_formDataPrototype);
        string? type = contentType is null ? null : PageMediaType.Parse(contentType).Type;
        if (type == "application/x-www-form-urlencoded")
        {
            var pairs = new DomSearchParams(_paramsPrototype, null);
            pairs.Parse(TextOf(bytes.Span));
            foreach ((string name, string value) in pairs.Pairs)
                data.Append(name, value);
            return data;
        }
        if (type != "multipart/form-data")
            throw JsException.Type("Failed to fetch");
        if (MultipartReader.BoundaryOf(contentType!) is not { } boundary)
            throw JsException.Type("Invalid MIME type");
        var parts = MultipartReader.Read(bytes, boundary) ?? throw JsException.Type("Failed to fetch");
        foreach ((string name, string? fileName, string? partType, ReadOnlyMemory<byte> content) in parts)
            data.Append(
                name,
                fileName is null ? TextOf(content.Span) : NewFile(content, MediaType(partType ?? "text/plain"), fileName, null)
            );
        return data;
    }
}
