using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Tests.Models;

/// <summary>A record of a binary FBX file to write: its properties are typed by their .NET types.</summary>
internal sealed record FbxRecord(string Name, object[] Properties, List<FbxRecord> Children)
{
    public FbxRecord(string name, params object[] properties)
        : this(name, properties, []) { }

    public FbxRecord With(params FbxRecord[] children)
    {
        Children.AddRange(children);
        return this;
    }

    /// <summary>A <c>Properties70</c> record of <c>P</c> records: name, type and values.</summary>
    public static FbxRecord Properties70(params (string Name, string Type, object[] Values)[] properties) =>
        new FbxRecord("Properties70").With([
            .. properties.Select(p => new FbxRecord("P", [p.Name, p.Type, "", "A", .. p.Values])),
        ]);

    public static (string, string, object[]) Vector(string name, double x, double y, double z) =>
        (name, name.StartsWith("Lcl ", StringComparison.Ordinal) ? name : "Vector3D", [x, y, z]);

    public static (string, string, object[]) Number(string name, double value) => (name, "double", [value]);

    public static (string, string, object[]) Integer(string name, int value) => (name, "int", [value]);

    public static (string, string, object[]) Colour(string name, double r, double g, double b) => (name, "Color", [r, g, b]);
}

/// <summary>Writes binary FBX files for the reader's tests: a header, records with 32- or 64-bit offsets, a footer.</summary>
internal static class FbxTestFiles
{
    public static byte[] Write(IEnumerable<FbxRecord> roots, int version = 7400, bool compress = false)
    {
        using var stream = new MemoryStream();
        stream.Write("Kaydara FBX Binary  \0"u8);
        stream.Write([0x1A, 0x00]);
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)version);
        stream.Write(number);
        bool wide = version >= 7500;
        foreach (FbxRecord root in roots)
            WriteRecord(stream, root, wide, compress);
        stream.Write(new byte[wide ? 25 : 13]);
        stream.Write(new byte[16]);
        return stream.ToArray();
    }

    /// <summary>A whole file: global settings, the objects and the connections <c>(child, parent, property)</c>.</summary>
    public static byte[] Scene(
        IEnumerable<FbxRecord> objects,
        IEnumerable<(long Child, long Parent, string? Property)> connections,
        FbxRecord? settings = null,
        int version = 7400,
        bool compress = false,
        IEnumerable<FbxRecord>? definitions = null
    )
    {
        settings ??= FbxRecord.Properties70(FbxRecord.Number("UnitScaleFactor", 100));
        List<FbxRecord> roots =
        [
            new FbxRecord("FBXHeaderExtension").With(new FbxRecord("FBXHeaderVersion", 1003)),
            new FbxRecord("GlobalSettings").With(new FbxRecord("Version", 1000), settings),
        ];
        if (definitions is not null)
            roots.Add(new FbxRecord("Definitions").With([.. definitions]));
        roots.Add(new FbxRecord("Objects").With([.. objects]));
        roots.Add(
            new FbxRecord("Connections").With([
                .. connections.Select(link =>
                    link.Property is null
                        ? new FbxRecord("C", "OO", link.Child, link.Parent)
                        : new FbxRecord("C", "OP", link.Child, link.Parent, link.Property)
                ),
            ])
        );
        return Write(roots, version, compress);
    }

    public static FbxRecord Model(long id, string name, string kind = "Mesh", params (string, string, object[])[] properties) =>
        new FbxRecord("Model", id, $"{name}\0\u0001Model", kind).With(
            new FbxRecord("Version", 232),
            FbxRecord.Properties70(properties)
        );

    /// <summary>A mesh geometry; <paramref name="layers"/> are its layer elements.</summary>
    public static FbxRecord Mesh(long id, string name, double[] vertices, int[] polygons, params FbxRecord[] layers) =>
        new FbxRecord("Geometry", id, $"{name}\0\u0001Geometry", "Mesh").With([
            new FbxRecord("Vertices", vertices),
            new FbxRecord("PolygonVertexIndex", polygons),
            .. layers,
        ]);

    public static FbxRecord Layer(
        string element,
        string mapping,
        string reference,
        string dataName,
        object data,
        string? indexName = null,
        int[]? index = null,
        int layer = 0
    )
    {
        var record = new FbxRecord(element, layer).With(
            new FbxRecord("Version", 101),
            new FbxRecord("Name", ""),
            new FbxRecord("MappingInformationType", mapping),
            new FbxRecord("ReferenceInformationType", reference),
            new FbxRecord(dataName, data)
        );
        if (indexName is not null && index is not null)
            record.Children.Add(new FbxRecord(indexName, index));
        return record;
    }

    public static FbxRecord Material(long id, string name, params (string, string, object[])[] properties) =>
        new FbxRecord("Material", id, $"{name}\0\u0001Material", "").With(
            new FbxRecord("ShadingModel", "Phong"),
            FbxRecord.Properties70(properties)
        );

    public static FbxRecord Texture(long id, string name, string fileName, string relativeFileName) =>
        new FbxRecord("Texture", id, $"{name}\0\u0001Texture", "").With(
            new FbxRecord("FileName", fileName),
            new FbxRecord("RelativeFilename", relativeFileName),
            FbxRecord.Properties70()
        );

    public static FbxRecord Video(long id, string name, byte[] content) =>
        new FbxRecord("Video", id, $"{name}\0\u0001Video", "Clip").With(new FbxRecord("Content", content));

    /// <summary>A skin cluster weighing control points for the bone connected under it.</summary>
    public static FbxRecord Cluster(long id, int[] indexes, double[] weights, double[] transform, double[] transformLink) =>
        new FbxRecord("Deformer", id, $"Cluster {id}\0\u0001SubDeformer", "Cluster").With(
            new FbxRecord("Indexes", indexes),
            new FbxRecord("Weights", weights),
            new FbxRecord("Transform", transform),
            new FbxRecord("TransformLink", transformLink)
        );

    public static double[] TranslationMatrix(double x, double y, double z) => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1];

    /// <summary>An animation curve: key times in seconds, values, and one flag and data block per key.</summary>
    public static FbxRecord Curve(long id, double[] seconds, float[] values, int[] flags, float[] data) =>
        new FbxRecord("AnimationCurve", id, "\0\u0001AnimCurve", "").With(
            new FbxRecord("Default", 0.0),
            new FbxRecord("KeyVer", 4009),
            new FbxRecord("KeyTime", seconds.Select(second => (long)Math.Round(second * 46_186_158_000)).ToArray()),
            new FbxRecord("KeyValueFloat", values),
            new FbxRecord("KeyAttrFlags", flags),
            new FbxRecord("KeyAttrDataFloat", data),
            new FbxRecord("KeyAttrRefCount", Enumerable.Repeat(1, flags.Length).ToArray())
        );

    public static FbxRecord CurveNode(long id, string name, double x, double y, double z) =>
        new FbxRecord("AnimationCurveNode", id, $"{name}\0\u0001AnimCurveNode", "").With(
            FbxRecord.Properties70(FbxRecord.Number("d|X", x), FbxRecord.Number("d|Y", y), FbxRecord.Number("d|Z", z))
        );

    public static FbxRecord AnimationLayer(long id, string name, params (string, string, object[])[] properties) =>
        new FbxRecord("AnimationLayer", id, $"{name}\0\u0001AnimLayer", "").With(FbxRecord.Properties70(properties));

    public static FbxRecord Stack(long id, string name) =>
        new FbxRecord("AnimationStack", id, $"{name}\0\u0001AnimStack", "").With(FbxRecord.Properties70());

    /// <summary>A unit quad in the XY plane, as one polygon: control points 0 to 3 counter-clockwise from the origin.</summary>
    public static double[] QuadVertices => [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0];

    private static void WriteRecord(Stream stream, FbxRecord record, bool wide, bool compress)
    {
        long start = stream.Position;
        int offsetSize = wide ? 8 : 4;
        stream.Write(new byte[offsetSize * 3]);
        byte[] name = Encoding.ASCII.GetBytes(record.Name);
        stream.WriteByte((byte)name.Length);
        stream.Write(name);
        long propertiesStart = stream.Position;
        foreach (object property in record.Properties)
            WriteProperty(stream, property, compress);
        long propertiesLength = stream.Position - propertiesStart;
        if (record.Children.Count > 0)
        {
            foreach (FbxRecord child in record.Children)
                WriteRecord(stream, child, wide, compress);
            stream.Write(new byte[wide ? 25 : 13]);
        }

        long end = stream.Position;
        stream.Position = start;
        WriteOffset(stream, end, wide);
        WriteOffset(stream, record.Properties.Length, wide);
        WriteOffset(stream, propertiesLength, wide);
        stream.Position = end;
    }

    private static void WriteOffset(Stream stream, long value, bool wide)
    {
        Span<byte> bytes = stackalloc byte[8];
        if (wide)
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, (ulong)value);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
        stream.Write(bytes[..(wide ? 8 : 4)]);
    }

    private static void WriteProperty(Stream stream, object property, bool compress)
    {
        var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        switch (property)
        {
            case short value:
                writer.Write((byte)'Y');
                writer.Write(value);
                break;
            case bool value:
                writer.Write((byte)'C');
                writer.Write((byte)(value ? 1 : 0));
                break;
            case int value:
                writer.Write((byte)'I');
                writer.Write(value);
                break;
            case float value:
                writer.Write((byte)'F');
                writer.Write(value);
                break;
            case double value:
                writer.Write((byte)'D');
                writer.Write(value);
                break;
            case long value:
                writer.Write((byte)'L');
                writer.Write(value);
                break;
            case string value:
                byte[] text = Encoding.UTF8.GetBytes(value);
                writer.Write((byte)'S');
                writer.Write(text.Length);
                writer.Write(text);
                break;
            case byte[] value:
                writer.Write((byte)'R');
                writer.Write(value.Length);
                writer.Write(value);
                break;
            case float[] values:
                WriteArray(writer, 'f', values.Length, values.SelectMany(BitConverter.GetBytes).ToArray(), compress);
                break;
            case double[] values:
                WriteArray(writer, 'd', values.Length, values.SelectMany(BitConverter.GetBytes).ToArray(), compress);
                break;
            case long[] values:
                WriteArray(writer, 'l', values.Length, values.SelectMany(BitConverter.GetBytes).ToArray(), compress);
                break;
            case int[] values:
                WriteArray(writer, 'i', values.Length, values.SelectMany(BitConverter.GetBytes).ToArray(), compress);
                break;
            case bool[] values:
                WriteArray(writer, 'b', values.Length, [.. values.Select(value => (byte)(value ? 1 : 0))], compress);
                break;
            default:
                throw new ArgumentException($"No FBX property type for {property.GetType()}");
        }

        writer.Flush();
    }

    private static void WriteArray(BinaryWriter writer, char type, int length, byte[] raw, bool compress)
    {
        byte[] stored = raw;
        if (compress)
        {
            using var output = new MemoryStream();
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw);
            stored = output.ToArray();
        }

        writer.Write((byte)type);
        writer.Write(length);
        writer.Write(compress ? 1 : 0);
        writer.Write(stored.Length);
        writer.Write(stored);
    }
}
