using System.Text;

namespace Darkraise.Tests.Inference.Files;

/// <summary>Writes the parts of a GGUF file, also those that no reader accepts.</summary>
internal static class GgufFile
{
    public const uint U8 = 0,
        I8 = 1,
        U16 = 2,
        I16 = 3,
        U32 = 4,
        I32 = 5,
        Fp32 = 6,
        Bool = 7,
        Str = 8,
        Arr = 9,
        U64 = 10,
        I64 = 11,
        Fp64 = 12;

    public const uint F32 = 0,
        F16 = 1;

    /// <summary>A file whose weights lie one after the other, each at the next multiple of the alignment.</summary>
    public static byte[] Write(byte[][] items, params (string Name, uint Type, ulong[] Sizes, byte[] Data)[] weights) =>
        Write(32, items, weights);

    public static byte[] Write(
        int alignment,
        byte[][] items,
        params (string Name, uint Type, ulong[] Sizes, byte[] Data)[] weights
    )
    {
        List<byte[]> described = [];
        List<byte> data = [];
        foreach ((string name, uint type, ulong[] sizes, byte[] numbers) in weights)
        {
            data.AddRange(new byte[Padding(data.Count, alignment)]);
            described.Add(Weight(name, type, sizes, (ulong)data.Count));
            data.AddRange(numbers);
        }

        byte[] header = Header(items, [.. described]);
        return [.. header, .. new byte[Padding(header.Length, alignment)], .. data];
    }

    public static byte[] Header(byte[][] items, params byte[][] weights) =>
        [.. Start(3, (ulong)weights.Length, (ulong)items.Length), .. items.SelectMany(i => i), .. weights.SelectMany(w => w)];

    public static byte[] Start(uint version, ulong weights, ulong items) =>
        [.. "GGUF"u8, .. BitConverter.GetBytes(version), .. BitConverter.GetBytes(weights), .. BitConverter.GetBytes(items)];

    public static byte[] Weight(string name, uint type, ulong[] sizes, ulong offset) =>
        [
            .. Name(name),
            .. BitConverter.GetBytes((uint)sizes.Length),
            .. sizes.SelectMany(BitConverter.GetBytes),
            .. BitConverter.GetBytes(type),
            .. BitConverter.GetBytes(offset),
        ];

    public static byte[] Item(string key, uint type, byte[] value) => [.. Name(key), .. BitConverter.GetBytes(type), .. value];

    public static byte[] Item(string key, string value) => Item(key, Str, Name(value));

    public static byte[] Item(string key, uint value) => Item(key, U32, BitConverter.GetBytes(value));

    public static byte[] List(string key, uint type, ulong count, params byte[][] values) =>
        Item(key, Arr, List(type, count, values));

    public static byte[] List(uint type, ulong count, params byte[][] values) =>
        [.. BitConverter.GetBytes(type), .. BitConverter.GetBytes(count), .. values.SelectMany(value => value)];

    public static byte[] Name(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return [.. BitConverter.GetBytes((ulong)bytes.Length), .. bytes];
    }

    /// <summary>The items of one part of a split model.</summary>
    public static byte[][] Part(ushort number, ushort count, int weights) =>
        [
            Item("split.no", U16, BitConverter.GetBytes(number)),
            Item("split.count", U16, BitConverter.GetBytes(count)),
            Item("split.tensors.count", I32, BitConverter.GetBytes(weights)),
        ];

    private static int Padding(int length, int alignment) => (alignment - (length % alignment)) % alignment;
}
