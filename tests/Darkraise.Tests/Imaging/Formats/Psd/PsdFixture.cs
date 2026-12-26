using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats.Psd;

/// <summary>RGB documents <c>PsdWriter</c> cannot make: 16 bits, any compression, relocated records, any channel ids.</summary>
internal static class PsdFixture
{
    internal sealed record Channel(short Id, byte[] Data);

    internal sealed record Layer(string Name, RectI Bounds, Channel[] Channels)
    {
        public string BlendKey { get; init; } = "norm";

        public uint? Section { get; init; }

        public RectI? Mask { get; init; }
    }

    /// <summary>One plane as a layer stores it: its method in two bytes, then its samples.</summary>
    internal static byte[] Plane(int compression, int height, byte[] samples)
    {
        using var stream = new MemoryStream();
        stream.Write([0, (byte)compression]);
        int rowBytes = samples.Length / height;
        switch (compression)
        {
            case 0:
                stream.Write(samples);
                break;
            case 1:
                byte[][] rows = [.. samples.Chunk(rowBytes).Select(Literals)];
                foreach (byte[] row in rows)
                    U16(stream, row.Length);
                foreach (byte[] row in rows)
                    stream.Write(row);
                break;
            default:
                using (var zlib = new ZLibStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
                    zlib.Write(samples);
                break;
        }
        return stream.ToArray();
    }

    /// <summary>A document of <paramref name="layers"/>, bottom first, over a composite stored without compression.</summary>
    internal static byte[] Document(SizeI canvas, int depth, Layer[] layers, bool relocated = false, byte[]? composite = null)
    {
        using var records = new MemoryStream();
        U16(records, layers.Length);
        foreach (Layer layer in layers)
            Record(records, layer);
        foreach (Channel channel in layers.SelectMany(layer => layer.Channels))
            records.Write(channel.Data);
        if (records.Length % 2 != 0)
            records.WriteByte(0);

        using var section = new MemoryStream();
        U32(section, relocated ? 0 : records.Length);
        if (relocated)
        {
            U32(section, 0);
            section.Write("8BIMLr16"u8);
            U32(section, records.Length);
        }
        records.WriteTo(section);

        using var file = new MemoryStream();
        file.Write("8BPS"u8);
        U16(file, 1);
        file.Write(new byte[6]);
        U16(file, 3);
        U32(file, canvas.Height);
        U32(file, canvas.Width);
        U16(file, depth);
        U16(file, 3);
        U32(file, 0);
        U32(file, 0);
        U32(file, section.Length);
        section.WriteTo(file);
        file.Write(composite ?? [0, 0, .. new byte[3 * canvas.Width * canvas.Height * (depth / 8)]]);
        return file.ToArray();
    }

    private static void Record(MemoryStream stream, Layer layer)
    {
        Rectangle(stream, layer.Bounds);
        U16(stream, layer.Channels.Length);
        foreach (Channel channel in layer.Channels)
        {
            U16(stream, channel.Id);
            U32(stream, channel.Data.Length);
        }
        stream.Write("8BIM"u8);
        stream.Write(System.Text.Encoding.ASCII.GetBytes(layer.BlendKey));
        stream.Write([255, 0, 0, 0]);

        using var extra = new MemoryStream();
        U32(extra, layer.Mask is null ? 0 : 20);
        if (layer.Mask is { } mask)
        {
            Rectangle(extra, mask);
            extra.Write([255, 0, 0, 0]);
        }
        U32(extra, 0);
        byte[] name = System.Text.Encoding.Latin1.GetBytes(layer.Name);
        extra.WriteByte((byte)name.Length);
        extra.Write(name);
        while (extra.Length % 4 != 0)
            extra.WriteByte(0);
        if (layer.Section is { } section)
        {
            extra.Write("8BIMlsct"u8);
            U32(extra, 4);
            U32(extra, section);
        }
        U32(stream, extra.Length);
        extra.WriteTo(stream);
    }

    private static byte[] Literals(byte[] row)
    {
        var packed = new List<byte>();
        foreach (byte[] run in row.Chunk(128))
        {
            packed.Add((byte)(run.Length - 1));
            packed.AddRange(run);
        }
        return [.. packed];
    }

    private static void Rectangle(MemoryStream stream, RectI r)
    {
        U32(stream, r.Y);
        U32(stream, r.X);
        U32(stream, r.Y + r.Height);
        U32(stream, r.X + r.Width);
    }

    private static void U16(MemoryStream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, unchecked((ushort)value));
        stream.Write(bytes);
    }

    private static void U32(MemoryStream stream, long value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, unchecked((uint)value));
        stream.Write(bytes);
    }
}
