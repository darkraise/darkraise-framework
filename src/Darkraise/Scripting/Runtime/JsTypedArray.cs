using System.Buffers.Binary;

namespace Darkraise.Scripting.Runtime;

/// <summary>Bytes that a script reads and writes through the views it makes of them.</summary>
internal sealed class JsArrayBuffer : JsObject
{
    /// <summary>Makes a buffer of zeros, which are counted before they are there.</summary>
    public JsArrayBuffer(JsObject prototype, int length)
        : base(prototype)
    {
        Heap.Allocate(Heap.HeaderBytes + length);
        Data = new byte[length];
    }

    /// <summary>Takes bytes that nobody else changes, and that were counted when they came.</summary>
    public JsArrayBuffer(JsObject prototype, byte[] data)
        : base(prototype) => Data = data;

    public byte[] Data { get; }

    public override string Class => "ArrayBuffer";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        if (tracer.FirstVisit(Data))
            tracer.Add(Heap.HeaderBytes + Data.Length);
    }
}

/// <summary>What a typed array holds.</summary>
internal enum ElementKind : byte
{
    Int8,
    Uint8,
    Uint8Clamped,
    Int16,
    Uint16,
    Int32,
    Uint32,
    Float32,
    Float64,
    BigInt64,
    BigUint64,
}

/// <summary>A view of some bytes of a buffer.</summary>
internal abstract class JsBufferView(JsObject prototype, JsArrayBuffer buffer, int offset, int byteLength) : JsObject(prototype)
{
    public JsArrayBuffer Buffer { get; } = buffer;

    public int Offset { get; } = offset;

    public int ByteLength { get; } = byteLength;

    public Span<byte> Bytes => Buffer.Data.AsSpan(Offset, ByteLength);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Buffer);
    }
}

/// <summary>A <c>DataView</c>.</summary>
internal sealed class JsDataView(JsObject prototype, JsArrayBuffer buffer, int offset, int length)
    : JsBufferView(prototype, buffer, offset, length)
{
    public override string Class => "DataView";
}

/// <summary>A view of a buffer as numbers of one kind (ECMAScript §10.4.5): its indices are the elements, and nothing else.</summary>
internal sealed class JsTypedArray(
    Realm realm,
    JsObject prototype,
    ElementKind kind,
    JsArrayBuffer buffer,
    int offset,
    int length
) : JsBufferView(prototype, buffer, offset, length * SizeOf(kind))
{
    public ElementKind Kind { get; } = kind;

    public int Length { get; } = length;

    public override string Class => NameOf(Kind);

    public override bool MayHaveIndices => true;

    public static int SizeOf(ElementKind kind) =>
        kind switch
        {
            ElementKind.Int16 or ElementKind.Uint16 => 2,
            ElementKind.Int32 or ElementKind.Uint32 or ElementKind.Float32 => 4,
            >= ElementKind.Float64 => 8,
            _ => 1,
        };

    public static bool IsOfBigInts(ElementKind kind) => kind >= ElementKind.BigInt64;

    public static string NameOf(ElementKind kind) => $"{kind}Array";

    // A number of an array that holds no BigInts.
    public double this[int index]
    {
        get => Read(Bytes[(index * SizeOf(Kind))..], Kind, isLittleEndian: true);
        set => Write(Bytes[(index * SizeOf(Kind))..], Kind, value, isLittleEndian: true);
    }

    /// <summary>Gets an element of any kind.</summary>
    public JsValue ValueAt(int index) =>
        IsOfBigInts(Kind) ? ReadValue(Bytes[(index * SizeOf(Kind))..], Kind, isLittleEndian: true) : this[index];

    /// <summary>Sets an element to what <see cref="Converted"/> gave.</summary>
    public void SetValueAt(int index, in JsValue value) =>
        WriteValue(Bytes[(index * SizeOf(Kind))..], Kind, value, isLittleEndian: true);

    /// <summary>Makes a value one that an array of a kind holds: a BigInt or a number.</summary>
    public static JsValue Converted(Realm realm, ElementKind kind, JsValue value) =>
        IsOfBigInts(kind) ? JsBigInt.From(JsBigInt.Of(realm, value)) : Operations.ToNumber(realm, value);

    public static JsValue ReadValue(ReadOnlySpan<byte> bytes, ElementKind kind, bool isLittleEndian)
    {
        if (!IsOfBigInts(kind))
            return Read(bytes, kind, isLittleEndian);
        ulong bits = isLittleEndian
            ? BinaryPrimitives.ReadUInt64LittleEndian(bytes)
            : BinaryPrimitives.ReadUInt64BigEndian(bytes);
        return JsBigInt.From(kind == ElementKind.BigInt64 ? (long)bits : bits);
    }

    public static void WriteValue(Span<byte> bytes, ElementKind kind, in JsValue value, bool isLittleEndian)
    {
        if (!IsOfBigInts(kind))
        {
            Write(bytes, kind, value.Number, isLittleEndian);
            return;
        }
        ulong bits = (ulong)(value.AsBigInt & ulong.MaxValue);
        if (isLittleEndian)
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, bits);
        else
            BinaryPrimitives.WriteUInt64BigEndian(bytes, bits);
    }

    public static double Read(ReadOnlySpan<byte> bytes, ElementKind kind, bool isLittleEndian) =>
        kind switch
        {
            ElementKind.Int8 => (sbyte)bytes[0],
            ElementKind.Int16 => isLittleEndian
                ? BinaryPrimitives.ReadInt16LittleEndian(bytes)
                : BinaryPrimitives.ReadInt16BigEndian(bytes),
            ElementKind.Uint16 => isLittleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(bytes)
                : BinaryPrimitives.ReadUInt16BigEndian(bytes),
            ElementKind.Int32 => isLittleEndian
                ? BinaryPrimitives.ReadInt32LittleEndian(bytes)
                : BinaryPrimitives.ReadInt32BigEndian(bytes),
            ElementKind.Uint32 => isLittleEndian
                ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
                : BinaryPrimitives.ReadUInt32BigEndian(bytes),
            ElementKind.Float32 => isLittleEndian
                ? BinaryPrimitives.ReadSingleLittleEndian(bytes)
                : BinaryPrimitives.ReadSingleBigEndian(bytes),
            ElementKind.Float64 => isLittleEndian
                ? BinaryPrimitives.ReadDoubleLittleEndian(bytes)
                : BinaryPrimitives.ReadDoubleBigEndian(bytes),
            _ => bytes[0],
        };

    public static void Write(Span<byte> bytes, ElementKind kind, double value, bool isLittleEndian)
    {
        switch (kind)
        {
            case ElementKind.Uint8Clamped:
                // Math.Round goes to the even one of two, as the standard's ToUint8Clamp does.
                bytes[0] = double.IsNaN(value) ? (byte)0 : (byte)Math.Round(Math.Clamp(value, 0, 255));
                break;
            case ElementKind.Int8 or ElementKind.Uint8:
                bytes[0] = (byte)Operations.ToInt32(value);
                break;
            case ElementKind.Int16 or ElementKind.Uint16:
                if (isLittleEndian)
                    BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)Operations.ToInt32(value));
                else
                    BinaryPrimitives.WriteInt16BigEndian(bytes, (short)Operations.ToInt32(value));
                break;
            case ElementKind.Int32 or ElementKind.Uint32:
                if (isLittleEndian)
                    BinaryPrimitives.WriteInt32LittleEndian(bytes, Operations.ToInt32(value));
                else
                    BinaryPrimitives.WriteInt32BigEndian(bytes, Operations.ToInt32(value));
                break;
            case ElementKind.Float32:
                if (isLittleEndian)
                    BinaryPrimitives.WriteSingleLittleEndian(bytes, (float)value);
                else
                    BinaryPrimitives.WriteSingleBigEndian(bytes, (float)value);
                break;
            default:
                if (isLittleEndian)
                    BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
                else
                    BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
                break;
        }
    }

    /// <summary>Gets an element; undefined past the end.</summary>
    public JsValue At(long index) => (ulong)index < (ulong)Length ? ValueAt((int)index) : JsValue.Undefined;

    /// <summary>Sets an element; one past the end is dropped without a word, once its value was made a number.</summary>
    public void SetAt(long index, JsValue value)
    {
        JsValue element = Converted(realm, Kind, value);
        if ((ulong)index < (ulong)Length)
            SetValueAt((int)index, element);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!IsNumber(key, out long index))
            return base.TryGetOwnProperty(key, out descriptor);
        bool isThere = (ulong)index < (ulong)Length;
        descriptor = isThere ? PropertyDescriptor.Data(ValueAt((int)index)) : default;
        return isThere;
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (!IsNumber(key, out long index))
            return base.DefineOwnProperty(key, descriptor);
        if (descriptor.IsAccessor || (descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0)
            return false;
        // Assignments come here too, for which an index past the end is no error.
        if ((descriptor.Fields & DescriptorFields.Value) != 0)
            SetAt(index, descriptor.Value);
        return true;
    }

    public override bool Delete(in PropertyKey key) =>
        IsNumber(key, out long index) ? (ulong)index >= (ulong)Length : base.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        OrderKeys(keys, Indices(), null);

        IEnumerable<uint> Indices()
        {
            for (int i = 0; i < Length; i++)
                yield return (uint)i;
        }
    }

    public override void Restrict(bool freeze)
    {
        if (freeze && Length > 0)
            throw JsException.Type("Cannot freeze array buffer views with elements");
        base.Restrict(freeze);
    }

    // A key that is a number as String() writes it stands for an element, also where there is none (-1).
    private static bool IsNumber(in PropertyKey key, out long index)
    {
        index = -1;
        if (key.IsSymbol)
            return false;
        if (key.TryGetIndex(out uint found))
        {
            index = found;
            return true;
        }
        string name = key.Name;
        return name.Length > 0
            && (char.IsAsciiDigit(name[0]) || name[0] is '-' or 'I' or 'N')
            && (name == "-0" || NumberFormatter.ToString(Operations.PrimitiveToNumber(name)) == name);
    }
}
