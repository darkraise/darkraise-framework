using System.Buffers.Binary;
using System.Text;
using static Darkraise.Tests.Inference.Tokenization.SentencePieceFile;

namespace Darkraise.Tests.Inference.Files;

/// <summary>Writes small ONNX files, also those that no reader accepts.</summary>
internal static class OnnxFile
{
    public const uint F32 = 1;
    public const uint I64 = 7;
    public const uint F16 = 10;

    /// <summary>A model with these parts of its graph.</summary>
    public static byte[] Model(params byte[][] parts) =>
        [.. Number(1, 8), .. Bytes(2, "pytorch"u8.ToArray()), .. Bytes(7, Join(parts)), .. Bytes(8, Number(2, 17))];

    /// <summary>An initializer whose dimensions are a packed list.</summary>
    public static byte[] Weight(string name, uint type, int[] shape, byte[] data) =>
        Bytes(5, Tensor(name, type, shape, Bytes(9, data)));

    public static byte[] Tensor(string name, uint type, int[] shape, byte[] data) =>
        [
            .. shape.Length == 0 ? [] : Bytes(1, [.. shape.SelectMany(dimension => Number(1, (uint)dimension)[1..])]),
            .. Number(2, type),
            .. Bytes(8, Encoding.UTF8.GetBytes(name)),
            .. data,
        ];

    public static byte[] Node(string operation, string name, string[] inputs, string output, params byte[][] attributes) =>
        Bytes(
            1,
            [
                .. inputs.SelectMany(input => Bytes(1, Encoding.UTF8.GetBytes(input))),
                .. Bytes(2, Encoding.UTF8.GetBytes(output)),
                .. Bytes(3, Encoding.UTF8.GetBytes(name)),
                .. Bytes(4, Encoding.UTF8.GetBytes(operation)),
                .. attributes.SelectMany(attribute => Bytes(5, attribute)),
            ]
        );

    public static byte[] Real(string name, float value)
    {
        byte[] number = [(2 << 3) | 5, 0, 0, 0, 0];
        BinaryPrimitives.WriteSingleLittleEndian(number.AsSpan(1), value);
        return [.. Bytes(1, Encoding.UTF8.GetBytes(name)), .. number];
    }

    /// <summary>A constant of whole numbers.</summary>
    public static byte[] Numbers(string output, params long[] values) =>
        Node(
            "Constant",
            "",
            [],
            output,
            [
                .. Bytes(1, "value"u8.ToArray()),
                .. Bytes(5, Tensor("", I64, [values.Length], Bytes(9, [.. values.SelectMany(BitConverter.GetBytes)]))),
            ]
        );

    private static byte[] Join(byte[][] parts) => [.. parts.SelectMany(part => part)];
}
