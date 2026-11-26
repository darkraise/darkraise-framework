using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats.WebP;

internal static class RiffKit
{
    private const int Vp8lHeaderBytes = 5;

    // A RIFF/WEBP/VP8L still whose payload is the five-byte VP8L header (signature 0x2F, width - 1, height - 1,
    // alpha hint) followed by the pixels verbatim: the container reads it, libwebp cannot decode it.
    public static byte[] Vp8lStill(ReadOnlySpan<byte> bgraStraight, SizeI size)
    {
        int payload = Vp8lHeaderBytes + bgraStraight.Length;
        var file = new byte[12 + 8 + payload + (payload & 1)];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        "VP8L"u8.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), (uint)payload);
        file[20] = 0x2F;
        uint bits = (uint)(size.Width - 1) | ((uint)(size.Height - 1) << 14) | (1u << 28);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(21), bits);
        bgraStraight.CopyTo(file.AsSpan(25));
        return file;
    }

    public static byte[] Vp8lPixels(ReadOnlySpan<byte> stillFile)
    {
        uint payload = BinaryPrimitives.ReadUInt32LittleEndian(stillFile[16..]);
        return stillFile.Slice(25, (int)payload - Vp8lHeaderBytes).ToArray();
    }

    public static byte[] U16(int v) => [(byte)v, (byte)(v >> 8)];

    public static byte[] U24(int v) => [(byte)v, (byte)(v >> 8), (byte)(v >> 16)];

    public static byte[] U32(int v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, v);
        return b;
    }

    public static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public static byte[] Chunk(string id, params byte[][] payload)
    {
        byte[] data = Concat(payload);
        return Concat(Encoding.ASCII.GetBytes(id), U32(data.Length), data, new byte[data.Length % 2]);
    }

    public static byte[] Riff(params byte[][] chunks)
    {
        byte[] body = Concat(Encoding.ASCII.GetBytes("WEBP"), Concat(chunks));
        return Concat(Encoding.ASCII.GetBytes("RIFF"), U32(body.Length), body);
    }

    public static byte[] Vp8x(byte flags, int width, int height) =>
        Chunk("VP8X", new byte[] { flags, 0, 0, 0 }, U24(width - 1), U24(height - 1));

    // A key frame header for the given size followed by filler; enough for a reader of sizes, not decodable.
    public static byte[] Vp8Payload(int width, int height) =>
        Concat(new byte[] { 0x10, 0x02, 0x00, 0x9D, 0x01, 0x2A }, U16(width), U16(height), new byte[4]);

    public static byte[] AnmfPayload(
        int xField,
        int yField,
        int width,
        int height,
        int durationMs,
        byte flags,
        params byte[][] data
    ) => Concat(U24(xField), U24(yField), U24(width - 1), U24(height - 1), U24(durationMs), new byte[] { flags }, Concat(data));

    public static List<(string Id, byte[] Payload)> Walk(byte[] file)
    {
        var chunks = new List<(string, byte[])>();
        int pos = 12;
        while (pos + 8 <= file.Length)
        {
            string id = Encoding.ASCII.GetString(file, pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(pos + 4));
            chunks.Add((id, file[(pos + 8)..(pos + 8 + size)]));
            pos += 8 + size + (size & 1);
        }
        return chunks;
    }
}
