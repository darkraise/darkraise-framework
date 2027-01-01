using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Scripting.Runtime;

// ArrayBuffer, the typed arrays and DataView. A buffer keeps its size, and none is shared or
// detached.
internal sealed partial class Realm
{
    private static readonly ElementKind[] Kinds = Enum.GetValues<ElementKind>();

    private readonly JsObject[] _typedPrototypes = new JsObject[Kinds.Length];
    private readonly NativeFunction[] _typedConstructors = new NativeFunction[Kinds.Length];
    private JsObject? _bufferPrototype;
    private JsObject? _dataViewPrototype;
    private JsObject? _typedPrototype;

    private delegate JsValue TypedCall(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments);

    /// <summary>Makes a buffer of bytes that nobody else changes, and that were counted.</summary>
    public JsArrayBuffer NewBuffer(byte[] data) => new(_bufferPrototype!, data);

    /// <summary>Makes a <c>Uint8Array</c> of all bytes of a buffer.</summary>
    public JsTypedArray NewBytes(JsArrayBuffer buffer) =>
        new(this, _typedPrototypes[(int)ElementKind.Uint8], ElementKind.Uint8, buffer, 0, buffer.Data.Length);

    /// <summary>Makes a view of a part of a buffer: a typed array, or a <c>DataView</c> without a kind.</summary>
    public JsBufferView NewView(ElementKind? kind, JsArrayBuffer buffer, int offset, int byteLength) =>
        kind is { } of
            ? new JsTypedArray(this, _typedPrototypes[(int)of], of, buffer, offset, byteLength / JsTypedArray.SizeOf(of))
            : new JsDataView(_dataViewPrototype!, buffer, offset, byteLength);

    /// <summary>Makes a <c>Uint8ClampedArray</c> of zeros.</summary>
    public JsTypedArray NewClamped(int length) => NewTyped(ElementKind.Uint8Clamped, length);

    /// <summary>Gets the bytes of a buffer or of a view of one.</summary>
    public static bool TryGetBytes(JsValue value, out ReadOnlySpan<byte> bytes)
    {
        bytes = value.ObjectOrNull switch
        {
            JsArrayBuffer buffer => buffer.Data,
            JsBufferView view => view.Bytes,
            _ => default,
        };
        return value.ObjectOrNull is JsArrayBuffer or JsBufferView;
    }

    private void AddBuffers()
    {
        AddArrayBuffer();
        AddTypedArrays();
        AddDataView();
    }

    private void AddArrayBuffer()
    {
        JsObject p = _bufferPrototype = new JsObject(ObjectPrototype);
        NativeFunction constructor = Constructor(
            "ArrayBuffer",
            1,
            p,
            static (_, _, _) => throw JsException.Type("Constructor ArrayBuffer requires 'new'"),
            static (realm, arguments, newTarget) =>
                new JsArrayBuffer(
                    PrototypeFor(newTarget, realm._bufferPrototype!),
                    LengthArgument(realm, Argument(arguments, 0), "Array buffer allocation failed")
                ).AsValue()
        );
        Method(constructor, "isView", 1, static (_, _, arguments) => Argument(arguments, 0).ObjectOrNull is JsBufferView);
        Accessor(constructor, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);
        Accessor(p, "byteLength", "byteLength", static (_, self, _) => BufferThis(self, "byteLength").Data.Length);
        Method(
            p,
            "slice",
            2,
            static (realm, self, arguments) =>
            {
                JsArrayBuffer buffer = BufferThis(self, "slice");
                int length = buffer.Data.Length;
                int start = (int)Position(realm, arguments, 0, length, 0);
                int end = (int)Position(realm, arguments, 1, length, length);
                var made = new JsArrayBuffer(realm._bufferPrototype!, Math.Max(0, end - start));
                Heap.Step(1 + made.Data.Length / 4096);
                buffer.Data.AsSpan(start, made.Data.Length).CopyTo(made.Data);
                return made.AsValue();
            }
        );
        p.Add(SymbolToStringTag, "ArrayBuffer", PropertyFlags.Configurable);
    }

    private static JsArrayBuffer BufferThis(JsValue self, string name) =>
        self.ObjectOrNull as JsArrayBuffer
        ?? throw JsException.Type(
            $"Method ArrayBuffer.prototype.{name} called on incompatible receiver {Operations.Describe(self)}"
        );

    // ToIndex, held to what an array may have.
    private static int LengthArgument(Realm realm, JsValue given, string failed)
    {
        double length = given.IsUndefined ? 0 : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, given));
        return length >= 0 && length <= Array.MaxLength ? (int)length : throw JsException.Range(failed);
    }

    private void AddTypedArrays()
    {
        JsObject p = _typedPrototype = new JsObject(ObjectPrototype);
        // %TypedArray%, which no name leads to.
        var shared = new NativeFunction(
            this,
            "TypedArray",
            0,
            static (_, _, _) => throw JsException.Type("Abstract class TypedArray not directly constructable"),
            static (_, _, _) => throw JsException.Type("Abstract class TypedArray not directly constructable")
        );
        shared.Add("prototype", p.AsValue(), PropertyFlags.None);
        p.Add("constructor", shared.AsValue(), PropertyFlags.Hidden);
        Accessor(shared, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);
        Method(shared, "from", 1, static (realm, self, arguments) => TypedFrom(realm, self, arguments));
        Method(shared, "of", 0, static (realm, self, arguments) => TypedOf(realm, self, arguments));
        foreach (ElementKind kind in Kinds)
        {
            var own = new JsObject(p);
            _typedPrototypes[(int)kind] = own;
            string name = JsTypedArray.NameOf(kind);
            NativeFunction constructor = Constructor(
                name,
                3,
                own,
                (_, _, _) => throw JsException.Type($"Constructor {name} requires 'new'"),
                (realm, arguments, newTarget) => realm.NewTyped(kind, PrototypeFor(newTarget, own), arguments).AsValue()
            );
            _typedConstructors[(int)kind] = constructor;
            constructor.SetPrototype(shared);
            constructor.Add("BYTES_PER_ELEMENT", JsTypedArray.SizeOf(kind), PropertyFlags.None);
            own.Add("BYTES_PER_ELEMENT", JsTypedArray.SizeOf(kind), PropertyFlags.None);
        }
        Accessor(p, "buffer", "buffer", static (_, self, _) => TypedThis(self, "buffer").Buffer.AsValue());
        Accessor(p, "byteLength", "byteLength", static (_, self, _) => TypedThis(self, "byteLength").ByteLength);
        Accessor(p, "byteOffset", "byteOffset", static (_, self, _) => TypedThis(self, "byteOffset").Offset);
        Accessor(p, "length", "length", static (_, self, _) => TypedThis(self, "length").Length);
        Accessor(
            p,
            SymbolToStringTag,
            "[Symbol.toStringTag]",
            static (_, self, _) => self.ObjectOrNull is JsTypedArray array ? array.Class : JsValue.Undefined
        );
        AddTypedMethods();
    }

    private static JsTypedArray TypedThis(JsValue self, string name) =>
        self.ObjectOrNull as JsTypedArray ?? throw JsException.Type($"{name}: this is not a typed array.");

    private NativeFunction TypedMethod(string name, int length, TypedCall call) =>
        Method(_typedPrototype!, name, length, (realm, self, arguments) => call(realm, TypedThis(self, name), arguments));

    private void AddTypedMethods()
    {
        JsObject p = _typedPrototype!;
        TypedMethod("at", 1, static (realm, array, arguments) => At(realm, array, arguments));
        TypedMethod("copyWithin", 2, CopyWithinTyped);
        TypedMethod("entries", 0, static (realm, array, _) => Iterate(realm, array, IterationKind.Entries));
        TypedMethod("every", 1, static (realm, array, arguments) => Every(realm, array, arguments));
        TypedMethod("fill", 1, FillTyped);
        TypedMethod("filter", 1, FilterTyped);
        TypedMethod("find", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: false).Value);
        TypedMethod("findIndex", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: false).Index);
        TypedMethod("findLast", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: true).Value);
        TypedMethod("findLastIndex", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: true).Index);
        TypedMethod("forEach", 1, static (realm, array, arguments) => ForEach(realm, array, arguments));
        TypedMethod("includes", 1, static (realm, array, arguments) => Includes(realm, array, arguments));
        TypedMethod("indexOf", 1, static (realm, array, arguments) => IndexOf(realm, array, arguments));
        TypedMethod("join", 1, static (realm, array, arguments) => Join(realm, array, Argument(arguments, 0)));
        TypedMethod("keys", 0, static (realm, array, _) => Iterate(realm, array, IterationKind.Keys));
        TypedMethod("lastIndexOf", 1, static (realm, array, arguments) => LastIndexOf(realm, array, arguments));
        TypedMethod("map", 1, MapTyped);
        TypedMethod("reduce", 1, static (realm, array, arguments) => Reduce(realm, array, arguments, right: false));
        TypedMethod("reduceRight", 1, static (realm, array, arguments) => Reduce(realm, array, arguments, right: true));
        TypedMethod("reverse", 0, static (_, array, _) => Reversed(array).AsValue());
        TypedMethod("set", 1, SetTyped);
        TypedMethod("slice", 2, SliceTyped);
        TypedMethod("some", 1, static (realm, array, arguments) => Some(realm, array, arguments));
        TypedMethod("sort", 1, static (realm, array, arguments) => SortTyped(realm, array, Comparison(arguments)).AsValue());
        TypedMethod("subarray", 2, Subarray);
        TypedMethod("toLocaleString", 0, static (realm, array, _) => Join(realm, array, ",", locale: true));
        TypedMethod("toReversed", 0, static (realm, array, _) => Reversed(realm.Copy(array)).AsValue());
        TypedMethod(
            "toSorted",
            1,
            static (realm, array, arguments) =>
            {
                JsFunction? compare = Comparison(arguments);
                return SortTyped(realm, realm.Copy(array), compare).AsValue();
            }
        );
        TypedMethod(
            "with",
            2,
            static (realm, array, arguments) =>
            {
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                JsValue value = JsTypedArray.Converted(realm, array.Kind, Argument(arguments, 1));
                if (index < 0)
                    index += array.Length;
                if (!(index >= 0 && index < array.Length))
                    throw JsException.Range("Invalid typed array index");
                JsTypedArray copy = realm.Copy(array);
                copy.SetValueAt((int)index, value);
                return copy.AsValue();
            }
        );
        NativeFunction values = TypedMethod("values", 0, static (realm, array, _) => Iterate(realm, array, IterationKind.Values));
        p.Add(SymbolIterator, values.AsValue(), PropertyFlags.Hidden);
        p.Add("toString", ArrayPrototype.Get("toString"), PropertyFlags.Hidden);
    }

    private static JsValue Iterate(Realm realm, JsTypedArray array, IterationKind kind) =>
        new ArrayIterator(realm, array, kind).AsValue();

    // Construction.

    private JsTypedArray NewTyped(ElementKind kind, JsObject prototype, int length)
    {
        long bytes = (long)length * JsTypedArray.SizeOf(kind);
        if (bytes > Array.MaxLength)
            throw JsException.Range($"Invalid typed array length: {length}");
        return new JsTypedArray(this, prototype, kind, new JsArrayBuffer(_bufferPrototype!, (int)bytes), 0, length);
    }

    private JsTypedArray NewTyped(ElementKind kind, int length) => NewTyped(kind, _typedPrototypes[(int)kind], length);

    private JsTypedArray NewTyped(ElementKind kind, JsObject prototype, ReadOnlySpan<JsValue> arguments)
    {
        JsValue first = Argument(arguments, 0);
        switch (first.ObjectOrNull)
        {
            case null:
                return NewTyped(
                    kind,
                    prototype,
                    LengthArgument(this, first, $"Invalid typed array length: {Operations.Describe(first)}")
                );
            case JsArrayBuffer buffer:
                return ViewOf(kind, prototype, buffer, arguments);
            case JsTypedArray other:
            {
                JsTypedArray made = NewTyped(kind, prototype, other.Length);
                CopyElements(other, made, 0);
                return made;
            }
            case { } source:
            {
                List<JsValue> values = ListOf(source);
                JsTypedArray made = NewTyped(kind, prototype, values.Count);
                for (int i = 0; i < values.Count; i++)
                    made.SetAt(i, values[i]);
                return made;
            }
        }
    }

    // The values of an iterable or of an object with a length.
    private List<JsValue> ListOf(JsObject source)
    {
        var values = new List<JsValue>();
        JsValue method = source.Get(SymbolIterator);
        if (!method.IsNullish)
        {
            if (method.ObjectOrNull is not JsFunction iterate)
                throw JsException.Type($"{Operations.Describe(method)} is not a function");
            IteratorRecord.From(this, source.AsValue(), iterate).ForEach(Add);
            return values;
        }
        long length = Operations.LengthOf(this, source);
        for (long i = 0; i < length; i++)
            Add(ElementAt(source, i));
        return values;

        void Add(JsValue value)
        {
            Heap.Allocate(Heap.ValueBytes);
            values.Add(value);
        }
    }

    private JsTypedArray ViewOf(ElementKind kind, JsObject prototype, JsArrayBuffer buffer, ReadOnlySpan<JsValue> arguments)
    {
        int size = JsTypedArray.SizeOf(kind);
        string name = JsTypedArray.NameOf(kind);
        int offset = LengthArgument(this, Argument(arguments, 1), "Start offset is too large");
        if (offset % size != 0)
            throw JsException.Range($"start offset of {name} should be a multiple of {size}");
        int total = buffer.Data.Length;
        if (Argument(arguments, 2) is { IsUndefined: false } given)
        {
            int length = LengthArgument(this, given, $"Invalid typed array length: {Operations.Describe(given)}");
            return offset + (long)length * size <= total
                ? new JsTypedArray(this, prototype, kind, buffer, offset, length)
                : throw JsException.Range($"Invalid typed array length: {length}");
        }
        if (total % size != 0)
            throw JsException.Range($"byte length of {name} should be a multiple of {size}");
        return offset <= total
            ? new JsTypedArray(this, prototype, kind, buffer, offset, (total - offset) / size)
            : throw JsException.Range($"Start offset {offset} is outside the bounds of the buffer");
    }

    private JsTypedArray Copy(JsTypedArray array)
    {
        JsTypedArray made = NewTyped(array.Kind, array.Length);
        CopyElements(array, made, 0);
        return made;
    }

    // An array of a constructor's own, with room for some elements at least.
    private static JsTypedArray TypedBy(JsValue constructor, int length)
    {
        if (constructor.ObjectOrNull is not JsFunction { IsConstructor: true } function)
            throw JsException.Type($"{Operations.Describe(constructor)} is not a constructor");
        return function.Construct([length], function).ObjectOrNull is JsTypedArray made && made.Length >= length
            ? made
            : throw JsException.Type("The constructor did not make a typed array of this length.");
    }

    // TypedArraySpeciesCreate: an array of the class the source's constructor names.
    private static JsTypedArray TypedLike(Realm realm, JsTypedArray source, int length)
    {
        NativeFunction own = realm._typedConstructors[(int)source.Kind];
        JsObject constructor = realm.SpeciesConstructor(source, own);
        return ReferenceEquals(constructor, own) ? realm.NewTyped(source.Kind, length) : TypedBy(constructor.AsValue(), length);
    }

    private static JsValue TypedFrom(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsValue given = Argument(arguments, 1);
        var map = given.ObjectOrNull as JsFunction;
        if (map is null && !given.IsUndefined)
            throw JsException.Type($"{Operations.Describe(given)} is not a function");
        List<JsValue> values = realm.ListOf(Operations.ToObject(realm, Argument(arguments, 0)));
        JsTypedArray made = TypedBy(self, values.Count);
        for (int i = 0; i < values.Count; i++)
            made.SetAt(i, map is null ? values[i] : map.Call(Argument(arguments, 2), [values[i], i]));
        return made.AsValue();
    }

    private static JsValue TypedOf(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsTypedArray made = TypedBy(self, arguments.Length);
        for (int i = 0; i < arguments.Length; i++)
            made.SetAt(i, arguments[i]);
        return made.AsValue();
    }

    // Elements.

    private static void CopyElements(JsTypedArray from, JsTypedArray to, int at)
    {
        if (JsTypedArray.IsOfBigInts(from.Kind) != JsTypedArray.IsOfBigInts(to.Kind) && from.Length > 0)
            throw JsException.Type("Cannot mix BigInt and other types, use explicit conversions");
        // Both kinds of 64 bits hold the same bytes for a number.
        if (from.Kind == to.Kind || JsTypedArray.IsOfBigInts(from.Kind))
        {
            Heap.Step(1 + from.ByteLength / 4096);
            from.Bytes.CopyTo(to.Bytes[(at * JsTypedArray.SizeOf(to.Kind))..]);
            return;
        }
        // Views of one buffer may overlap.
        if (ReferenceEquals(from.Buffer, to.Buffer))
        {
            Heap.Allocate(from.ByteLength);
            var copy = new JsArrayBuffer(from.Buffer.Prototype!, from.Bytes.ToArray());
            from = new JsTypedArray(null!, from.Prototype!, from.Kind, copy, 0, from.Length);
        }
        for (int i = 0; i < from.Length; i++)
        {
            Heap.Step();
            to[at + i] = from[i];
        }
    }

    private static JsValue SetTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        double at = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 1)));
        if (Argument(arguments, 1).IsUndefined)
            at = 0;
        if (at < 0)
            throw JsException.Range("offset is out of bounds");
        if (Argument(arguments, 0).ObjectOrNull is JsTypedArray other)
        {
            if (at + other.Length > array.Length)
                throw JsException.Range("offset is out of bounds");
            CopyElements(other, array, (int)at);
            return JsValue.Undefined;
        }
        JsObject source = Operations.ToObject(realm, Argument(arguments, 0));
        long length = Operations.LengthOf(realm, source);
        if (at + length > array.Length)
            throw JsException.Range("offset is out of bounds");
        for (long i = 0; i < length; i++)
            array.SetAt((long)at + i, ElementAt(source, i));
        return JsValue.Undefined;
    }

    private static JsValue Subarray(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        int start = (int)Position(realm, arguments, 0, array.Length, 0);
        int end = (int)Position(realm, arguments, 1, array.Length, array.Length);
        int offset = array.Offset + start * JsTypedArray.SizeOf(array.Kind);
        int length = Math.Max(0, end - start);
        NativeFunction own = realm._typedConstructors[(int)array.Kind];
        if (realm.SpeciesConstructor(array, own) is JsFunction constructor && !ReferenceEquals(constructor, own))
            return
                constructor.Construct([array.Buffer.AsValue(), offset, length], constructor)
                    is { ObjectOrNull: JsTypedArray } made
                ? made
                : throw JsException.Type("The constructor did not make a typed array.");
        return new JsTypedArray(
            realm,
            realm._typedPrototypes[(int)array.Kind],
            array.Kind,
            array.Buffer,
            offset,
            length
        ).AsValue();
    }

    private static JsValue SliceTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        int start = (int)Position(realm, arguments, 0, array.Length, 0);
        int end = (int)Position(realm, arguments, 1, array.Length, array.Length);
        int length = Math.Max(0, end - start);
        JsTypedArray made = TypedLike(realm, array, length);
        var part = new JsTypedArray(
            realm,
            array.Prototype!,
            array.Kind,
            array.Buffer,
            array.Offset + start * JsTypedArray.SizeOf(array.Kind),
            length
        );
        CopyElements(part, made, 0);
        return made.AsValue();
    }

    private static JsValue CopyWithinTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        int length = array.Length;
        int to = (int)Position(realm, arguments, 0, length, 0);
        int start = (int)Position(realm, arguments, 1, length, 0);
        int end = (int)Position(realm, arguments, 2, length, length);
        int size = JsTypedArray.SizeOf(array.Kind);
        int bytes = Math.Min(end - start, length - to) * size;
        if (bytes > 0)
        {
            Heap.Step(1 + bytes / 4096);
            array.Bytes.Slice(start * size, bytes).CopyTo(array.Bytes[(to * size)..]);
        }
        return array.AsValue();
    }

    private static JsValue FillTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        JsValue value = JsTypedArray.Converted(realm, array.Kind, Argument(arguments, 0));
        int start = (int)Position(realm, arguments, 1, array.Length, 0);
        int end = (int)Position(realm, arguments, 2, array.Length, array.Length);
        for (int i = start; i < end; i++)
        {
            Heap.Pace(i);
            array.SetValueAt(i, value);
        }
        return array.AsValue();
    }

    private static JsTypedArray Reversed(JsTypedArray array)
    {
        for (int i = 0, last = array.Length - 1; i < last; i++, last--)
        {
            Heap.Pace(i);
            JsValue moved = array.ValueAt(i);
            array.SetValueAt(i, array.ValueAt(last));
            array.SetValueAt(last, moved);
        }
        return array;
    }

    private static JsFunction CallbackOf(ReadOnlySpan<JsValue> arguments) =>
        Argument(arguments, 0).ObjectOrNull as JsFunction
        ?? throw JsException.Type($"{Operations.Describe(Argument(arguments, 0))} is not a function");

    private static JsValue MapTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction map = CallbackOf(arguments);
        JsTypedArray made = TypedLike(realm, array, array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            Heap.Step();
            made.SetAt(i, map.Call(Argument(arguments, 1), [array.ValueAt(i), i, array.AsValue()]));
        }
        return made.AsValue();
    }

    private static JsValue FilterTyped(Realm realm, JsTypedArray array, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction keeps = CallbackOf(arguments);
        var kept = new List<JsValue>();
        for (int i = 0; i < array.Length; i++)
        {
            Heap.Step();
            JsValue value = array.ValueAt(i);
            if (!Operations.ToBoolean(keeps.Call(Argument(arguments, 1), [value, i, array.AsValue()])))
                continue;
            Heap.Allocate(Heap.ValueBytes);
            kept.Add(value);
        }
        JsTypedArray made = TypedLike(realm, array, kept.Count);
        for (int i = 0; i < kept.Count; i++)
            made.SetAt(i, kept[i]);
        return made.AsValue();
    }

    private static JsTypedArray SortTyped(Realm realm, JsTypedArray array, JsFunction? compare)
    {
        if (compare is not null)
        {
            Sort(realm, array, [compare.AsValue()]);
            return array;
        }
        Heap.Allocate((long)array.Length * sizeof(double));
        if (JsTypedArray.IsOfBigInts(array.Kind))
        {
            if (array.Kind == ElementKind.BigInt64)
                SortInParts(MemoryMarshal.Cast<byte, long>(array.Bytes), null);
            else
                SortInParts(MemoryMarshal.Cast<byte, ulong>(array.Bytes), null);
            return array;
        }
        var values = new double[array.Length];
        for (int i = 0; i < values.Length; i++)
        {
            Heap.Pace(i);
            values[i] = array[i];
        }
        // NaN after all others, and -0 before 0.
        SortInParts(
            values,
            Comparer<double>.Create(
                static (a, b) =>
                    double.IsNaN(a) || double.IsNaN(b) ? double.IsNaN(a).CompareTo(double.IsNaN(b))
                    : a == 0 && b == 0 ? double.IsNegative(b).CompareTo(double.IsNegative(a))
                    : a.CompareTo(b)
            )
        );
        for (int i = 0; i < values.Length; i++)
        {
            Heap.Pace(i);
            array[i] = values[i];
        }
        return array;
    }

    // .NET sorts without a look at the clock, so it is given parts, which are merged here.
    private static void SortInParts<T>(Span<T> values, Comparer<T>? comparer)
        where T : unmanaged
    {
        const int Part = 1 << 14;
        for (int at = 0; at < values.Length; at += Part)
        {
            Heap.Step(Math.Min(Part, values.Length - at));
            values.Slice(at, Math.Min(Part, values.Length - at)).Sort(comparer);
        }
        if (values.Length <= Part)
            return;
        comparer ??= Comparer<T>.Default;
        Heap.Allocate((long)values.Length * Unsafe.SizeOf<T>());
        Span<T> from = values;
        Span<T> to = new T[values.Length];
        for (long width = Part; width < values.Length; width *= 2)
        {
            for (long start = 0; start < values.Length; start += 2 * width)
            {
                int left = (int)start;
                int middle = (int)Math.Min(start + width, values.Length);
                int end = (int)Math.Min(start + 2 * width, values.Length);
                int right = middle;
                for (int i = left; i < end; i++)
                {
                    Heap.Pace(i);
                    bool takesLeft = left < middle && (right == end || comparer.Compare(from[left], from[right]) <= 0);
                    to[i] = takesLeft ? from[left++] : from[right++];
                }
            }
            Span<T> sorted = to;
            to = from;
            from = sorted;
        }
        if (from != values)
            from.CopyTo(values);
    }

    // DataView.

    private void AddDataView()
    {
        JsObject p = _dataViewPrototype = new JsObject(ObjectPrototype);
        Constructor(
            "DataView",
            1,
            p,
            static (_, _, _) => throw JsException.Type("Constructor DataView requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                if (Argument(arguments, 0).ObjectOrNull is not JsArrayBuffer buffer)
                    throw JsException.Type("First argument to DataView constructor must be an ArrayBuffer");
                JsValue start = Argument(arguments, 1);
                string outside = $"Start offset {Operations.Describe(start)} is outside the bounds of the buffer";
                int offset = LengthArgument(realm, start, outside);
                if (offset > buffer.Data.Length)
                    throw JsException.Range(outside);
                JsValue given = Argument(arguments, 2);
                string tooLong = $"Invalid DataView length {Operations.Describe(given)}";
                int length = given.IsUndefined ? buffer.Data.Length - offset : LengthArgument(realm, given, tooLong);
                if (length > buffer.Data.Length - offset)
                    throw JsException.Range(tooLong);
                return new JsDataView(PrototypeFor(newTarget, realm._dataViewPrototype!), buffer, offset, length).AsValue();
            }
        );
        Accessor(p, "buffer", "buffer", static (_, self, _) => ViewThis(self, "buffer").Buffer.AsValue());
        Accessor(p, "byteLength", "byteLength", static (_, self, _) => ViewThis(self, "byteLength").ByteLength);
        Accessor(p, "byteOffset", "byteOffset", static (_, self, _) => ViewThis(self, "byteOffset").Offset);
        foreach (ElementKind kind in Kinds)
        {
            if (kind == ElementKind.Uint8Clamped)
                continue;
            string get = $"get{kind}";
            string set = $"set{kind}";
            Method(
                p,
                get,
                1,
                (realm, self, arguments) =>
                {
                    JsDataView view = ViewThis(self, get);
                    int at = LengthArgument(realm, Argument(arguments, 0), OutsideView);
                    bool isLittleEndian = Operations.ToBoolean(Argument(arguments, 1));
                    return JsTypedArray.ReadValue(Part(view, at, kind), kind, isLittleEndian);
                }
            );
            Method(
                p,
                set,
                2,
                (realm, self, arguments) =>
                {
                    JsDataView view = ViewThis(self, set);
                    int at = LengthArgument(realm, Argument(arguments, 0), OutsideView);
                    JsValue value = JsTypedArray.Converted(realm, kind, Argument(arguments, 1));
                    bool isLittleEndian = Operations.ToBoolean(Argument(arguments, 2));
                    JsTypedArray.WriteValue(Part(view, at, kind), kind, value, isLittleEndian);
                    return JsValue.Undefined;
                }
            );
        }
        p.Add(SymbolToStringTag, "DataView", PropertyFlags.Configurable);
    }

    private const string OutsideView = "Offset is outside the bounds of the DataView";

    private static Span<byte> Part(JsDataView view, int at, ElementKind kind) =>
        at <= view.ByteLength - JsTypedArray.SizeOf(kind) ? view.Bytes[at..] : throw JsException.Range(OutsideView);

    private static JsDataView ViewThis(JsValue self, string name) =>
        self.ObjectOrNull as JsDataView
        ?? throw JsException.Type(
            $"Method DataView.prototype.{name} called on incompatible receiver {Operations.Describe(self)}"
        );
}
