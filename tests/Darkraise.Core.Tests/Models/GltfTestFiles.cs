using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;

namespace Darkraise.Tests.Models;

/// <summary>Builds small glTF and GLB files in memory and reads them.</summary>
internal static class GltfTestFiles
{
    public static byte[] Glb(string json, byte[]? binary = null)
    {
        byte[] text = Pad(Encoding.UTF8.GetBytes(json), (byte)' ');
        byte[] bin = binary is null ? [] : Pad(binary, 0);
        int length = 12 + 8 + text.Length + (binary is null ? 0 : 8 + bin.Length);
        var file = new byte[length];
        Span<byte> span = file;
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)text.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 0x4E4F534A);
        text.CopyTo(span[20..]);
        if (binary is not null)
        {
            int at = 20 + text.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(span[at..], (uint)bin.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 4)..], 0x004E4942);
            bin.CopyTo(span[(at + 8)..]);
        }

        return file;
    }

    public static byte[] Json(string json) => Encoding.UTF8.GetBytes(json);

    public static string DataUri(byte[] data) => "data:application/octet-stream;base64," + Convert.ToBase64String(data);

    public static byte[] Floats(params float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    public static byte[] UShorts(params ushort[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    public static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];

    public static Model Read(byte[] file, ModelReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new GltfReader().Read(source, options ?? ModelReadOptions.Default, cancellationToken);
    }

    /// <summary>
    /// A one-primitive file whose buffer is <paramref name="buffer"/> as a data URI; <paramref name="body"/> holds the
    /// mesh's primitive, accessors and buffer views (and anything else) as JSON members.
    /// </summary>
    public static byte[] OnePrimitive(byte[] buffer, string body) =>
        Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "scenes": [ { "nodes": [ 0 ] } ],
              "nodes": [ { "mesh": 0 } ],
              "buffers": [ { "byteLength": {{buffer.Length}}, "uri": "{{DataUri(buffer)}}" } ],
              {{body}}
            }
            """
        );

    private static byte[] Pad(byte[] data, byte fill)
    {
        int padded = (data.Length + 3) & ~3;
        var result = new byte[padded];
        data.CopyTo(result, 0);
        result.AsSpan(data.Length).Fill(fill);
        return result;
    }
}
