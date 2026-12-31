using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// TextEncoder and TextDecoder (the Encoding standard's API), the bytes that scripts pass to the page, and
// crypto.getRandomValues, which fills some.
internal sealed partial class DomBindings
{
    // As browsers have it (Web Crypto §10.1.1).
    private const int MaxRandomBytes = 65536;

    private void AddEncoding()
    {
        var encoders = new JsObject(Realm.ObjectPrototype);
        Interface(
            "TextEncoder",
            encoders,
            null,
            (_, _, newTarget) => new DomTextEncoder(Realm.PrototypeFor(newTarget, encoders)).AsValue()
        );
        Getter(encoders, "encoding", static (_, self, _) => Receiver<DomTextEncoder>(self) is null ? "" : "utf-8");
        Method(
            encoders,
            "encode",
            0,
            static (realm, self, arguments) =>
            {
                Receiver<DomTextEncoder>(self);
                string text = Argument(arguments, 0) is { IsUndefined: false } given ? Text(realm, given) : "";
                return NewBytes(realm, Utf8(text)).AsValue();
            }
        );
        Method(
            encoders,
            "encodeInto",
            2,
            static (realm, self, arguments) =>
            {
                Receiver<DomTextEncoder>(self);
                RequireArguments(arguments, 2, "encodeInto", "TextEncoder");
                string text = WellFormed(realm, arguments[0]);
                if (arguments[1].ObjectOrNull is not JsTypedArray { Kind: ElementKind.Uint8 } into)
                    throw JsException.Type(
                        "Failed to execute 'encodeInto' on 'TextEncoder': parameter 2 is not of type 'Uint8Array'."
                    );
                Heap.StepText(text.Length);
                System.Text.Unicode.Utf8.FromUtf16(text, into.Bytes, out int read, out int written);
                var result = new JsObject(realm.ObjectPrototype);
                result.Add("read", read);
                result.Add("written", written);
                return result.AsValue();
            }
        );

        var decoders = new JsObject(Realm.ObjectPrototype);
        Interface(
            "TextDecoder",
            decoders,
            null,
            (realm, arguments, newTarget) =>
                NewDecoder(realm, arguments, Realm.PrototypeFor(newTarget, decoders), "TextDecoder").AsValue()
        );
        Getter(decoders, "encoding", static (_, self, _) => Receiver<DomTextDecoder>(self).Name);
        Getter(decoders, "fatal", static (_, self, _) => Receiver<DomTextDecoder>(self).IsFatal);
        Getter(decoders, "ignoreBOM", static (_, self, _) => Receiver<DomTextDecoder>(self).IgnoresMark);
        Method(
            decoders,
            "decode",
            0,
            static (realm, self, arguments) =>
            {
                DomTextDecoder decoder = Receiver<DomTextDecoder>(self);
                ReadOnlySpan<byte> bytes = default;
                if (Argument(arguments, 0) is { IsUndefined: false } given && !Realm.TryGetBytes(given, out bytes))
                    throw JsException.Type(
                        "Failed to execute 'decode' on 'TextDecoder': parameter 1 is not of type 'ArrayBuffer'."
                    );
                bool goesOn = Operations.ToBoolean(Argument(arguments, 1).ObjectOrNull?.Get("stream") ?? JsValue.Undefined);
                Charge(bytes.Length);
                return decoder.Decode(bytes, goesOn)
                    ?? throw JsException.Type("Failed to execute 'decode' on 'TextDecoder': The encoded data was not valid.");
            }
        );
        Method(
            (JsObject)_crypto.Prototype!,
            "getRandomValues",
            1,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                RequireArguments(arguments, 1, "getRandomValues", "Crypto");
                if (!ReferenceEquals(self.ObjectOrNull, dom._crypto))
                    throw JsException.Type("Illegal invocation");
                if (arguments[0].ObjectOrNull is not JsTypedArray array)
                    throw JsException.Type(
                        "Failed to execute 'getRandomValues' on 'Crypto': parameter 1 is not of type 'ArrayBufferView'."
                    );
                if (array.Kind is ElementKind.Float32 or ElementKind.Float64)
                    throw dom.Error(
                        "TypeMismatchError",
                        "getRandomValues",
                        "Crypto",
                        "The provided array is not one of integers."
                    );
                if (array.ByteLength > MaxRandomBytes)
                    throw dom.Error(
                        "QuotaExceededError",
                        "getRandomValues",
                        "Crypto",
                        $"The ArrayBufferView's byte length ({array.ByteLength}) exceeds the number of bytes of entropy available via this API ({MaxRandomBytes})."
                    );
                dom.Page.FillRandom(array.Bytes);
                return array.AsValue();
            }
        );
    }

    private static T Receiver<T>(JsValue self)
        where T : JsObject => self.ObjectOrNull as T ?? throw JsException.Type("Illegal invocation");

    // The work and the text of reading some bytes as text.
    internal static void Charge(int bytes)
    {
        Heap.Step(1 + bytes / 1024);
        Heap.Allocate(Heap.StringBytes(bytes));
    }

    // Text as UTF-8, whose lone surrogates become U+FFFD.
    internal static byte[] Utf8(string text)
    {
        Heap.StepText(text.Length);
        int length = Encoding.UTF8.GetByteCount(text);
        Heap.Allocate(Heap.HeaderBytes + length);
        return Encoding.UTF8.GetBytes(text);
    }

    // The standard's UTF-8 decode, which takes no other mark for one.
    internal static string TextOf(ReadOnlySpan<byte> bytes)
    {
        Charge(bytes.Length);
        return Encoding.UTF8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes);
    }

    internal static JsTypedArray NewBytes(Realm realm, byte[] bytes) => realm.NewBytes(realm.NewBuffer(bytes));

    private static DomTextDecoder NewDecoder(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject prototype, string name)
    {
        string label = Argument(arguments, 0) is { IsUndefined: false } given ? Text(realm, given) : "utf-8";
        JsObject? options = Options(
            Argument(arguments, 1),
            $"Failed to construct '{name}': The provided value is not of type 'TextDecoderOptions'."
        );
        // One that the standard refuses gives U+FFFD for whole pages, and no decoder.
        if (WebTextDecoder.Find(label) is not { } encoding || encoding.WebName == "replacement")
            throw JsException.Range(
                $"Failed to construct '{name}': The encoding label provided ('{RuntimeIssues.Cut(label)}') is invalid."
            );
        return new DomTextDecoder(
            prototype,
            encoding,
            isFatal: Operations.ToBoolean(options?.Get("fatal") ?? JsValue.Undefined),
            ignoresMark: Operations.ToBoolean(options?.Get("ignoreBOM") ?? JsValue.Undefined)
        );
    }
}

internal sealed class DomTextEncoder(JsObject prototype) : JsObject(prototype);

/// <summary>A decoder of bytes that may come in pieces.</summary>
internal sealed class DomTextDecoder : JsObject
{
    private readonly Decoder _decoder;
    private readonly bool _isTable;
    private bool _isInText;

    public DomTextDecoder(JsObject prototype, Encoding encoding, bool isFatal, bool ignoresMark)
        : base(prototype)
    {
        Name = PageText.NameOf(encoding).ToLowerInvariant();
        (IsFatal, IgnoresMark) = (isFatal, ignoresMark);
        _decoder = encoding.GetDecoder();
        _isTable = encoding.IsSingleByte;
        if (isFatal)
            _decoder.Fallback = DecoderFallback.ExceptionFallback;
    }

    public string Name { get; }

    public bool IsFatal { get; }

    public bool IgnoresMark { get; }

    /// <summary>Reads some bytes; null for those that are none of the encoding, where that is an error.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="goesOn">Whether more come, so that a character cut at the end waits for its rest.</param>
    public string? Decode(ReadOnlySpan<byte> bytes, bool goesOn)
    {
        try
        {
            char[] text = new char[_decoder.GetCharCount(bytes, flush: !goesOn)];
            int length = _decoder.GetChars(bytes, text, flush: !goesOn);
            // A table of single characters has a mark for a byte without one, and no error.
            if (IsFatal && _isTable && text.AsSpan(0, length).Contains('\uFFFD'))
                return null;
            int start = !_isInText && !IgnoresMark && length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            _isInText = goesOn && (_isInText || length > 0);
            return new string(text, start, length - start);
        }
        catch (DecoderFallbackException)
        {
            _decoder.Reset();
            _isInText = false;
            return null;
        }
    }
}
