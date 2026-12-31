using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// TransformStream (Streams §6), and the streams that are made of it: TextDecoderStream, TextEncoderStream (Encoding §8),
// CompressionStream and DecompressionStream.
internal sealed partial class DomBindings
{
    private JsObject _transformControllerPrototype = null!;
    private JsObject _transformPrototype = null!;

    private void AddTransformStreams()
    {
        JsObject p = _transformPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("TransformStream", p, null, (_, arguments, newTarget) => NewTransform(arguments, newTarget));
        Getter(p, "readable", static (_, self, _) => Receiver<DomTransform>(self).Readable.AsValue());
        Getter(p, "writable", static (_, self, _) => Receiver<DomTransform>(self).Writable.AsValue());

        JsObject controllers = _transformControllerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("TransformStreamDefaultController", controllers, null, null);
        Getter(
            controllers,
            "desiredSize",
            static (_, self, _) => Receiver<DomTransformController>(self).Stream.Readable.DesiredSize ?? JsValue.Null
        );
        Method(
            controllers,
            "enqueue",
            0,
            static (_, self, arguments) =>
            {
                Receiver<DomTransformController>(self).Stream.Enqueue(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "error",
            0,
            static (_, self, arguments) =>
            {
                Receiver<DomTransformController>(self).Stream.Fail(Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(
            controllers,
            "terminate",
            0,
            static (_, self, _) =>
            {
                Receiver<DomTransformController>(self).Stream.Terminate();
                return JsValue.Undefined;
            }
        );
        AddCoders();
    }

    private JsValue NewTransform(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        const string Constructor = "Failed to construct 'TransformStream': ";
        const string Strategy = Constructor + "The provided value is not of type 'QueuingStrategy'.";
        JsValue given = Argument(arguments, 0);
        JsObject? transformer = given.IsUndefined
            ? null
            : given.ObjectOrNull ?? throw JsException.Type(Constructor + "The provided value is not of type 'object'.");
        JsObject? ofWritable = Options(Argument(arguments, 1), Strategy);
        JsFunction? writableSize = FunctionOf(ofWritable, "size", Constructor);
        double writableMark = HighWaterMark(ofWritable, Constructor) ?? 1;
        JsObject? ofReadable = Options(Argument(arguments, 2), Strategy);
        JsFunction? readableSize = FunctionOf(ofReadable, "size", Constructor);
        double readableMark = HighWaterMark(ofReadable, Constructor) ?? 0;
        JsFunction? cancel = FunctionOf(transformer, "cancel", Constructor);
        JsFunction? flush = FunctionOf(transformer, "flush", Constructor);
        if (transformer?.Get("readableType") is { IsUndefined: false })
            throw JsException.Range(Constructor + "Invalid readableType was specified");
        JsFunction? start = FunctionOf(transformer, "start", Constructor);
        JsFunction? transform = FunctionOf(transformer, "transform", Constructor);
        if (transformer?.Get("writableType") is { IsUndefined: false })
            throw JsException.Range(Constructor + "Invalid writableType was specified");
        var stream = new DomTransform(
            this,
            Realm.PrototypeFor(newTarget, _transformPrototype),
            (writableMark, writableSize),
            (readableMark, readableSize)
        );
        JsValue controller = new DomTransformController(_transformControllerPrototype, stream).AsValue();
        // The controller may be used from start on, whose promise both sides wait for.
        var started = new JsPromise(Realm.PromisePrototype);
        stream.Start(new ScriptTransformer(this, given, controller, transform, flush, cancel), started);
        Realm.ResolvePromise(started, start?.Call(given, [controller]) ?? JsValue.Undefined);
        return stream.AsValue();
    }

    private void AddCoders()
    {
        JsObject decoders = AddCoder(
            "TextDecoderStream",
            (arguments, prototype) =>
            {
                DomTextDecoder decoder = NewDecoder(Realm, arguments, prototype, "TextDecoderStream");
                return new DomCoder(prototype, Coded(new TextDecoding(decoder)), decoder);
            }
        );
        Getter(decoders, "encoding", static (_, self, _) => DecoderOf(self).Name);
        Getter(decoders, "fatal", static (_, self, _) => DecoderOf(self).IsFatal);
        Getter(decoders, "ignoreBOM", static (_, self, _) => DecoderOf(self).IgnoresMark);
        JsObject encoders = AddCoder(
            "TextEncoderStream",
            (_, prototype) => new DomCoder(prototype, Coded(new TextEncoding(this)), null)
        );
        Getter(encoders, "encoding", static (_, self, _) => Receiver<DomCoder>(self) is null ? "" : "utf-8");
        AddCoder(
            "CompressionStream",
            (arguments, prototype) =>
                new DomCoder(prototype, Coded(new Packing(this, FormatOf(arguments, "CompressionStream"))), null),
            length: 1
        );
        AddCoder(
            "DecompressionStream",
            (arguments, prototype) =>
                new DomCoder(prototype, Coded(new Unpacking(this, FormatOf(arguments, "DecompressionStream"))), null),
            length: 1
        );

        static DomTextDecoder DecoderOf(JsValue self) =>
            Receiver<DomCoder>(self).Decoder ?? throw JsException.Type("Illegal invocation");
    }

    private delegate DomCoder NewCoder(ReadOnlySpan<JsValue> arguments, JsObject prototype);

    private JsObject AddCoder(string name, NewCoder make, int length = 0)
    {
        var coders = new JsObject(Realm.ObjectPrototype);
        Interface(
            name,
            coders,
            null,
            (_, arguments, newTarget) => make(arguments, Realm.PrototypeFor(newTarget, coders)).AsValue(),
            length
        );
        Getter(coders, "readable", static (_, self, _) => Receiver<DomCoder>(self).Stream.Readable.AsValue());
        Getter(coders, "writable", static (_, self, _) => Receiver<DomCoder>(self).Stream.Writable.AsValue());
        return coders;
    }

    private DomTransform Coded(Transformer transformer)
    {
        var stream = new DomTransform(this, _transformPrototype, (1, null), (0, null));
        stream.Start(transformer, null);
        return stream;
    }

    private string FormatOf(ReadOnlySpan<JsValue> arguments, string name)
    {
        RequireArguments(arguments, 1, name);
        string format = Text(Realm, arguments[0]);
        return format is "gzip" or "deflate" or "deflate-raw"
            ? format
            : throw JsException.Type(
                $"Failed to construct '{name}': The provided value '{RuntimeIssues.Cut(format)}' is not a valid enum value of type CompressionFormat."
            );
    }

    // The bytes of a chunk that has to have some.
    private static ReadOnlySpan<byte> BytesOf(JsValue chunk) =>
        Realm.TryGetBytes(chunk, out ReadOnlySpan<byte> bytes)
            ? bytes
            : throw JsException.Type("The provided value is not of type '(ArrayBuffer or ArrayBufferView)'.");

    private sealed class DomTransformController(JsObject prototype, DomTransform stream) : JsObject(prototype)
    {
        public DomTransform Stream { get; } = stream;

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(Stream);
        }
    }

    /// <summary>One of the page's own transform streams.</summary>
    private sealed class DomCoder(JsObject prototype, DomTransform stream, DomTextDecoder? decoder) : JsObject(prototype)
    {
        public DomTransform Stream { get; } = stream;

        public DomTextDecoder? Decoder { get; } = decoder;

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(Stream);
            tracer.Visit(Decoder);
        }
    }

    private sealed class ScriptTransformer(
        DomBindings dom,
        JsValue transformer,
        JsValue controller,
        JsFunction? transform,
        JsFunction? flush,
        JsFunction? cancel
    ) : Transformer
    {
        public override JsPromise? Transform(DomTransform stream, JsValue chunk)
        {
            if (transform is not null)
                return Call(transform, [chunk, controller]);
            stream.Enqueue(chunk);
            return null;
        }

        public override JsPromise? Flush(DomTransform stream) => flush is null ? null : Call(flush, [controller]);

        public override JsPromise? Cancel(JsValue reason) => cancel is null ? null : Call(cancel, [reason]);

        public override void Trace(HeapTracer tracer)
        {
            tracer.Visit(transformer);
            tracer.Visit(controller);
            tracer.Visit(transform);
            tracer.Visit(flush);
            tracer.Visit(cancel);
        }

        private JsPromise Call(JsFunction function, JsValue[] arguments) =>
            dom.Realm.PromiseForAwait(function.Call(transformer, arguments));
    }

    private sealed class TextDecoding(DomTextDecoder decoder) : Transformer
    {
        public override JsPromise? Transform(DomTransform stream, JsValue chunk)
        {
            Give(stream, BytesOf(chunk), goesOn: true);
            return null;
        }

        public override JsPromise? Flush(DomTransform stream)
        {
            Give(stream, default, goesOn: false);
            return null;
        }

        public override void Trace(HeapTracer tracer) => tracer.Visit(decoder);

        private void Give(DomTransform stream, ReadOnlySpan<byte> bytes, bool goesOn)
        {
            Charge(bytes.Length);
            string text = decoder.Decode(bytes, goesOn) ?? throw JsException.Type("The encoded data was not valid.");
            if (text.Length > 0)
                stream.Enqueue(text);
        }
    }

    private sealed class TextEncoding(DomBindings dom) : Transformer
    {
        // The first half of a character whose second half a later chunk has.
        private string _half = "";

        public override JsPromise? Transform(DomTransform stream, JsValue chunk)
        {
            string text = _half + Text(dom.Realm, chunk);
            _half = "";
            if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
                (_half, text) = (text[^1..], text[..^1]);
            if (text.Length > 0)
                stream.Enqueue(NewBytes(dom.Realm, Utf8(text)).AsValue());
            return null;
        }

        public override JsPromise? Flush(DomTransform stream)
        {
            if (_half.Length > 0)
                stream.Enqueue(NewBytes(dom.Realm, Encoding.UTF8.GetBytes("\uFFFD")).AsValue());
            return null;
        }
    }

    private sealed class Packing(DomBindings dom, string format) : Transformer
    {
        private readonly StreamPacker _packer = new(format);

        public override JsPromise? Transform(DomTransform stream, JsValue chunk)
        {
            ReadOnlySpan<byte> bytes = BytesOf(chunk);
            Heap.Step(1 + bytes.Length / 256);
            Give(stream, _packer.Pack(bytes));
            return null;
        }

        public override JsPromise? Flush(DomTransform stream)
        {
            Give(stream, _packer.End());
            return null;
        }

        public override void Trace(HeapTracer tracer) => tracer.Add(StreamPacker.OwnBytes);

        private void Give(DomTransform stream, byte[] packed)
        {
            if (packed.Length == 0)
                return;
            Heap.Allocate(Heap.HeaderBytes + packed.Length);
            stream.Enqueue(NewBytes(dom.Realm, packed).AsValue());
        }
    }

    private sealed class Unpacking(DomBindings dom, string format) : Transformer
    {
        private readonly StreamUnpacker _unpacker = new(format);

        public override JsPromise? Transform(DomTransform stream, JsValue chunk)
        {
            ReadOnlySpan<byte> bytes = BytesOf(chunk);
            try
            {
                _unpacker.Feed(bytes);
                while (_unpacker.Next() is { } part)
                {
                    // Little can become very much: each part counts before the next one is made.
                    Heap.Step(1 + part.Length / 1024);
                    Heap.Allocate(Heap.HeaderBytes + part.Length);
                    stream.Enqueue(NewBytes(dom.Realm, part).AsValue());
                }
            }
            catch (InvalidDataException)
            {
                throw Refusal();
            }
            return null;
        }

        public override JsPromise? Flush(DomTransform stream)
        {
            try
            {
                _unpacker.End();
            }
            catch (InvalidDataException)
            {
                throw Refusal();
            }
            return null;
        }

        public override void Trace(HeapTracer tracer) => tracer.Add(StreamUnpacker.OwnBytes);

        private static JsException Refusal() => JsException.Type("The compressed data was not valid.");
    }
}
