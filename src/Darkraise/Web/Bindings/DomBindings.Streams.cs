using System.Runtime.CompilerServices;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// ReadableStream as scripts see it (Streams §4); what only streams of bytes have is in DomBindings.ByteStreams.cs.
internal sealed partial class DomBindings
{
    private JsObject _streamPrototype = null!;
    private JsObject _streamReaderPrototype = null!;
    private JsObject _streamIteratorPrototype = null!;

    private delegate JsValue StreamCall(DomBindings dom, DomStream stream, ReadOnlySpan<JsValue> arguments);

    /// <summary>Makes a stream of the page's own, which <see cref="DomStream.Start"/> starts.</summary>
    internal DomStream NewStream(double highWaterMark, JsFunction? size = null) =>
        new(this, _streamPrototype, highWaterMark) { SizeOf = size };

    /// <summary>
    /// Takes a step once a promise is settled; at the next microtask without one. What the step holds that no script reaches
    /// otherwise is <paramref name="held"/>, for the heap walk does not see into it.
    /// </summary>
    internal void After(JsPromise? promise, Action<JsValue> done, Action<JsValue> failed, params ReadOnlySpan<object?> held)
    {
        object?[] kept = HeldList.Of(held);
        if (promise is null)
        {
            promise = new JsPromise(Realm.PromisePrototype);
            Realm.ResolvePromise(promise, JsValue.Undefined);
        }
        Realm.PerformThen(
            promise,
            new PromiseStep(Realm, done, kept).AsValue(),
            new PromiseStep(Realm, failed, kept).AsValue(),
            null
        );
    }

    // How often one stream or signal calls the next before the rest waits for its turn.
    private const int MaxChained = 16;

    private readonly Queue<(Action Step, HeapItem Held)> _chained = new();
    private int _chainDepth;

    /// <summary>
    /// Takes the step from one stream or signal to the next: at once, or, when many such steps are inside each other, before
    /// the first of them returns, so that a chain of any length needs no more of the native stack. The step throws nothing.
    /// </summary>
    internal void Chain(Action step, HeapItem held)
    {
        if (_chainDepth == MaxChained || _chainDepth > 0 && !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            Heap.Allocate(Heap.ObjectBytes);
            _chained.Enqueue((step, held));
            return;
        }
        _chainDepth++;
        try
        {
            step();
            while (_chainDepth == 1 && _chained.TryDequeue(out (Action Step, HeapItem Held) next))
            {
                Heap.Step();
                next.Step();
            }
        }
        finally
        {
            // Those left when the task was stopped are gone with it.
            if (--_chainDepth == 0)
                _chained.Clear();
        }
    }

    private void TraceChained(HeapTracer tracer)
    {
        tracer.Add((long)_chained.Count * Heap.ObjectBytes);
        foreach ((_, HeapItem held) in _chained)
            tracer.Visit(held);
    }

    /// <summary>Locks a stream to a new reader.</summary>
    internal DomStreamReader ReaderOf(DomStream stream)
    {
        var closed = new JsPromise(Realm.PromisePrototype) { IsHandled = true };
        var reader = new DomStreamReader(_streamReaderPrototype, stream, closed);
        Lock(stream, reader);
        return reader;
    }

    internal void Release(DomStreamReader reader)
    {
        if (reader.Stream is not { } stream)
            return;
        JsValue error = Realm.Materialize(JsException.Type($"Releasing {(reader is DomByobReader ? "BYOB" : "Default")} reader"));
        if (stream.State != StreamState.Readable)
            reader.Closed = new JsPromise(Realm.PromisePrototype) { IsHandled = true };
        Realm.RejectPromise(reader.Closed, error);
        stream.Reader = null;
        reader.Stream = null;
        reader.FailAll(error);
        stream.Released();
    }

    private JsValue Promised(Action<JsPromise> run)
    {
        var promise = new JsPromise(Realm.PromisePrototype);
        try
        {
            run(promise);
        }
        catch (JsException e)
        {
            Realm.RejectPromise(promise, Realm.Materialize(e));
        }
        return promise.AsValue();
    }

    private void AddStreams()
    {
        JsObject p = _streamPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction streams = Interface(
            "ReadableStream",
            p,
            null,
            (_, arguments, newTarget) => NewStream(arguments, newTarget)
        );
        Method(streams, "from", 1, static (realm, _, arguments) => Of(realm).StreamFrom(Argument(arguments, 0)));
        Getter(p, "locked", static (_, self, _) => Receiver<DomStream>(self).IsLocked);
        // Those that give a promise give one also for a receiver that is none.
        Method(
            p,
            "cancel",
            0,
            static (realm, self, arguments) =>
            {
                JsValue reason = Argument(arguments, 0);
                return Of(realm)
                    .Promised(promise =>
                    {
                        DomStream stream = Receiver<DomStream>(self);
                        if (stream.IsLocked)
                            throw JsException.Type(
                                "Failed to execute 'cancel' on 'ReadableStream': Cannot cancel a locked stream"
                            );
                        realm.ResolvePromise(promise, stream.Cancel(reason));
                    });
            }
        );
        Method(
            p,
            "getReader",
            0,
            static (realm, self, arguments) =>
            {
                DomStream stream = Receiver<DomStream>(self);
                const string Method = "Failed to execute 'getReader' on 'ReadableStream': ";
                JsObject? options = Options(
                    Argument(arguments, 0),
                    Method + "The provided value is not of type 'ReadableStreamGetReaderOptions'."
                );
                if (options?.Get("mode") is { IsUndefined: false } mode)
                    return Text(realm, mode) is var name && name == "byob"
                        ? Of(realm).ByobReaderOf(stream, Method).AsValue()
                        : throw JsException.Type(
                            $"{Method}The provided value '{RuntimeIssues.Cut(name)}' is not a valid enum value of type ReadableStreamReaderMode."
                        );
                if (stream.IsLocked)
                    throw JsException.Type(
                        Method
                            + "ReadableStreamDefaultReader constructor can only accept readable streams that are not yet locked to a reader"
                    );
                return Of(realm).ReaderOf(stream).AsValue();
            }
        );
        Method(
            p,
            "tee",
            0,
            static (realm, self, _) =>
            {
                DomStream stream = Receiver<DomStream>(self);
                if (stream.IsLocked)
                    throw JsException.Type("Failed to execute 'tee' on 'ReadableStream': Cannot tee a locked stream");
                (DomStream first, DomStream second) = new StreamTee(Of(realm), stream, copies: false).Branches;
                return new JsArray(realm.ArrayPrototype, [first.AsValue(), second.AsValue()]).AsValue();
            }
        );
        Method(
            p,
            "values",
            0,
            static (realm, self, arguments) =>
            {
                DomStream stream = Receiver<DomStream>(self);
                bool keeps = Operations.ToBoolean(Argument(arguments, 0).ObjectOrNull?.Get("preventCancel") ?? JsValue.Undefined);
                if (stream.IsLocked)
                    throw JsException.Type("Failed to execute 'values' on 'ReadableStream': The stream is locked to a reader");
                DomBindings dom = Of(realm);
                return new StreamIterator(dom, dom._streamIteratorPrototype, dom.ReaderOf(stream), keeps).AsValue();
            }
        );
        p.Add(Realm.SymbolAsyncIterator, p.Get("values"), PropertyFlags.Hidden);
        AddStreamReader();
        AddStreamController();
        AddStreamIterator();
        AddByteStreams();
        AddPipes();
        AddWritableStreams();
        AddTransformStreams();
        AddStrategy("CountQueuingStrategy", static (_, _, _) => 1);
        AddStrategy(
            "ByteLengthQueuingStrategy",
            static (realm, _, arguments) => Operations.ToObject(realm, Argument(arguments, 0)).Get("byteLength")
        );
    }

    private void AddStreamReader()
    {
        JsObject readers = _streamReaderPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            "ReadableStreamDefaultReader",
            readers,
            null,
            static (realm, arguments, _) =>
                Argument(arguments, 0).ObjectOrNull is not DomStream stream
                    ? throw JsException.Type(
                        "Failed to construct 'ReadableStreamDefaultReader': parameter 1 is not of type 'ReadableStream'."
                    )
                : stream.IsLocked
                    ? throw JsException.Type(
                        "Failed to construct 'ReadableStreamDefaultReader': ReadableStreamDefaultReader constructor can only accept readable streams that are not yet locked to a reader"
                    )
                : Of(realm).ReaderOf(stream).AsValue(),
            length: 1
        );
        Method(
            readers,
            "read",
            0,
            static (realm, self, _) =>
                Of(realm)
                    .Promised(promise =>
                    {
                        DomStreamReader reader = DefaultReader(self);
                        if (reader.Stream is not { } stream)
                            throw JsException.Type(
                                "Failed to execute 'read' on 'ReadableStreamDefaultReader': This readable stream reader has been released and cannot be used to read from its previous owner stream"
                            );
                        stream.Read(new PromisedRead(realm, promise));
                    })
        );
        AddReaderMembers<DomStreamReader>(readers, "ReadableStreamDefaultReader");
    }

    // A reader that brings buffers is no default one.
    private static DomStreamReader DefaultReader(JsValue self) =>
        Receiver<DomStreamReader>(self) is var reader and not DomByobReader
            ? reader
            : throw JsException.Type("Illegal invocation");

    // What both kinds of readers have.
    private void AddReaderMembers<T>(JsObject readers, string name)
        where T : DomStreamReader
    {
        Getter(readers, "closed", static (_, self, _) => Receiver<T>(self).Closed.AsValue());
        Method(
            readers,
            "cancel",
            0,
            (realm, self, arguments) =>
            {
                JsValue reason = Argument(arguments, 0);
                return Of(realm)
                    .Promised(promise =>
                    {
                        T reader = Receiver<T>(self);
                        if (reader.Stream is not { } stream)
                            throw JsException.Type(
                                $"Failed to execute 'cancel' on '{name}': This readable stream reader has been released and cannot be used to cancel its previous owner stream"
                            );
                        realm.ResolvePromise(promise, stream.Cancel(reason));
                    });
            }
        );
        Method(
            readers,
            "releaseLock",
            0,
            static (realm, self, _) =>
            {
                Of(realm).Release(Receiver<T>(self));
                return JsValue.Undefined;
            }
        );
    }

    private JsObject _streamControllerPrototype = null!;

    private void AddStreamController()
    {
        JsObject controllers = _streamControllerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("ReadableStreamDefaultController", controllers, null, null);
        Getter(controllers, "desiredSize", static (_, self, _) => FilledBy(self).DesiredSize ?? JsValue.Null);
        Method(
            controllers,
            "enqueue",
            0,
            static (_, self, arguments) =>
            {
                DomStream stream = FilledBy(self);
                if (!stream.CanTake)
                    throw RefusedByController("enqueue", "enqueue a chunk into", stream);
                stream.Enqueue(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "close",
            0,
            static (_, self, _) =>
            {
                DomStream stream = FilledBy(self);
                if (!stream.CanTake)
                    throw RefusedByController("close", "close", stream);
                stream.Close();
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "error",
            0,
            static (_, self, arguments) =>
            {
                FilledBy(self).Fail(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );

        static DomStream FilledBy(JsValue self) =>
            Receiver<DomStreamController>(self).Stream is var stream and not DomByteStream
                ? stream
                : throw JsException.Type("Illegal invocation");
    }

    private static JsException RefusedByController(string method, string what, DomStream stream) =>
        JsException.Type(
            $"Failed to execute '{method}' on 'Readable{(stream is DomByteStream ? "Byte" : "")}Stream{(stream is DomByteStream ? "" : "Default")}Controller': Cannot {what} "
                + (
                    stream.State == StreamState.Errored
                        ? "an errored readable stream"
                        : "a readable stream that is closed or has been requested to be closed"
                )
        );

    private void AddStreamIterator()
    {
        JsObject iterators = _streamIteratorPrototype = new JsObject(Realm.AsyncIteratorPrototype);
        Method(iterators, "next", 0, static (_, self, _) => Receiver<StreamIterator>(self).Next());
        Method(
            iterators,
            "return",
            1,
            static (_, self, arguments) => Receiver<StreamIterator>(self).Return(Argument(arguments, 0))
        );
        iterators.Add(Realm.SymbolToStringTag, "ReadableStreamAsyncIterator", PropertyFlags.Configurable);
    }

    private void AddStrategy(string name, NativeCall size)
    {
        var strategies = new JsObject(Realm.ObjectPrototype);
        var sizes = new NativeFunction(Realm, "size", name == "CountQueuingStrategy" ? 0 : 1, size);
        Interface(
            name,
            strategies,
            null,
            (realm, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, name);
                JsObject options =
                    arguments[0].ObjectOrNull
                    ?? throw JsException.Type(
                        $"Failed to construct '{name}': The provided value is not of type 'QueuingStrategyInit'."
                    );
                if (options.Get("highWaterMark") is not { IsUndefined: false } mark)
                    throw JsException.Type(
                        $"Failed to construct '{name}': Failed to read the 'highWaterMark' property from 'QueuingStrategyInit': Required member is undefined."
                    );
                var made = new JsObject(Realm.PrototypeFor(newTarget, strategies));
                made.Add("highWaterMark", Operations.ToNumber(realm, mark), PropertyFlags.Enumerable);
                return made.AsValue();
            },
            length: 1
        );
        Getter(strategies, "size", (_, _, _) => sizes.AsValue());
    }

    private JsValue NewStream(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        const string Constructor = "Failed to construct 'ReadableStream': ";
        JsValue underlying = Argument(arguments, 0);
        JsObject? source = underlying.IsUndefined
            ? null
            : underlying.ObjectOrNull ?? throw JsException.Type(Constructor + "The provided value is not of type 'object'.");
        JsObject? strategy = Options(
            Argument(arguments, 1),
            Constructor + "The provided value is not of type 'QueuingStrategy'."
        );
        JsFunction? size = FunctionOf(strategy, "size", Constructor);
        double? given = HighWaterMark(strategy, Constructor);
        JsValue bufferBytes = source?.Get("autoAllocateChunkSize") ?? JsValue.Undefined;
        JsFunction? cancel = FunctionOf(source, "cancel", Constructor);
        JsFunction? pull = FunctionOf(source, "pull", Constructor);
        JsFunction? start = FunctionOf(source, "start", Constructor);
        bool isOfBytes = false;
        if (source?.Get("type") is { IsUndefined: false } type)
            isOfBytes =
                Text(Realm, type) is var name && name == "bytes"
                    ? true
                    : throw JsException.Type(
                        $"{Constructor}The provided value '{RuntimeIssues.Cut(name)}' is not a valid enum value of type ReadableStreamType."
                    );
        if (isOfBytes && size is not null)
            throw JsException.Range(Constructor + "Cannot create byte stream with size() defined on the strategy");
        JsObject prototype = Realm.PrototypeFor(newTarget, _streamPrototype);
        DomStream stream = isOfBytes
            ? new DomByteStream(this, prototype, given ?? 0, OwnBufferBytes(bufferBytes, Constructor))
            : new DomStream(this, prototype, given ?? 1) { SizeOf = size };
        var controller = new DomStreamController(isOfBytes ? _byteControllerPrototype : _streamControllerPrototype, stream);
        stream.Prepare(new ScriptSource(this, underlying, controller, pull, cancel));
        JsValue started = start?.Call(underlying, [controller.AsValue()]) ?? JsValue.Undefined;
        After(Realm.PromiseForAwait(started), _ => stream.Started(), stream.Fail, stream);
        return stream.AsValue();
    }

    private static JsFunction? FunctionOf(JsObject? of, string name, string doing) =>
        of?.Get(name) is not { IsUndefined: false } value
            ? null
            : value.ObjectOrNull as JsFunction ?? throw JsException.Type($"{doing}{name} is not a function");

    // Of a queuing strategy; null when it says nothing.
    private double? HighWaterMark(JsObject? strategy, string doing)
    {
        JsValue mark = strategy?.Get("highWaterMark") ?? JsValue.Undefined;
        if (mark.IsUndefined)
            return null;
        double highWaterMark = Operations.ToNumber(Realm, mark);
        return highWaterMark >= 0
            ? highWaterMark
            : throw JsException.Range(
                doing + "A queuing strategy's highWaterMark property must be a nonnegative, non-NaN number"
            );
    }

    internal static JsValue ResultOf(Realm realm, JsValue value, bool isDone)
    {
        var result = new JsObject(realm.ObjectPrototype);
        result.Add("value", value);
        result.Add("done", isDone);
        return result.AsValue();
    }

    private sealed class PromisedRead(Realm realm, JsPromise promise) : ReadRequest
    {
        public override void Chunk(JsValue chunk) => realm.ResolvePromise(promise, ResultOf(realm, chunk, isDone: false));

        public override void Close() => realm.ResolvePromise(promise, ResultOf(realm, JsValue.Undefined, isDone: true));

        public override void Fail(JsValue error) => realm.RejectPromise(promise, error);

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(promise);
        }
    }

    // What `for await` steps through a stream with.
    private sealed class StreamIterator(DomBindings dom, JsObject prototype, DomStreamReader reader, bool keeps)
        : JsObject(prototype)
    {
        private JsPromise? _last;
        private bool _isDone;

        public JsValue Next() =>
            InTurn(promise =>
            {
                if (_isDone || reader.Stream is not { } stream)
                    dom.Realm.ResolvePromise(promise, ResultOf(dom.Realm, JsValue.Undefined, isDone: true));
                else
                {
                    var request = new Request(this, promise);
                    dom.Chain(
                        () =>
                        {
                            if (reader.Stream == stream)
                                stream.Read(request);
                            else
                                request.Close();
                        },
                        request
                    );
                }
            });

        public JsValue Return(JsValue value) =>
            InTurn(
                promise =>
                {
                    Realm realm = dom.Realm;
                    if (_isDone || reader.Stream is not { } stream)
                    {
                        realm.ResolvePromise(promise, ResultOf(realm, value, isDone: true));
                        return;
                    }
                    _isDone = true;
                    dom.Chain(() => End(stream, value, promise), promise);
                },
                value
            );

        private void End(DomStream stream, JsValue value, JsPromise promise)
        {
            Realm realm = dom.Realm;
            JsPromise? canceled = keeps ? null : (JsPromise)stream.Cancel(value).AsObject;
            dom.Release(reader);
            dom.After(
                canceled,
                _ => realm.ResolvePromise(promise, ResultOf(realm, value, isDone: true)),
                error => realm.RejectPromise(promise, error),
                promise,
                value.Ref
            );
        }

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(reader);
            tracer.Visit(_last);
        }

        // Each call waits for the end of the one before.
        private JsValue InTurn(Action<JsPromise> run, JsValue value = default)
        {
            var promise = new JsPromise(dom.Realm.PromisePrototype);
            JsPromise? before = _last;
            _last = promise;
            if (before is null || before.State != PromiseState.Pending)
                run(promise);
            else
                dom.After(before, _ => run(promise), _ => run(promise), this, promise, value.Ref);
            return promise.AsValue();
        }

        private void End()
        {
            _isDone = true;
            dom.Release(reader);
        }

        private sealed class Request(StreamIterator iterator, JsPromise promise) : ReadRequest
        {
            private Realm Realm => iterator.Realm;

            public override void Chunk(JsValue chunk) => Realm.ResolvePromise(promise, ResultOf(Realm, chunk, isDone: false));

            public override void Close()
            {
                iterator.End();
                Realm.ResolvePromise(promise, ResultOf(Realm, JsValue.Undefined, isDone: true));
            }

            public override void Fail(JsValue error)
            {
                iterator.End();
                Realm.RejectPromise(promise, error);
            }

            internal override void Trace(HeapTracer tracer)
            {
                base.Trace(tracer);
                tracer.Visit(iterator);
                tracer.Visit(promise);
            }
        }

        private Realm Realm => dom.Realm;
    }
}
