using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Models.Gltf.GltfJson;

namespace Darkraise.Models.Gltf;

/// <summary>A document's buffers, loaded on first use, and its buffer views and accessors read from them.</summary>
internal sealed class GltfBuffers(GltfFiles files, ModelBudget budget, JsonElement root, IByteSource source, GlbChunk? binary)
{
    private const int Float = 5126;

    private readonly JsonElement[] _buffers = [.. Array(root, "buffers")];
    private readonly JsonElement[] _views = [.. Array(root, "bufferViews")];
    private readonly JsonElement[] _accessors = [.. Array(root, "accessors")];
    private readonly (int Count, string Type)?[] _described = new (int, string)?[Length(root, "accessors")];
    private readonly byte[]?[] _loaded = new byte[]?[Length(root, "buffers")];

    public int ViewCount => _views.Length;

    public int AccessorCount => _accessors.Length;

    /// <summary>The bytes of buffer view <paramref name="index"/>, and its stride (0 when it declares none).</summary>
    public (ReadOnlyMemory<byte> Bytes, int Stride) View(int index)
    {
        JsonElement view = _views[index];
        int buffer = RequiredIndex(view, "buffer", _buffers.Length);
        byte[] data = Buffer(buffer);
        long offset = Integer(view, "byteOffset", 0, 0, int.MaxValue);
        long length = RequiredInteger(view, "byteLength", 1, int.MaxValue);
        if (offset + length > data.Length)
            throw Malformed($"buffer view {index} ends at {offset + length}, past buffer {buffer}'s {data.Length} bytes.");
        int stride = (int)Integer(view, "byteStride", 0, 4, 252);
        return (data.AsMemory((int)offset, (int)length), stride);
    }

    /// <summary>Accessor <paramref name="index"/>'s element count and type, without reading it.</summary>
    public (int Count, string Type) Describe(int index)
    {
        if (_described[index] is { } known)
            return known;
        JsonElement accessor = _accessors[index];
        int count = (int)RequiredInteger(accessor, "count", 1, int.MaxValue);
        string type = String(accessor, "type") ?? throw Malformed($"accessor {index} has no type.");
        _described[index] = (count, type);
        return (count, type);
    }

    /// <summary>
    /// Reads accessor <paramref name="index"/> as floats, <paramref name="components"/> per element: integers are
    /// converted, and normalised ones scaled to 0 to 1 (or -1 to 1 when signed).
    /// </summary>
    /// <param name="index">The accessor.</param>
    /// <param name="components">How many values an element has.</param>
    /// <param name="most">Only so many elements from the start are read; the others take neither memory nor time.</param>
    public float[] ReadFloats(int index, int components, int most = int.MaxValue)
    {
        JsonElement accessor = _accessors[index];
        (int count, _) = Describe(index);
        int componentType = (int)RequiredInteger(accessor, "componentType", 0, int.MaxValue);
        int size = ComponentSize(index, componentType);
        bool normalized = Bool(accessor, "normalized", false);
        int taken = Math.Min(count, most);
        ModelBudget.Check((long)taken * components, System.Array.MaxLength, "values in one accessor");
        var result = new float[taken * components];
        Read(
            index,
            accessor,
            count,
            taken,
            size * components,
            (element, bytes) =>
            {
                Span<float> target = result.AsSpan(element * components, components);
                for (int c = 0; c < components; c++)
                    target[c] = Component(bytes[(c * size)..], componentType, normalized);
            }
        );
        return result;
    }

    /// <summary>Reads accessor <paramref name="index"/> as vertex indices.</summary>
    public uint[] ReadIndices(int index)
    {
        JsonElement accessor = _accessors[index];
        (int count, string type) = Describe(index);
        if (type != "SCALAR")
            throw Malformed($"index accessor {index} is {type}.");
        int componentType = (int)RequiredInteger(accessor, "componentType", 0, int.MaxValue);
        int size = IndexSize(componentType) ?? throw Malformed($"index accessor {index} has component type {componentType}.");
        var result = new uint[count];
        Read(index, accessor, count, count, size, (element, bytes) => result[element] = Unsigned(bytes, size));
        return result;
    }

    /// <summary>A copy of buffer view <paramref name="index"/>'s bytes.</summary>
    public byte[] CopyView(int index) => View(index).Bytes.ToArray();

    private delegate void ElementReader(int element, ReadOnlySpan<byte> bytes);

    // The dense elements from the accessor's view (none without one: they are zeros), then its sparse substitutions.
    private void Read(int index, JsonElement accessor, int count, int taken, int elementSize, ElementReader read)
    {
        if (Index(accessor, "bufferView", _views.Length) is { } viewIndex)
        {
            (ReadOnlyMemory<byte> bytes, int stride) = View(viewIndex);
            ReadOnlySpan<byte> span = Elements(index, accessor, bytes.Span, stride, elementSize, count, out int step);
            for (int i = 0; i < taken; i++)
                read(i, span.Slice(i * step, elementSize));
        }

        if (OptionalObject(accessor, "sparse") is not { } sparse)
            return;
        int substituted = (int)RequiredInteger(sparse, "count", 1, count);
        JsonElement indices = GltfJson.Object(sparse, "indices");
        int indexType = (int)RequiredInteger(indices, "componentType", 0, int.MaxValue);
        int indexSize =
            IndexSize(indexType) ?? throw Malformed($"accessor {index}'s sparse indices have component type {indexType}.");
        ReadOnlySpan<byte> indexBytes = Packed(index, indices, substituted, indexSize);
        ReadOnlySpan<byte> values = Packed(index, GltfJson.Object(sparse, "values"), substituted, elementSize);
        // The indices rise strictly, so one below the elements taken stands no later than there.
        for (int k = 0; k < Math.Min(substituted, taken); k++)
        {
            uint element = Unsigned(indexBytes[(k * indexSize)..], indexSize);
            if (element >= count)
                throw Malformed($"accessor {index}'s sparse index {element} is past its {count} elements.");
            if (element < taken)
                read((int)element, values.Slice(k * elementSize, elementSize));
        }
    }

    private ReadOnlySpan<byte> Packed(int index, JsonElement owner, int count, int elementSize)
    {
        ReadOnlySpan<byte> view = View(RequiredIndex(owner, "bufferView", _views.Length)).Bytes.Span;
        long offset = Integer(owner, "byteOffset", 0, 0, int.MaxValue);
        long end = offset + ((long)count * elementSize);
        if (end > view.Length)
            throw Malformed($"accessor {index}'s sparse data ends at {end}, past its buffer view's {view.Length} bytes.");
        return view[(int)offset..(int)end];
    }

    private static int ComponentSize(int index, int componentType) =>
        componentType switch
        {
            5120 or 5121 => 1,
            5122 or 5123 => 2,
            5125 or Float => 4,
            _ => throw Malformed($"accessor {index} has component type {componentType}."),
        };

    private static int? IndexSize(int componentType) =>
        componentType switch
        {
            5121 => 1,
            5123 => 2,
            5125 => 4,
            _ => null,
        };

    private static uint Unsigned(ReadOnlySpan<byte> bytes, int size) =>
        size switch
        {
            1 => bytes[0],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            _ => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
        };

    private static float Component(ReadOnlySpan<byte> bytes, int componentType, bool normalized) =>
        componentType switch
        {
            5120 => normalized ? Math.Max((sbyte)bytes[0] / 127f, -1f) : (sbyte)bytes[0],
            5121 => normalized ? bytes[0] / 255f : bytes[0],
            5122 => normalized
                ? Math.Max(BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32767f, -1f)
                : BinaryPrimitives.ReadInt16LittleEndian(bytes),
            5123 => normalized
                ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) / 65535f
                : BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            5125 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
            _ => BinaryPrimitives.ReadSingleLittleEndian(bytes),
        };

    private static ReadOnlySpan<byte> Elements(
        int index,
        JsonElement accessor,
        ReadOnlySpan<byte> view,
        int stride,
        int elementSize,
        int count,
        out int step
    )
    {
        step = stride == 0 ? elementSize : stride;
        if (step < elementSize)
            throw Malformed($"accessor {index}'s stride {step} is less than its element size {elementSize}.");
        long offset = Integer(accessor, "byteOffset", 0, 0, int.MaxValue);
        long end = offset + ((long)step * (count - 1)) + elementSize;
        if (end > view.Length)
            throw Malformed($"accessor {index} ends at {end}, past its buffer view's {view.Length} bytes.");
        return view[(int)offset..(int)end];
    }

    private byte[] Buffer(int index)
    {
        if (_loaded[index] is { } loaded)
            return loaded;
        JsonElement buffer = _buffers[index];
        long length = RequiredInteger(buffer, "byteLength", 1, long.MaxValue);
        budget.BufferBytes(length);
        byte[] data = String(buffer, "uri") switch
        {
            null => Binary(index, length),
            string uri => files.ReadBuffer(uri, length)
                ?? throw new FileFormatException($"The buffer file '{uri}' was not found."),
        };
        _loaded[index] = data;
        return data;
    }

    private byte[] Binary(int index, long length)
    {
        if (index != 0 || binary is not { } chunk)
            throw Malformed($"buffer {index} has no uri and is not a GLB's binary chunk.");
        if (length > chunk.Length)
            throw Malformed($"buffer 0 declares {length} bytes; the binary chunk holds {chunk.Length}.");
        var data = new byte[length];
        source.ReadAt(chunk.Offset, data);
        return data;
    }
}
