using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Polygons;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Writes a <see cref="PolygonMesh"/> as a binary FBX file (version 7400) that game engines and modelling programs read:
/// its faces as they are, its layers and materials by name, and its empty nodes as children of the mesh. The file has
/// Y up, Z to the front and metres. A mesh with bones brings its skeleton, how much each point goes with which bone, and the
/// pose in which they were bound, and its clips.
/// </summary>
/// <remarks>
/// Colours are written as they are, linear, as an engine wants them that uses them for data such as shade; a reader that
/// takes FBX colours for sRGB, as <see cref="FbxReader"/> does, sees other values. A mesh without normals gets its own, by
/// point. The same mesh gives the same bytes: the file names no time.
/// A figure lies in the file as it stands in the mesh, Z up, and two nodes that are turned upright hold it: its mesh, and an
/// empty one with the bones under it (<see cref="PolygonSkin.Armature"/>). So modelling programs write it, and a game that has imported such a file
/// finds everything where it was.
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
    internal const long ArmatureId = 1_000_000;
    private const long ArmatureKindId = 1_000_001;
    private const long SkinId = 1_000_002;
    private const long PoseId = 1_000_003;

    // Three each: the bone, what kind of node it is, and its points.
    private const long FirstBoneId = 1_000_010;

    // Neither dull nor glossy, a roughness of 0.5: a mesh says nothing of its gloss, and this is what programs give a material
    // that says nothing.
    private const double MiddlingGloss = 25;

    // A speck of skin is so large against the skeleton that it is no point, and so small that nobody sees it.
    private const float Speck = 0.0005f;

    /// <summary>Writes <paramref name="mesh"/> to <paramref name="output"/> as FBX.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="output">The stream the file is written to, from its current position, once all of it is made.</param>
    /// <param name="cancellationToken">Stops the work before anything is written.</param>
    /// <exception cref="ArgumentException">
    /// The mesh's arrays do not fit each other, a number in it is not finite, a node has no turn, or a name holds a zero.
    /// </exception>
    /// <exception cref="ModelLimitExceededException">
    /// Its clips have more keys than fit into memory well: a file holds one for each bone in each frame, whether it moves or not.
    /// </exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public static void Write(PolygonMesh mesh, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(output);
        mesh.Check();
        Write(
            mesh.Clips,
            Definitions(mesh),
            [
                Geometry(mesh, cancellationToken),
                .. Models(mesh),
                .. mesh.Materials.Select(Material),
                .. Bones(mesh, cancellationToken),
            ],
            Connections(mesh),
            mesh.Skin,
            output,
            cancellationToken
        );
    }

    /// <summary>
    /// Writes one clip of <paramref name="mesh"/> with its skeleton alone, without the mesh: the file a game engine takes a clip from
    /// for a figure it already has.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="clip">The number of the clip in <see cref="PolygonMesh.Clips"/>.</param>
    /// <param name="output">The stream the file is written to, from its current position, once all of it is made.</param>
    /// <param name="cancellationToken">Stops the work before anything is written.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such clip.</exception>
    /// <exception cref="ArgumentException">As for <see cref="Write(PolygonMesh, Stream, CancellationToken)"/>.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public static void WriteClip(PolygonMesh mesh, int clip, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegative(clip);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(clip, mesh.Clips.Count);
        mesh.Check();
        PolygonSkin skin = mesh.Skin!;
        int nodes = 1 + skin.Bones.Count;
        PolygonClip[] one = [mesh.Clips[clip]];
        Write(
            one,
            Definitions([("GlobalSettings", 1), ("Model", nodes), ("NodeAttribute", nodes), .. FbxTakes.Counts(one, nodes - 1)]),
            Skeleton(skin, skin.Turns()),
            SkeletonConnections(skin),
            skin,
            output,
            cancellationToken
        );
    }

    /// <summary>
    /// Writes one clip as <see cref="WriteClip"/> does, with a speck of skin at each bone besides. Unity tells how a Humanoid stands at
    /// rest by the skin of the file its avatar is made from; from a skeleton alone it makes another one, and the clip bends the limbs
    /// of every figure it is played on. The avatar of the figure itself, the better choice for a clip made for that figure, needs the
    /// specks too: Unity leaves out the top node of a file that has only one, and then the two skeletons do not match.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="clip">The number of the clip in <see cref="PolygonMesh.Clips"/>.</param>
    /// <param name="output">The stream the file is written to, from its current position, once all of it is made.</param>
    /// <param name="cancellationToken">Stops the work before anything is written.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such clip.</exception>
    /// <exception cref="ArgumentException">As for <see cref="Write(PolygonMesh, Stream, CancellationToken)"/>.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public static void WriteHumanoidClip(PolygonMesh mesh, int clip, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfNegative(clip);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(clip, mesh.Clips.Count);
        mesh.Check();
        PolygonSkin skin = mesh.Skin!;
        const int Corners = 3;
        Vector3 low = skin.Bones.Aggregate(skin.Bones[0].Place, (at, bone) => Vector3.Min(at, bone.Place));
        Vector3 high = skin.Bones.Aggregate(skin.Bones[0].Place, (at, bone) => Vector3.Max(at, bone.Place));
        float size = (high - low).Length() is > 0 and float across ? across * Speck : Speck;
        var specks = new PolygonMesh
        {
            Name = mesh.Name,
            Points = skin
                .Bones.SelectMany(bone =>
                    (Vector3[])[bone.Place, bone.Place + new Vector3(size, 0, 0), bone.Place + new Vector3(0, 0, size)]
                )
                .ToArray(),
            Sizes = skin.Bones.Select(_ => Corners).ToArray(),
            Corners = Enumerable.Range(0, Corners * skin.Bones.Count).ToArray(),
            Materials = [new PolygonMaterial("Specks", Vector3.One)],
            Skin = new PolygonSkin
            {
                Bones = skin.Bones,
                Armature = skin.Armature,
                Weights = Enumerable
                    .Range(0, Corners * skin.Bones.Count)
                    .Select(point => new JointInfluences((ushort)(point / Corners), 0, 0, 0, Vector4.UnitX))
                    .ToArray(),
            },
            Clips = [mesh.Clips[clip]],
        };
        Write(specks, output, cancellationToken);
    }

    private static void Write(
        IReadOnlyList<PolygonClip> clips,
        FbxNode definitions,
        IEnumerable<FbxNode> objects,
        IEnumerable<FbxNode> connections,
        PolygonSkin? skin,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        if (clips.Count > 0)
        {
            FbxTakes.Hold(clips, skin!);
            objects = objects.Concat(FbxTakes.Objects(clips, skin!, cancellationToken));
            connections = connections.Concat(FbxTakes.Connections(clips, skin!));
        }

        using var file = new MemoryStream();
        FbxBinaryWriter.Write(
            [
                Header(),
                Record("FileId", FbxBinaryWriter.FileId),
                Record("CreationTime", FbxBinaryWriter.FileTime),
                Record("Creator", Creator),
                Settings(clips),
                Documents(),
                Record("References"),
                definitions,
                Parent("Objects", [.. objects]),
                Parent("Connections", [.. connections]),
                Parent("Takes", [Record("Current", ""), .. FbxTakes.List(clips)]),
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

    private static FbxNode Settings(IReadOnlyList<PolygonClip> clips) =>
        Parent(
            "GlobalSettings",
            Record("Version", 1000),
            Properties([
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
                Number("OriginalUnitScaleFactor", 100),
                .. FbxTakes.Settings(clips),
            ])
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
        if (mesh.Skin is PolygonSkin skin)
        {
            int bones = skin.Bones.Count;
            kinds[2] = ("Model", 2 + mesh.Nodes.Count + bones);
            kinds.RemoveAll(kind => kind.Kind == "NodeAttribute");
            kinds.AddRange([("NodeAttribute", mesh.Nodes.Count + 1 + bones), ("Pose", 1), ("Deformer", 1 + bones)]);
            kinds.AddRange(FbxTakes.Counts(mesh.Clips, bones));
        }

        return Definitions(kinds);
    }

    private static FbxNode Definitions(List<(string Kind, int Count)> kinds) =>
        Parent(
            "Definitions",
            [
                Record("Version", 100),
                Record("Count", kinds.Sum(kind => kind.Count)),
                .. kinds.Select(kind => new FbxNode("ObjectType", [kind.Kind], [Record("Count", kind.Count)])),
            ]
        );

    private static FbxNode Geometry(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        List<FbxNode> records =
        [
            Properties(),
            Record("GeometryVersion", 124),
            Record("Vertices", Flat(mesh.Points.Span, "point", Way(mesh))),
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
            return ByCorner("Normal", 0, "", mesh.Normals.Span, "Normals", Way(mesh));
        Vector3[] own = NormalSmoothing.ByPoint(mesh, cancellationToken);
        return Layer("Normal", 0, "", 101, "ByVertice", "Direct", Record("Normals", Flat(own, "normal", Way(mesh))));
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

        yield return mesh.Skin is null
            ? Model(MeshId, mesh.Name, "Mesh")
            : Model(MeshId, mesh.Name, "Mesh", Moving("Lcl Rotation", [-90, 0, 0]));
        for (int i = 0; i < mesh.Nodes.Count; i++)
        {
            PolygonNode node = mesh.Nodes[i];
            yield return Model(
                FirstNodeId + (2 * i),
                node.Name,
                "Null",
                Moving("Lcl Translation", Flat([node.Place], "node's place", Way(mesh))),
                Moving("Lcl Rotation", mesh.Skin is null ? Degrees(node) : DegreesUnder(node)),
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

    /// <summary>The skeleton, the points of each bone, and where everything stood when they were bound.</summary>
    private static IEnumerable<FbxNode> Bones(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        if (mesh.Skin is not PolygonSkin skin)
            yield break;
        DoubleTurn[] turns = skin.Turns();
        foreach (FbxNode node in Skeleton(skin, turns))
            yield return node;
        double[] upright = DoubleTurn.Upright.Matrix(default);
        double[][] stands =
        [
            .. skin.Bones.Select(
                (bone, i) => (DoubleTurn.Upright * turns[i]).Matrix(DoubleTurn.Upright.Turned(new Double3(bone.Place)))
            ),
        ];
        yield return new FbxNode(
            "Pose",
            [PoseId, Named(mesh.Name, "Pose"), "BindPose"],
            [
                Record("Type", "BindPose"),
                Record("Version", 100),
                Record("NbPoseNodes", 2 + stands.Length),
                Stands(MeshId, upright),
                Stands(ArmatureId, upright),
                .. stands.Select((matrix, i) => Stands(BoneId(i), matrix)),
            ]
        );
        yield return new FbxNode(
            "Deformer",
            [SkinId, Named(skin.Armature, "Deformer"), "Skin"],
            [Record("Version", 101), Record("Link_DeformAcuracy", 50.0)]
        );
        (List<int> Points, List<double> Weights)[] moved = PointsOf(skin, cancellationToken);
        for (int i = 0; i < turns.Length; i++)
        {
            List<FbxNode> records = [Record("Version", 100), Record("UserData", "", "")];
            if (moved[i].Points.Count > 0)
                records.AddRange([Record("Indexes", moved[i].Points.ToArray()), Record("Weights", moved[i].Weights.ToArray())]);
            // From the mesh into the bone; readers expect it so, although the format's own words say otherwise.
            DoubleTurn back = turns[i].Back;
            records.AddRange([
                Record("Transform", back.Matrix(back.Turned(new Double3(skin.Bones[i].Place) * -1))),
                Record("TransformLink", stands[i]),
                Record("TransformAssociateModel", upright),
            ]);
            yield return new FbxNode(
                "Deformer",
                [BoneId(i) + 2, Named(skin.Bones[i].Name, "SubDeformer"), "Cluster"],
                [.. records]
            );
        }

        static FbxNode Stands(long node, double[] matrix) => Parent("PoseNode", Record("Node", node), Record("Matrix", matrix));
    }

    /// <summary>The empty node above the bones, and the bones as they stand at rest.</summary>
    private static IEnumerable<FbxNode> Skeleton(PolygonSkin skin, DoubleTurn[] turns)
    {
        yield return new FbxNode(
            "NodeAttribute",
            [ArmatureKindId, Named(skin.Armature, "NodeAttribute"), "Null"],
            [Record("TypeFlags", "Null"), Properties()]
        );
        yield return Model(ArmatureId, skin.Armature, "Null", Moving("Lcl Rotation", [-90, 0, 0]));
        for (int i = 0; i < turns.Length; i++)
        {
            PolygonBone bone = skin.Bones[i];
            (Double3 place, DoubleTurn turn) = skin.OnParent(i, turns);
            yield return new FbxNode(
                "NodeAttribute",
                [BoneId(i) + 1, Named(bone.Name, "NodeAttribute"), "LimbNode"],
                [Record("TypeFlags", "Skeleton"), Properties()]
            );
            yield return Model(
                BoneId(i),
                bone.Name,
                "LimbNode",
                Moving("Lcl Translation", [place.X, place.Y, place.Z]),
                Moving("Lcl Rotation", turn.Degrees())
            );
        }
    }

    internal static long BoneId(int bone) => FirstBoneId + (3L * bone);

    /// <summary>For each bone the points that go with it, in their order, and how much.</summary>
    private static (List<int> Points, List<double> Weights)[] PointsOf(PolygonSkin skin, CancellationToken cancellationToken)
    {
        var moved = new (List<int> Points, List<double> Weights)[skin.Bones.Count];
        for (int i = 0; i < moved.Length; i++)
            moved[i] = ([], []);
        for (int point = 0; point < skin.Weights.Length; point++)
        {
            if ((point & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            JointInfluences at = skin.Weights.Span[point];
            Add(at.Joint0, at.Weights.X);
            Add(at.Joint1, at.Weights.Y);
            Add(at.Joint2, at.Weights.Z);
            Add(at.Joint3, at.Weights.W);

            void Add(int bone, float weight)
            {
                (List<int> points, List<double> weights) = moved[bone];
                if (!(weight > 0))
                    return;
                if (points.Count > 0 && points[^1] == point)
                {
                    // The point names the bone twice.
                    weights[^1] += weight;
                    return;
                }

                points.Add(point);
                weights.Add(weight);
            }
        }

        return moved;
    }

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
        if (mesh.Skin is PolygonSkin skin)
        {
            yield return Link(ArmatureId, 0);
            yield return Link(ArmatureKindId, ArmatureId);
            yield return Link(SkinId, GeometryId);
            for (int i = 0; i < skin.Bones.Count; i++)
            {
                yield return Link(BoneId(i), Above(skin, i));
                yield return Link(BoneId(i) + 1, BoneId(i));
                yield return Link(BoneId(i) + 2, SkinId);
                yield return Link(BoneId(i), BoneId(i) + 2);
            }
        }
    }

    private static IEnumerable<FbxNode> SkeletonConnections(PolygonSkin skin)
    {
        yield return Link(ArmatureId, 0);
        yield return Link(ArmatureKindId, ArmatureId);
        for (int i = 0; i < skin.Bones.Count; i++)
        {
            yield return Link(BoneId(i), Above(skin, i));
            yield return Link(BoneId(i) + 1, BoneId(i));
        }
    }

    private static long Above(PolygonSkin skin, int bone) =>
        skin.Bones[bone].Parent < 0 ? ArmatureId : BoneId(skin.Bones[bone].Parent);

    private static FbxNode Link(long child, long parent) => Record("C", "OO", child, parent);

    /// <summary>A node's turn as angles about X, then Y, then Z, in degrees and with Y up.</summary>
    private static double[] Degrees(PolygonNode node) =>
        (
            DoubleTurn.Of(node.Turn) is DoubleTurn turn
                ? new DoubleTurn(turn.X, turn.Z, -turn.Y, turn.W)
                : throw NoTurn("node", node.Name, node.Turn)
        ).Degrees();

    private static ArgumentException NoTurn(string what, string name, Quaternion turn) =>
        new($"The {what} '{name}' has no turn: {turn}.");

    /// <summary>The turn of a node under a mesh that is turned upright itself.</summary>
    private static double[] DegreesUnder(PolygonNode node)
    {
        DoubleTurn turn = DoubleTurn.Of(node.Turn) ?? throw NoTurn("node", node.Name, node.Turn);
        return (turn * DoubleTurn.Upright.Back).Degrees();
    }

    /// <summary>How a place or direction of the mesh stands in the file: Y up, or as it is under a node that is turned.</summary>
    private static Func<Vector3, double[]> Way(PolygonMesh mesh) => mesh.Skin is null ? Turned : v => [v.X, v.Y, v.Z];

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

    internal static string Named(string name, string kind) =>
        name.Contains('\0') ? throw new ArgumentException($"The name '{name}' holds a zero.") : $"{name}\0\u0001{kind}";

    internal static FbxNode Record(string name, params object[] properties) => new(name, properties, []);

    private static FbxNode Parent(string name, params FbxNode[] children) => new(name, [], children);

    internal static FbxNode Properties(params FbxNode[] properties) => new("Properties70", [], properties);

    internal static FbxNode Property(string name, string type, string label, string flags, params object[] values) =>
        new("P", [name, type, label, flags, .. values], []);

    private static FbxNode Whole(string name, int value) => Property(name, "int", "Integer", "", value);

    internal static FbxNode Number(string name, double value) => Property(name, "double", "Number", "", value);

    private static FbxNode Moving(string name, double[] v) => Property(name, name, "", "A", v[0], v[1], v[2]);
}
