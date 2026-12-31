using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Tests.Inference.Files;

/// <summary>Writes the parts of a <c>model.bin</c>, also those that no reader accepts.</summary>
internal static class Ct2File
{
    public const byte F32 = 0,
        I8 = 1,
        I16 = 2,
        I32 = 3,
        F16 = 4,
        BF16 = 5;

    public static byte[] Write(byte[][] variables, params (string Alias, string Target)[] aliases) =>
        [
            .. Header(),
            .. UInt32((uint)variables.Length),
            .. variables.SelectMany(variable => variable),
            .. UInt32((uint)aliases.Length),
            .. aliases.SelectMany(alias => (byte[])[.. Text(alias.Alias), .. Text(alias.Target)]),
        ];

    public static byte[] Header(uint version = 6, string specification = "TransformerSpec", uint revision = 7) =>
        [.. UInt32(version), .. Text(specification), .. UInt32(revision)];

    public static byte[] Variable(string name, byte type, uint[] shape, byte[] data, uint? bytes = null) =>
        [.. Text(name), (byte)shape.Length, .. shape.SelectMany(UInt32), type, .. UInt32(bytes ?? (uint)data.Length), .. data];

    public static byte[] Text(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return [(byte)(bytes.Length + 1), (byte)((bytes.Length + 1) >> 8), .. bytes, 0];
    }

    public static byte[] UInt32(uint value)
    {
        byte[] bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    public static byte[] Floats(params float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    public static byte[] Bytes(params sbyte[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
}
