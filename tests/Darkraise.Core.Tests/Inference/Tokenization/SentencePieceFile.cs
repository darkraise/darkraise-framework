using System.Buffers.Binary;
using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>Writes the files of small SentencePiece models.</summary>
internal static class SentencePieceFile
{
    /// <summary>Which options of the normalizer a small model turns off.</summary>
    public static readonly byte[] NoLeadingSpace = Number(3, 0);
    public static readonly byte[] KeepSpaces = Number(4, 0);

    /// <summary>Fourteen pieces, of which <c>c</c> is unused and <c>xyx</c> always kept whole.</summary>
    public static byte[] Pieces =>
        [
            .. Piece("<unk>", 0, SentencePieceType.Unknown),
            .. Piece("<s>", 0, SentencePieceType.Control),
            .. Piece("</s>", 0, SentencePieceType.Control),
            .. Piece("▁", -3),
            .. Piece("a", -2),
            .. Piece("b", -2.5f),
            .. Piece("ab", -4),
            .. Piece("▁ab", -6),
            .. Piece("aba", -6.5f),
            .. Piece("c", -1, SentencePieceType.Unused),
            .. Piece("xyx", 0, SentencePieceType.UserDefined),
            .. Piece("bb", -5),
            .. Piece("z", -3),
            .. Piece("q", -3),
        ];

    /// <summary>A map from <c>x</c> to <c>z</c> and from <c>y</c> to two spaces and <c>q</c>.</summary>
    public static byte[] CharacterMap
    {
        get
        {
            uint[] units = new uint[256];
            units[0] = 1 << 10;
            units['x' ^ 1] = 'x' | 0x100u | (0xF9u << 10);
            units[('x' ^ 1) ^ 0xF9] = 0x80000000;
            units['y' ^ 1] = 'y' | 0x100u | (0xF9u << 10);
            units[('y' ^ 1) ^ 0xF9] = 0x80000000 | 2;
            return CharacterMapOf(units, "z\0  q\0"u8);
        }
    }

    public static byte[] CharacterMapOf(uint[] units, ReadOnlySpan<byte> replacements)
    {
        byte[] map = new byte[4 + units.Length * 4 + replacements.Length];
        BinaryPrimitives.WriteInt32LittleEndian(map, units.Length * 4);
        for (int i = 0; i < units.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(map.AsSpan(4 + i * 4), units[i]);
        replacements.CopyTo(map.AsSpan(4 + units.Length * 4));
        return map;
    }

    /// <summary>A model with the pieces above.</summary>
    public static byte[] Write(byte[]? trainer = null, byte[]? normalizer = null) =>
        [.. Pieces, .. Bytes(2, trainer ?? []), .. Bytes(3, normalizer ?? [])];

    public static byte[] Piece(string text, float score, SentencePieceType type = SentencePieceType.Normal)
    {
        byte[] number = new byte[5];
        number[0] = (2 << 3) | 5;
        BinaryPrimitives.WriteSingleLittleEndian(number.AsSpan(1), score);
        return Bytes(1, [.. Bytes(1, Encoding.UTF8.GetBytes(text)), .. number, .. Number(3, (uint)type)]);
    }

    public static byte[] Bytes(int field, byte[] content) =>
        [.. Varint((uint)field << 3 | 2), .. Varint((uint)content.Length), .. content];

    public static byte[] Number(int field, uint value) => [.. Varint((uint)field << 3), .. Varint(value)];

    public static SentencePieceModel Read(byte[] file) => SentencePieceModel.Read(file, InferenceLimits.Default);

    private static List<byte> Varint(uint value)
    {
        List<byte> bytes = [];
        for (; value > 0x7F; value >>= 7)
            bytes.Add((byte)(value | 0x80));
        bytes.Add((byte)value);
        return bytes;
    }
}
