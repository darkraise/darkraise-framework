using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Writes <see cref="FbxNode"/> records as a binary FBX file of version 7400, the form <see cref="FbxParser"/> reads:
/// a head, records with 32-bit offsets, arrays packed by zlib, and a foot.
/// </summary>
internal static class FbxBinaryWriter
{
    public const int Version = 7400;

    // The end of a list of records is a record of zeros.
    private const int EndOfRecords = 13;

    // Below this many bytes packing an array gains nothing.
    private const int WorthPacking = 128;

    /// <summary>
    /// The file's id, its time and the first bytes of its foot belong together: a program that checks them wants the foot
    /// that follows from the other two. These three do, and with a time that never changes the same mesh gives the same bytes.
    /// </summary>
    public static readonly byte[] FileId = Convert.FromHexString("28B32AEBB624CCC2BFC8B02AA92BFCF1");

    /// <summary>The time that goes with <see cref="FileId"/>.</summary>
    public const string FileTime = "1970-01-01 10:00:00:000";

    private static readonly byte[] s_foot = Convert.FromHexString("FABCAB09D0C8D466B176FB831CF7267E");
    private static readonly byte[] s_end = Convert.FromHexString("F85A8C6ADEF5D97EECE90CE3758F290B");

    public static void Write(IEnumerable<FbxNode> records, MemoryStream output, CancellationToken cancellationToken)
    {
        output.Write("Kaydara FBX Binary  \0"u8);
        output.Write([0x1A, 0x00]);
        Number(output, Version);
        foreach (FbxNode record in records)
            Record(output, record, cancellationToken);
        output.Write(new byte[EndOfRecords]);

        output.Write(s_foot);
        // Zeros, five at least, up to a multiple of 16.
        output.Write(new byte[5 + (int)((16 - ((output.Position + 5) % 16)) % 16)]);
        Number(output, Version);
        output.Write(new byte[120]);
        output.Write(s_end);
    }

    private static void Record(MemoryStream output, FbxNode record, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long start = output.Position;
        output.Write(new byte[12]);
        output.WriteByte((byte)Encoding.ASCII.GetByteCount(record.Name));
        output.Write(Encoding.ASCII.GetBytes(record.Name));
        long properties = output.Position;
        foreach (object property in record.Properties)
            Property(output, property);
        long size = output.Position - properties;
        foreach (FbxNode child in record.Children)
            Record(output, child, cancellationToken);
        // An empty list is left out, as other files do, but for a layer's: Unity sees no clip where that one is missing.
        if (record.Children.Length > 0 || record.Properties.Length == 0 || record.Name == "AnimationLayer")
            output.Write(new byte[EndOfRecords]);

        long end = output.Position;
        output.Position = start;
        Number(output, (int)end);
        Number(output, record.Properties.Length);
        Number(output, (int)size);
        output.Position = end;
    }

    private static void Property(MemoryStream output, object property)
    {
        Span<byte> value = stackalloc byte[8];
        switch (property)
        {
            case int number:
                output.WriteByte((byte)'I');
                Number(output, number);
                break;
            case long number:
                output.WriteByte((byte)'L');
                BinaryPrimitives.WriteInt64LittleEndian(value, number);
                output.Write(value);
                break;
            case double number:
                output.WriteByte((byte)'D');
                BinaryPrimitives.WriteDoubleLittleEndian(value, number);
                output.Write(value);
                break;
            case bool flag:
                output.WriteByte((byte)'C');
                output.WriteByte(flag ? (byte)1 : (byte)0);
                break;
            case string text:
                Raw(output, 'S', Encoding.UTF8.GetBytes(text));
                break;
            case byte[] raw:
                Raw(output, 'R', raw);
                break;
            case double[] numbers:
                Array(output, 'd', numbers);
                break;
            case int[] numbers:
                Array(output, 'i', numbers);
                break;
            case long[] numbers:
                Array(output, 'l', numbers);
                break;
            case float[] numbers:
                Array(output, 'f', numbers);
                break;
            default:
                throw new ArgumentException($"A record cannot hold a {property.GetType().Name}.", nameof(property));
        }
    }

    private static void Raw(MemoryStream output, char kind, byte[] bytes)
    {
        output.WriteByte((byte)kind);
        Number(output, bytes.Length);
        output.Write(bytes);
    }

    private static void Array<T>(MemoryStream output, char kind, T[] values)
        where T : unmanaged
    {
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("FBX arrays are written on little-endian hosts only.");
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(values.AsSpan());
        bool pack = bytes.Length >= WorthPacking;
        output.WriteByte((byte)kind);
        Number(output, values.Length);
        Number(output, pack ? 1 : 0);
        long at = output.Position;
        Number(output, bytes.Length);
        if (!pack)
        {
            output.Write(bytes);
            return;
        }

        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(bytes);
        long end = output.Position;
        output.Position = at;
        Number(output, (int)(end - at - 4));
        output.Position = end;
    }

    private static void Number(MemoryStream output, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        output.Write(bytes);
    }
}
