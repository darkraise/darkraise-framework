using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// What scripts see of streams of bytes alone (Streams §4.5, §4.7, §4.8).
internal sealed partial class DomBindings
{
    private JsObject _byobReaderPrototype = null!;
    private JsObject _byteControllerPrototype = null!;

    internal JsObject ByobRequestPrototype { get; private set; } = null!;

    internal DomByteStream NewByteStream(double highWaterMark) => new(this, _streamPrototype, highWaterMark);

    // The size a source wants the buffers of a reader without one to have; 0 for none.
    private int OwnBufferBytes(JsValue given, string doing)
    {
        if (given.IsUndefined)
            return 0;
        double bytes = Math.Truncate(Operations.ToNumber(Realm, given));
        if (!(bytes >= 1))
            throw JsException.Type(doing + "autoAllocateChunkSize must be a positive number");
        return bytes <= Array.MaxLength ? (int)bytes : throw JsException.Range("Array buffer allocation failed");
    }

    private DomByobReader ByobReaderOf(DomStream given, string doing)
    {
        if (given.IsLocked)
            throw JsException.Type(
                doing
                    + "ReadableStreamBYOBReader constructor can only accept readable streams that are not yet locked to a reader"
            );
        if (given is not DomByteStream stream)
            throw JsException.Type(doing + "Cannot use a BYOB reader with a non-byte stream");
        var reader = new DomByobReader(_byobReaderPrototype, stream, new JsPromise(Realm.PromisePrototype) { IsHandled = true });
        Lock(stream, reader);
        return reader;
    }

    private void Lock(DomStream stream, DomStreamReader reader)
    {
        stream.Reader = reader;
        if (stream.State == StreamState.Closed)
            Realm.ResolvePromise(reader.Closed, JsValue.Undefined);
        else if (stream.State == StreamState.Errored)
            Realm.RejectPromise(reader.Closed, stream.Error);
    }

    private void AddByteStreams()
    {
        JsObject readers = _byobReaderPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            "ReadableStreamBYOBReader",
            readers,
            null,
            static (realm, arguments, _) =>
                Argument(arguments, 0).ObjectOrNull is DomStream stream
                    ? Of(realm).ByobReaderOf(stream, "Failed to construct 'ReadableStreamBYOBReader': ").AsValue()
                    : throw JsException.Type(
                        "Failed to construct 'ReadableStreamBYOBReader': parameter 1 is not of type 'ReadableStream'."
                    ),
            length: 1
        );
        Method(readers, "read", 1, ReadIntoView);
        AddReaderMembers<DomByobReader>(readers, "ReadableStreamBYOBReader");

        JsObject controllers = _byteControllerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("ReadableByteStreamController", controllers, null, null);
        Getter(controllers, "desiredSize", static (_, self, _) => FilledWithBytes(self).DesiredSize ?? JsValue.Null);
        Getter(controllers, "byobRequest", static (_, self, _) => FilledWithBytes(self).Request?.AsValue() ?? JsValue.Null);
        Method(
            controllers,
            "enqueue",
            1,
            static (_, self, arguments) =>
            {
                const string Doing = "Failed to execute 'enqueue' on 'ReadableByteStreamController': ";
                DomByteStream stream = FilledWithBytes(self);
                RequireArguments(arguments, 1, "enqueue", "ReadableByteStreamController");
                if (arguments[0].ObjectOrNull is not JsBufferView view)
                    throw JsException.Type(Doing + "parameter 1 is not of type 'ArrayBufferView'.");
                if (view.ByteLength == 0)
                    throw JsException.Type(Doing + "chunk is empty");
                if (!stream.CanTake)
                    throw RefusedByController("enqueue", "enqueue a chunk into", stream);
                stream.Enqueue(arguments[0]);
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "close",
            0,
            static (_, self, _) =>
            {
                DomByteStream stream = FilledWithBytes(self);
                if (!stream.CanTake)
                    throw RefusedByController("close", "close", stream);
                stream.RequestClose();
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "error",
            0,
            static (_, self, arguments) =>
            {
                FilledWithBytes(self).Fail(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );

        JsObject requests = ByobRequestPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("ReadableStreamBYOBRequest", requests, null, null);
        Getter(requests, "view", static (_, self, _) => Receiver<DomByobRequest>(self).View?.AsValue() ?? JsValue.Null);
        Method(
            requests,
            "respond",
            1,
            static (realm, self, arguments) =>
            {
                const string Name = "ReadableStreamBYOBRequest";
                DomByobRequest request = Receiver<DomByobRequest>(self);
                RequireArguments(arguments, 1, "respond", Name);
                double written = Math.Truncate(Operations.ToNumber(realm, arguments[0]));
                if (!(written >= 0 && written <= Array.MaxLength))
                    throw JsException.Type(
                        $"Failed to execute 'respond' on '{Name}': Value is outside the 'unsigned long long' value range."
                    );
                Asked(request, "respond", (long)written, null).Respond((int)written);
                return JsValue.Undefined;
            }
        );
        Method(
            requests,
            "respondWithNewView",
            1,
            static (_, self, arguments) =>
            {
                const string Name = "ReadableStreamBYOBRequest";
                DomByobRequest request = Receiver<DomByobRequest>(self);
                RequireArguments(arguments, 1, "respondWithNewView", Name);
                if (arguments[0].ObjectOrNull is not JsBufferView view)
                    throw JsException.Type(
                        $"Failed to execute 'respondWithNewView' on '{Name}': parameter 1 is not of type 'ArrayBufferView'."
                    );
                Asked(request, "respondWithNewView", view.ByteLength, view).Respond(view);
                return JsValue.Undefined;
            }
        );

        static DomByteStream FilledWithBytes(JsValue self) =>
            Receiver<DomStreamController>(self).Stream as DomByteStream ?? throw JsException.Type("Illegal invocation");

        static DomByteStream Asked(DomByobRequest request, string method, long written, JsBufferView? view)
        {
            string doing = $"Failed to execute '{method}' on 'ReadableStreamBYOBRequest': ";
            if (request.Stream is not { } stream)
                throw JsException.Type(doing + "This BYOB request has been invalidated");
            return stream.Refusal(written, view) is { } refusal ? throw refusal : stream;
        }
    }

    private static JsValue ReadIntoView(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        const string Doing = "Failed to execute 'read' on 'ReadableStreamBYOBReader': ";
        JsValue given = Argument(arguments, 0);
        JsValue options = Argument(arguments, 1);
        return Of(realm)
            .Promised(promise =>
            {
                DomByobReader reader = Receiver<DomByobReader>(self);
                if (given.ObjectOrNull is not JsBufferView view)
                    throw JsException.Type(Doing + "parameter 1 is not of type 'ArrayBufferView'.");
                if (view.ByteLength == 0)
                    throw JsException.Type(
                        Doing + "This readable stream reader cannot be used to read as the view has byte length equal to 0"
                    );
                int length = (view as JsTypedArray)?.Length ?? view.ByteLength;
                double least = 1;
                if (
                    Options(options, Doing + "The provided value is not of type 'ReadableStreamBYOBReaderReadOptions'.")
                        ?.Get("min") is
                    { IsUndefined: false } min
                )
                    least = Math.Truncate(Operations.ToNumber(realm, min));
                if (!(least >= 1))
                    throw JsException.Type(Doing + "options.min must be greater than 0");
                if (least > length)
                    throw JsException.Range(Doing + "options.min must be at most the length of the view");
                if (reader.Stream is not DomByteStream stream)
                    throw JsException.Type(
                        Doing
                            + "This readable stream reader has been released and cannot be used to read from its previous owner stream"
                    );
                stream.ReadInto(view, (int)least, promise);
            });
    }
}
