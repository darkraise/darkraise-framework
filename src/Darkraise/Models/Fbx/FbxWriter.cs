using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Polygons;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Writes a <see cref="PolygonMesh"/> as a binary FBX file (version 7400) that game engines and modelling programs read:
/// its faces as they are, its layers and materials by name, and its empty nodes as children of the mesh. The file has
/// Y up, Z to the front and metres.
/// </summary>
/// <remarks>
/// Colours are written as they are, linear, as an engine wants them that uses them for data such as shade; a reader that
/// takes FBX colours for sRGB, as <see cref="FbxReader"/> does, sees other values. A mesh without normals gets its own, by
/// point. The same mesh gives the same bytes: the file names no time.
/// </remarks>
[Experimental("DRMODEL001")]
public static class FbxWriter
{
    private const string Creator = "Darkraise";
    private const long DocumentId = 1;
    private const long GeometryId = 2;
    private const long MeshId = 3;
    private const long FirstMaterialId = 10;
    private const long FirstNodeId = 100_000;

    // Neither dull nor glossy, a roughness of 0.5: a mesh says nothing of its gloss, and this is what programs give a material
    // that says nothing.
    private const double MiddlingGloss = 25;

    /// <summary>Writes <paramref name="mesh"/> to <paramref name="output"/> as FBX.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="output">The stream the file is written to, from its current position, once all of it is made.</param>
    /// <param name="cancellationToken">Stops the work before anything is written.</param>
    /// <exception cref="ArgumentException">
    /// The mesh's arrays do not fit each other, a number in it is not finite, a node has no turn, or a name holds a zero.
    /// </exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public static void Write(PolygonMesh mesh, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(output);
        mesh.Check();
        using var file = new MemoryStream();
        FbxBinaryWriter.Write(
            [
                Header(),
                Record("FileId", FbxBinaryWriter.FileId),
                Record("CreationTime", FbxBinaryWriter.FileTime),
                Record("Creator", Creator),
                Settings(),
                Documents(),
                Record("References"),
                Definitions(mesh),
                Parent("Objects", [Geometry(mesh, cancellationToken), .. Models(mesh), .. mesh.Materials.Select(Material)]),
                Parent("Connections", [.. Connections(mesh)]),
                Parent("Takes", Record("Current", "")),
            ],
            file,
            cancellationToken
        );
        cancellationToken.ThrowIfCancellationRequested();
        file.WriteTo(output);
    }

    private static FbxNode Header() =>
        Parent(
            "FBXHeaderExtension",
            Record("FBXHeaderVersion", 1003),
            Record("FBXVersion", FbxBinaryWriter.Version),
            Record("EncryptionType", 0),
            Record("Creator", Creator)
        );

    private static FbxNode Settings() =>
        Parent(
            "GlobalSettings",
            Record("Version", 1000),
            Properties(
                Whole("UpAxis", 1),
                Whole("UpAxisSign", 1),
                Whole("FrontAxis", 2),
                Whole("FrontAxisSign", 1),
                Whole("CoordAxis", 0),
                Whole("CoordAxisSign", 1),
                Whole("OriginalUpAxis", -1),
                Whole("OriginalUpAxisSign", 1),
                // In centimetres.
                Number("UnitScaleFactor", 100),
                Number("OriginalUnitScaleFactor", 100)
            )
        );

    private static FbxNode Documents() =>
        Parent(
            "Documents",
            Record("Count", 1),
            new FbxNode("Document", [DocumentId, "Scene", "Scene"], [Record("RootNode", 0L)])
        );

    private static FbxNode Definitions(PolygonMesh mesh)
    {
        List<(string Kind, int Count)> kinds =
        [
            ("GlobalSettings", 1),
            ("Geometry", 1),
            ("Model", 1 + mesh.Nodes.Count),
            ("Material", mesh.Materials.Count),
        ];
        if (mesh.Nodes.Count > 0)
            kinds.Add(("NodeAttribute", mesh.Nodes.Count));
        return Parent(
            "Definitions",
            [
                Record("Version", 100),
                Record("Count", kinds.Sum(kind => kind.Count)),
                .. kinds.Select(kind => new FbxNode("ObjectType", [kind.Kind], [Record("Count", kind.Count)])),
            ]
        );
    }

    private static FbxNode Geometry(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        List<FbxNode> records =
        [
            Properties(),
            Record("GeometryVersion", 124),
            Record("Vertices", Flat(mesh.Points.Span, "point", Turned)),
            Record("PolygonVertexIndex", Faces(mesh)),
            Layer(
                "Smoothing",
                0,
                "",
                102,
                "ByPolygon",
                "Direct",
                Record("Smoothing", Enumerable.Repeat(1, mesh.Sizes.Length).ToArray())
            ),
            Normals(mesh, cancellationToken),
        ];
        for (int i = 0; i < mesh.Colours.Count; i++)
        {
            PolygonLayer<Vector4> layer = mesh.Colours[i];
            records.Add(ByCorner("Color", i, layer.Name, layer.Values.Span, "Colors", v => [v.X, v.Y, v.Z, v.W]));
        }

        for (int i = 0; i < mesh.Uvs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PolygonLayer<Vector2> layer = mesh.Uvs[i];
            records.Add(ByCorner("UV", i, layer.Name, layer.Values.Span, "UV", v => [v.X, v.Y]));
        }

        bool one = mesh.FaceMaterials.Length == 0 || mesh.Materials.Count == 1;
        records.Add(
            Layer(
                "Material",
                0,
                "",
                101,
                one ? "AllSame" : "ByPolygon",
                "IndexToDirect",
                Record("Materials", one ? [0] : mesh.FaceMaterials.ToArray())
            )
        );
        for (int i = 0; i < Math.Max(1, Math.Max(mesh.Uvs.Count, mesh.Colours.Count)); i++)
        {
            List<string> kinds = i == 0 ? ["Normal", "Smoothing"] : [];
            if (i < mesh.Colours.Count)
                kinds.Add("Color");
            if (i < mesh.Uvs.Count)
                kinds.Add("UV");
            if (i == 0)
                kinds.Add("Material");
            records.Add(
                new FbxNode(
                    "Layer",
                    [i],
                    [
                        Record("Version", 100),
                        .. kinds.Select(kind =>
                            Parent("LayerElement", Record("Type", $"LayerElement{kind}"), Record("TypedIndex", i))
                        ),
                    ]
                )
            );
        }

        return new FbxNode("Geometry", [GeometryId, Named(mesh.Name, "Geometry"), "Mesh"], [.. records]);
    }

    /// <summary>The points of the faces' corners; a face's last is given as less than 0, by its bits turned over.</summary>
    private static int[] Faces(PolygonMesh mesh)
    {
        int[] corners = mesh.Corners.ToArray();
        int end = 0;
        foreach (int size in mesh.Sizes.Span)
        {
            end += size;
            corners[end - 1] = ~corners[end - 1];
        }

        return corners;
    }

    private static FbxNode Normals(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        if (mesh.Normals.Length > 0)
            return ByCorner("Normal", 0, "", mesh.Normals.Span, "Normals", Turned);
        Vector3[] own = NormalSmoothing.ByPoint(mesh, cancellationToken);
        return Layer("Normal", 0, "", 101, "ByVertice", "Direct", Record("Normals", Flat(own, "normal", Turned)));
    }

    /// <summary>A layer with a value for each corner: each value once, and which one each corner has.</summary>
    private static FbxNode ByCorner<T>(
        string kind,
        int number,
        string name,
        ReadOnlySpan<T> values,
        string record,
        Func<T, double[]> parts
    )
        where T : unmanaged, IEquatable<T>
    {
        var places = new Dictionary<T, int>();
        var different = new List<T>();
        int[] index = new int[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (!places.TryGetValue(values[i], out index[i]))
            {
                places.Add(values[i], index[i] = different.Count);
                different.Add(values[i]);
            }
        }

        double[] flat = Flat([.. different], $"{kind} value", parts);
        return Layer(
            kind,
            number,
            name,
            101,
            "ByPolygonVertex",
            "IndexToDirect",
            Record(record, flat),
            Record(kind == "Normal" ? "NormalsIndex" : $"{kind}Index", index)
        );
    }

    private static FbxNode Layer(
        string kind,
        int number,
        string name,
        int version,
        string mapping,
        string reference,
        params ReadOnlySpan<FbxNode> data
    ) =>
        new(
            $"LayerElement{kind}",
            [number],
            [
                Record("Version", version),
                Record("Name", name),
                Record("MappingInformationType", mapping),
                Record("ReferenceInformationType", reference),
                .. data,
            ]
        );

    private static IEnumerable<FbxNode> Models(PolygonMesh mesh)
    {
        for (int i = 0; i < mesh.Nodes.Count; i++)
        {
            yield return new FbxNode(
                "NodeAttribute",
                [FirstNodeId + (2 * i) + 1, Named(mesh.Nodes[i].Name, "NodeAttribute"), "Null"],
                [Record("TypeFlags", "Null"), Properties()]
            );
        }

        yield return Model(MeshId, mesh.Name, "Mesh");
        for (int i = 0; i < mesh.Nodes.Count; i++)
        {
            PolygonNode node = mesh.Nodes[i];
            yield return Model(
                FirstNodeId + (2 * i),
                node.Name,
                "Null",
                Moving("Lcl Translation", Flat([node.Place], "node's place", Turned)),
                Moving("Lcl Rotation", Degrees(node)),
                Moving("Lcl Scaling", Flat([new Vector3(node.Scale)], "node's scale", v => [v.X, v.Y, v.Z]))
            );
        }
    }

    private static FbxNode Model(long id, string name, string kind, params ReadOnlySpan<FbxNode> place) =>
        new(
            "Model",
            [id, Named(name, "Model"), kind],
            [
                Record("Version", 232),
                Properties([
                    .. place,
                    Whole("DefaultAttributeIndex", 0),
                    // A child takes its parent's scale along each axis, as in every game engine.
                    Property("InheritType", "enum", "", "", 1),
                ]),
                Record("Shading", true),
                Record("Culling", "CullingOff"),
            ]
        );

    private static FbxNode Material(PolygonMaterial material, int number)
    {
        double[] colour = Flat([material.Colour], "material's colour", v => [v.X, v.Y, v.Z]);
        return new FbxNode(
            "Material",
            [FirstMaterialId + number, Named(material.Name, "Material"), ""],
            [
                Record("Version", 102),
                Record("ShadingModel", "Phong"),
                Record("MultiLayer", 0),
                Properties(
                    Property("DiffuseColor", "Color", "", "A", [.. colour]),
                    Property("EmissiveFactor", "Number", "", "A", 0.0),
                    Property("AmbientFactor", "Number", "", "A", 0.0),
                    Property("SpecularColor", "Color", "", "A", [.. colour]),
                    Property("SpecularFactor", "Number", "", "A", 0.25),
                    Property("Shininess", "Number", "", "A", MiddlingGloss),
                    Property("ShininessExponent", "Number", "", "A", MiddlingGloss),
                    Property("ReflectionFactor", "Number", "", "A", 0.0)
                ),
            ]
        );
    }

    private static IEnumerable<FbxNode> Connections(PolygonMesh mesh)
    {
        yield return Link(MeshId, 0);
        for (int i = 0; i < mesh.Nodes.Count; i++)
            yield return Link(FirstNodeId + (2 * i), MeshId);
        yield return Link(GeometryId, MeshId);
        for (int i = 0; i < mesh.Nodes.Count; i++)
            yield return Link(FirstNodeId + (2 * i) + 1, FirstNodeId + (2 * i));
        for (int i = 0; i < mesh.Materials.Count; i++)
            yield return Link(FirstMaterialId + i, MeshId);

        static FbxNode Link(long child, long parent) => Record("C", "OO", child, parent);
    }

    /// <summary>A node's turn as angles about X, then Y, then Z, in degrees and with Y up.</summary>
    private static double[] Degrees(PolygonNode node)
    {
        (double x, double y, double z, double w) = (node.Turn.X, node.Turn.Z, -(double)node.Turn.Y, node.Turn.W);
        double length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        if (!(length > 0) || !double.IsFinite(length))
            throw new ArgumentException($"The node '{node.Name}' has no turn: {node.Turn}.");
        (x, y, z, w) = (x / length, y / length, z / length, w / length);
        double sine = 2 * ((w * y) - (x * z));
        double cosine = Math.Sqrt(Square(1 - (2 * ((y * y) + (z * z)))) + Square(2 * ((x * y) + (w * z))));
        // Turned a quarter about Y the other two are one turn; all of it goes to X.
        (double aboutX, double aboutZ) =
            cosine > 1e-7
                ? (
                    Math.Atan2(2 * ((y * z) + (w * x)), 1 - (2 * ((x * x) + (y * y)))),
                    Math.Atan2(2 * ((x * y) + (w * z)), 1 - (2 * ((y * y) + (z * z))))
                )
                : (Math.Atan2(-2 * ((y * z) - (w * x)), 1 - (2 * ((x * x) + (z * z)))), 0);
        return
        [
            double.RadiansToDegrees(aboutX),
            double.RadiansToDegrees(Math.Atan2(sine, cosine)),
            double.RadiansToDegrees(aboutZ),
        ];

        static double Square(double v) => v * v;
    }

    private static double[] Turned(Vector3 v)
    {
        Vector3 turned = PolygonMesh.YUp(v);
        return [turned.X, turned.Y, turned.Z];
    }

    private static double[] Flat<T>(ReadOnlySpan<T> values, string what, Func<T, double[]> parts)
    {
        var flat = new List<double>(values.Length * 3);
        for (int i = 0; i < values.Length; i++)
        {
            foreach (double part in parts(values[i]))
                flat.Add(double.IsFinite(part) ? part : throw new ArgumentException($"A {what} is not finite: {values[i]}."));
        }

        return [.. flat];
    }

    private static string Named(string name, string kind) =>
        name.Contains('\0') ? throw new ArgumentException($"The name '{name}' holds a zero.") : $"{name}\0\u0001{kind}";

    private static FbxNode Record(string name, params object[] properties) => new(name, properties, []);

    private static FbxNode Parent(string name, params FbxNode[] children) => new(name, [], children);

    private static FbxNode Properties(params FbxNode[] properties) => new("Properties70", [], properties);

    private static FbxNode Property(string name, string type, string label, string flags, params object[] values) =>
        new("P", [name, type, label, flags, .. values], []);

    private static FbxNode Whole(string name, int value) => Property(name, "int", "Integer", "", value);

    private static FbxNode Number(string name, double value) => Property(name, "double", "Number", "", value);

    private static FbxNode Moving(string name, double[] v) => Property(name, name, "", "A", v[0], v[1], v[2]);
}
