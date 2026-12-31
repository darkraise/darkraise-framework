using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// WritableStream, its writer and its controller as scripts see them (Streams §5), and the pipes that lead into one.
internal sealed partial class DomBindings
{
    private JsObject _writablePrototype = null!;
    private JsObject _writerPrototype = null!;
    private JsObject _writableControllerPrototype = null!;

    /// <summary>Makes a writable stream of the page's own, which <see cref="DomWritable.Start"/> starts.</summary>
    internal DomWritable NewWritable(double highWaterMark, JsFunction? size = null) =>
        new(this, _writablePrototype, highWaterMark, new DomAbortSignal(_signalPrototype)) { SizeOf = size };

    /// <summary>Locks a stream to a new writer.</summary>
    internal DomStreamWriter WriterOf(DomWritable stream) => new(_writerPrototype, stream, Realm);

    private static DomStreamWriter NewWriter(Realm realm, JsValue given, string doing)
    {
        if (given.ObjectOrNull is not DomWritable stream)
            throw JsException.Type(doing + "parameter 1 is not of type 'WritableStream'.");
        return stream.IsLocked
            ? throw JsException.Type(doing + "Cannot create writer when WritableStream is locked")
            : Of(realm).WriterOf(stream);
    }

    private void AddWritableStreams()
    {
        JsObject p = _writablePrototype = new JsObject(Realm.ObjectPrototype);
        Interface("WritableStream", p, null, (_, arguments, newTarget) => NewWritable(arguments, newTarget));
        Getter(p, "locked", static (_, self, _) => Receiver<DomWritable>(self).IsLocked);
        Method(
            p,
            "abort",
            0,
            static (realm, self, arguments) =>
            {
                JsValue reason = Argument(arguments, 0);
                return Of(realm)
                    .Promised(promise =>
                    {
                        DomWritable stream = Receiver<DomWritable>(self);
                        if (stream.IsLocked)
                            throw JsException.Type("Failed to execute 'abort' on 'WritableStream': Cannot abort a locked stream");
                        realm.ResolvePromise(promise, stream.Abort(reason).AsValue());
                    });
            }
        );
        Method(
            p,
            "close",
            0,
            static (realm, self, _) =>
                Of(realm)
                    .Promised(promise =>
                    {
                        const string Doing = "Failed to execute 'close' on 'WritableStream': ";
                        DomWritable stream = Receiver<DomWritable>(self);
                        if (stream.IsLocked)
                            throw JsException.Type(Doing + "Cannot close a locked stream");
                        realm.ResolvePromise(promise, Close(stream, Doing).AsValue());
                    })
        );
        Method(
            p,
            "getWriter",
            0,
            static (realm, self, _) =>
                NewWriter(realm, Receiver<DomWritable>(self).AsValue(), "Failed to execute 'getWriter' on 'WritableStream': ")
                    .AsValue()
        );
        AddWriter();

        JsObject controllers = _writableControllerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("WritableStreamDefaultController", controllers, null, null);
        Getter(controllers, "signal", static (_, self, _) => Receiver<DomWritableController>(self).Stream.Signal.AsValue());
        Method(
            controllers,
            "error",
            0,
            static (_, self, arguments) =>
            {
                Receiver<DomWritableController>(self).Stream.Fail(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
    }

    private static JsPromise Close(DomWritable stream, string doing) =>
        stream.IsEnding ? throw JsException.Type(doing + "Cannot close a stream that has already been requested to be closed")
        : stream.State is WritableState.Closed or WritableState.Errored
            ? throw JsException.Type(
                $"{doing}Cannot close {(stream.State == WritableState.Closed ? "a closed" : "an errored")} writable stream"
            )
        : stream.Close();

    private void AddWriter()
    {
        const string Name = "WritableStreamDefaultWriter";
        JsObject writers = _writerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            Name,
            writers,
            null,
            static (realm, arguments, _) => NewWriter(realm, Argument(arguments, 0), $"Failed to construct '{Name}': ").AsValue(),
            length: 1
        );
        Getter(writers, "closed", static (_, self, _) => Receiver<DomStreamWriter>(self).Closed.AsValue());
        Getter(writers, "ready", static (_, self, _) => Receiver<DomStreamWriter>(self).Ready.AsValue());
        Getter(
            writers,
            "desiredSize",
            static (_, self, _) =>
                Receiver<DomStreamWriter>(self).Stream is { } stream
                    ? stream.DesiredSize ?? JsValue.Null
                    : throw JsException.Type(DomStreamWriter.Released("get the desiredSize of"))
        );
        Method(
            writers,
            "abort",
            0,
            static (realm, self, arguments) =>
            {
                JsValue reason = Argument(arguments, 0);
                return Of(realm)
                    .Promised(promise => realm.ResolvePromise(promise, Written(self, "abort").Abort(reason).AsValue()));
            }
        );
        Method(
            writers,
            "close",
            0,
            static (realm, self, _) =>
                Of(realm)
                    .Promised(promise =>
                        realm.ResolvePromise(
                            promise,
                            Close(Written(self, "close"), $"Failed to execute 'close' on '{Name}': ").AsValue()
                        )
                    )
        );
        Method(
            writers,
            "releaseLock",
            0,
            static (realm, self, _) =>
            {
                Receiver<DomStreamWriter>(self).Release(realm);
                return JsValue.Undefined;
            }
        );
        Method(
            writers,
            "write",
            0,
            static (realm, self, arguments) =>
            {
                JsValue chunk = Argument(arguments, 0);
                return Of(realm)
                    .Promised(promise =>
                        realm.ResolvePromise(promise, Receiver<DomStreamWriter>(self).Write(realm, chunk).AsValue())
                    );
            }
        );

        static DomWritable Written(JsValue self, string method) =>
            Receiver<DomStreamWriter>(self).Stream
            ?? throw JsException.Type($"Failed to execute '{method}' on '{Name}': {DomStreamWriter.Released(method)}");
    }

    private JsValue NewWritable(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        const string Constructor = "Failed to construct 'WritableStream': ";
        JsValue underlying = Argument(arguments, 0);
        JsObject? sink = underlying.IsUndefined
            ? null
            : underlying.ObjectOrNull ?? throw JsException.Type(Constructor + "The provided value is not of type 'object'.");
        JsObject? strategy = Options(
            Argument(arguments, 1),
            Constructor + "The provided value is not of type 'QueuingStrategy'."
        );
        JsFunction? size = FunctionOf(strategy, "size", Constructor);
        double highWaterMark = HighWaterMark(strategy, Constructor) ?? 1;
        JsFunction? abort = FunctionOf(sink, "abort", Constructor);
        JsFunction? close = FunctionOf(sink, "close", Constructor);
        JsFunction? start = FunctionOf(sink, "start", Constructor);
        if (sink?.Get("type") is { IsUndefined: false })
            throw JsException.Range(Constructor + "Invalid type is specified");
        JsFunction? write = FunctionOf(sink, "write", Constructor);
        var stream = new DomWritable(
            this,
            Realm.PrototypeFor(newTarget, _writablePrototype),
            highWaterMark,
            new DomAbortSignal(_signalPrototype)
        )
        {
            SizeOf = size,
        };
        JsValue controller = new DomWritableController(_writableControllerPrototype, stream).AsValue();
        JsValue started = start?.Call(underlying, [controller]) ?? JsValue.Undefined;
        stream.Start(new ScriptSink(this, underlying, controller, write, close, abort), Realm.PromiseForAwait(started));
        return stream.AsValue();
    }

    // pipeTo and pipeThrough.
    private void AddPipes()
    {
        Method(
            _streamPrototype,
            "pipeTo",
            1,
            static (realm, self, arguments) =>
            {
                const string Doing = "Failed to execute 'pipeTo' on 'ReadableStream': ";
                JsValue[] given = [.. arguments];
                return Of(realm)
                    .Promised(promise =>
                    {
                        DomStream from = Receiver<DomStream>(self);
                        RequireArguments(given, 1, "pipeTo", "ReadableStream");
                        if (given[0].ObjectOrNull is not DomWritable to)
                            throw JsException.Type(Doing + "parameter 1 is not of type 'WritableStream'.");
                        PipeOptions options = PipeOptionsOf(Argument(given, 1), Doing);
                        Pipe(Of(realm), from, to, options, promise, Doing);
                    });
            }
        );
        Method(
            _streamPrototype,
            "pipeThrough",
            1,
            static (realm, self, arguments) =>
            {
                const string Doing = "Failed to execute 'pipeThrough' on 'ReadableStream': ";
                DomStream from = Receiver<DomStream>(self);
                RequireArguments(arguments, 1, "pipeThrough", "ReadableStream");
                JsObject pair =
                    arguments[0].ObjectOrNull
                    ?? throw JsException.Type(Doing + "The provided value is not of type 'ReadableWritablePair'.");
                if (pair.Get("readable") is not { ObjectOrNull: DomStream } readable)
                    throw JsException.Type(
                        Doing
                            + "Failed to read the 'readable' property from 'ReadableWritablePair': Failed to convert value to 'ReadableStream'."
                    );
                if (pair.Get("writable").ObjectOrNull is not DomWritable writable)
                    throw JsException.Type(
                        Doing
                            + "Failed to read the 'writable' property from 'ReadableWritablePair': Failed to convert value to 'WritableStream'."
                    );
                PipeOptions options = PipeOptionsOf(Argument(arguments, 1), Doing);
                var promise = new JsPromise(realm.PromisePrototype) { IsHandled = true };
                Pipe(Of(realm), from, writable, options, promise, Doing);
                return readable;
            }
        );

        static void Pipe(DomBindings dom, DomStream from, DomWritable to, PipeOptions options, JsPromise promise, string doing)
        {
            if (from.IsLocked)
                throw JsException.Type(doing + "Cannot pipe a locked stream");
            if (to.IsLocked)
                throw JsException.Type(doing + "Cannot pipe to a locked stream");
            DomPipe.Start(dom, from, to, options, promise);
        }
    }

    private static PipeOptions PipeOptionsOf(JsValue given, string doing)
    {
        JsObject? options = Options(given, doing + "The provided value is not of type 'StreamPipeOptions'.");
        bool neverAborts = Is("preventAbort");
        bool neverCancels = Is("preventCancel");
        bool keepsOpen = Is("preventClose");
        JsValue signal = options?.Get("signal") ?? JsValue.Undefined;
        return new PipeOptions(
            keepsOpen,
            neverAborts,
            neverCancels,
            signal.IsUndefined
                ? null
                : signal.ObjectOrNull as DomAbortSignal
                    ?? throw JsException.Type(
                        doing
                            + "Failed to read the 'signal' property from 'StreamPipeOptions': Failed to convert value to 'AbortSignal'."
                    )
        );

        bool Is(string name) => Operations.ToBoolean(options?.Get(name) ?? JsValue.Undefined);
    }

    private sealed class DomWritableController(JsObject prototype, DomWritable stream) : JsObject(prototype)
    {
        public DomWritable Stream { get; } = stream;

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(Stream);
        }
    }

    // A script's sink object, whose methods are called as they were when the stream was made.
    private sealed class ScriptSink(
        DomBindings dom,
        JsValue sink,
        JsValue controller,
        JsFunction? write,
        JsFunction? close,
        JsFunction? abort
    ) : StreamSink
    {
        public override JsPromise? Write(JsValue chunk) => Call(write, [chunk, controller]);

        public override JsPromise? Close() => Call(close, []);

        public override JsPromise? Abort(JsValue reason) => Call(abort, [reason]);

        public override void Trace(HeapTracer tracer)
        {
            tracer.Visit(sink);
            tracer.Visit(controller);
            tracer.Visit(write);
            tracer.Visit(close);
            tracer.Visit(abort);
        }

        private JsPromise? Call(JsFunction? function, JsValue[] arguments) =>
            function is null ? null : dom.Realm.PromiseForAwait(function.Call(sink, arguments));
    }

    // ReadableStream.from: the steps of an iterator, asked for one at a time.
    private JsValue StreamFrom(JsValue given)
    {
        const string Doing = "Failed to execute 'from' on 'ReadableStream': ";
        JsObject source = given.IsNullish
            ? throw JsException.Type(Doing + "Object is not async iterable")
            : Operations.ToObject(Realm, given);
        JsFunction iterate =
            source.Get(Realm.SymbolAsyncIterator).ObjectOrNull as JsFunction
            ?? source.Get(Realm.SymbolIterator).ObjectOrNull as JsFunction
            ?? throw JsException.Type(Doing + "Object is not async iterable");
        bool isAsync = source.Get(Realm.SymbolAsyncIterator).ObjectOrNull is JsFunction;
        JsObject iterator =
            iterate.Call(given, []).ObjectOrNull
            ?? throw JsException.Type(Doing + "Result of the Symbol.asyncIterator method is not an object");
        DomStream stream = NewStream(0);
        stream.Start(new IteratorSource(this, iterator, isAsync));
        return stream.AsValue();
    }

    private sealed class IteratorSource(DomBindings dom, JsObject iterator, bool isAsync) : StreamSource
    {
        public override JsPromise? Pull(DomStream stream)
        {
            Realm realm = dom.Realm;
            JsValue next = CallOf("next") ?? throw JsException.Type("The iterator has no next method");
            var pulled = new JsPromise(realm.PromisePrototype);
            dom.After(realm.PromiseForAwait(next), Take, Fail, stream, pulled, iterator);
            return pulled;

            void Take(JsValue result)
            {
                try
                {
                    JsObject step =
                        result.ObjectOrNull ?? throw JsException.Type("The iterator.next() method must return an object");
                    if (Operations.ToBoolean(step.Get("done")))
                    {
                        stream.Close();
                        realm.ResolvePromise(pulled, JsValue.Undefined);
                    }
                    else if (isAsync)
                        Give(step.Get("value"));
                    else
                        dom.After(realm.PromiseForAwait(step.Get("value")), Give, Fail, stream, pulled, iterator);
                }
                catch (JsException e)
                {
                    Fail(realm.Materialize(e));
                }
            }

            void Give(JsValue value)
            {
                stream.Enqueue(value);
                realm.ResolvePromise(pulled, JsValue.Undefined);
            }

            void Fail(JsValue error) => realm.RejectPromise(pulled, error);
        }

        public override JsPromise? Cancel(JsValue reason)
        {
            return CallOf("return", reason) is { } ended ? dom.Realm.PromiseForAwait(ended) : null;
        }

        public override void Trace(HeapTracer tracer) => tracer.Visit(iterator);

        // Null when the iterator has no such method.
        private JsValue? CallOf(string method, params JsValue[] arguments) =>
            iterator.Get(method) is not { IsNullish: false } value ? (JsValue?)null
            : value.ObjectOrNull is JsFunction function ? function.Call(iterator.AsValue(), arguments)
            : throw JsException.Type($"{method} is not a function");
    }
}
