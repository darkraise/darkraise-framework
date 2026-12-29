using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Models.Polygons;

/// <summary>Makes a <see cref="Model"/> of a <see cref="PolygonMesh"/>: triangles, Y up.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonToModel
{
    /// <summary>Makes it.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="shared">
    /// Whether corners of one point that are alike in all else share a vertex, and a mesh without normals gets its own.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="backs">Whether its faces are seen from behind too.</param>
    public static Model Of(PolygonMesh mesh, bool shared, CancellationToken cancellationToken, bool backs = true)
    {
        mesh.Check();
        ReadOnlyMemory<Vector3> own =
            shared && mesh.Normals.Length == 0 ? NormalSmoothing.ByPoint(mesh, cancellationToken) : default;
        var primitives = new List<MeshPrimitive>();
        for (int material = 0; material < mesh.Materials.Count; material++)
        {
            if (PrimitiveOf(mesh, own, material, shared, cancellationToken) is MeshPrimitive primitive)
                primitives.Add(primitive);
        }

        int bones = mesh.Skin?.Bones.Count ?? 0;
        // As a joint for the points that no bone moves, the mesh's node has to hang where the bones hang.
        bool isJoint = bones > 0 && mesh.Skin!.Unweighted > 0;
        int above = 1 + mesh.Nodes.Count;
        var root = new ModelNode
        {
            Name = mesh.Name,
            Parent = isJoint ? above : -1,
            Mesh = 0,
            Skin = bones > 0 ? 0 : null,
            Children = [.. Enumerable.Range(1, mesh.Nodes.Count)],
        };
        var images = new List<ModelImage>();
        var textures = new List<ModelTexture>();
        var imageOf = new Dictionary<ReadOnlyMemory<byte>, int>();
        HashSet<int> used = mesh.UsedMaterials();
        return new Model
        {
            Nodes = [root, .. mesh.Nodes.Select(NodeOf), .. BoneNodes(mesh, isJoint)],
            SceneRoots =
                isJoint ? [above]
                : bones > 0 ? [0, above]
                : [0],
            Skins = bones > 0 ? [SkinOf(mesh)] : [],
            Meshes = [new ModelMesh { Name = mesh.Name, Primitives = primitives }],
            Materials =
            [
                .. mesh.Materials.Select(
                    (m, number) =>
                        new ModelMaterial
                        {
                            Name = m.Name,
                            BaseColorFactor = new Vector4(m.Colour, 1),
                            BaseColorTexture = Slot(m.ColourPicture, number),
                            NormalTexture = Slot(m.NormalPicture, number),
                            NormalScale = m.NormalPicture?.Strength ?? 1,
                            MetallicFactor = 0,
                            DoubleSided = backs,
                        }
                ),
            ],
            Images = images,
            Textures = textures,
        };

        TextureSlot? Slot(PolygonPicture? picture, int material)
        {
            // What no face shows is left out: whoever draws the model would open it for nothing.
            if (picture is null || picture.Layer >= mesh.Uvs.Count || !used.Contains(material))
                return null;
            // One image for all materials that share it, since each is decoded by itself.
            if (!imageOf.TryGetValue(picture.Data, out int image))
            {
                imageOf[picture.Data] = image = images.Count;
                images.Add(new ModelImage { Data = picture.Data });
            }

            textures.Add(new ModelTexture(image, picture.Sampler));
            return new TextureSlot(textures.Count - 1, picture.Layer);
        }
    }

    private static ModelNode NodeOf(PolygonNode node)
    {
        Vector3 axis = PolygonMesh.YUp(new Vector3(node.Turn.X, node.Turn.Y, node.Turn.Z));
        return NodeOf(
            node.Name,
            0,
            [],
            new NodeTransform(PolygonMesh.YUp(node.Place), new Quaternion(axis, node.Turn.W), new Vector3(node.Scale))
        );
    }

    private static ModelNode NodeOf(string name, int parent, IReadOnlyList<int> children, NodeTransform rest) =>
        new()
        {
            Name = name,
            Parent = parent,
            Children = children,
            LocalTransform = rest.ToMatrix(),
            Rest = rest,
        };

    /// <summary>The node above the bones, and the bones.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="withMesh">Whether the mesh's own node hangs there too.</param>
    private static IEnumerable<ModelNode> BoneNodes(PolygonMesh mesh, bool withMesh)
    {
        if (mesh.Skin is not { Bones.Count: > 0 } skin)
            yield break;
        int above = 1 + mesh.Nodes.Count;
        ILookup<int, int> under = Enumerable
            .Range(0, skin.Bones.Count)
            .ToLookup(bone => skin.Bones[bone].Parent, bone => above + 1 + bone);
        // A skin's joints must have one node above them all.
        int[] own = withMesh ? [0] : [];
        yield return NodeOf(skin.Armature, -1, [.. own, .. under[-1]], NodeTransform.Identity);
        DoubleTurn[] turns = skin.Turns();
        for (int i = 0; i < turns.Length; i++)
        {
            (Double3 place, DoubleTurn turn) = skin.OnParent(i, turns);
            if (skin.Bones[i].Parent < 0)
                (place, turn) = (DoubleTurn.Upright.Turned(place), DoubleTurn.Upright * turn);
            yield return NodeOf(
                skin.Bones[i].Name,
                above + 1 + skin.Bones[i].Parent,
                [.. under[i]],
                new NodeTransform(place.ToSingle(), turn.ToSingle(), Vector3.One)
            );
        }
    }

    /// <summary>
    /// The skin. Its last joint is the mesh's own node, for the points that no bone moves: a vertex of a skin has to go with a
    /// joint, and this one stands still. <see cref="ModelBones"/> knows it for none.
    /// </summary>
    private static ModelSkin SkinOf(PolygonMesh mesh)
    {
        PolygonSkin skin = mesh.Skin!;
        DoubleTurn[] turns = skin.Turns();
        int first = 2 + mesh.Nodes.Count;
        List<int> joints = [.. Enumerable.Range(first, turns.Length)];
        List<Matrix4x4> binds = [.. turns.Select((turn, bone) => Back(DoubleTurn.Upright * turn, skin.Bones[bone].Place))];
        if (skin.Unweighted > 0)
        {
            joints.Add(0);
            binds.Add(Matrix4x4.Identity);
        }

        return new ModelSkin
        {
            Name = skin.Armature,
            Joints = joints,
            InverseBindMatrices = binds,
        };

        static Matrix4x4 Back(DoubleTurn turn, Vector3 place)
        {
            DoubleTurn back = turn.Back;
            double[] m = back.Matrix(back.Turned(new Double3(PolygonMesh.YUp(place)) * -1));
            return new Matrix4x4(
                (float)m[0],
                (float)m[1],
                (float)m[2],
                0,
                (float)m[4],
                (float)m[5],
                (float)m[6],
                0,
                (float)m[8],
                (float)m[9],
                (float)m[10],
                0,
                (float)m[12],
                (float)m[13],
                (float)m[14],
                1
            );
        }
    }

    private static MeshPrimitive? PrimitiveOf(
        PolygonMesh mesh,
        ReadOnlyMemory<Vector3> own,
        int material,
        bool shared,
        CancellationToken cancellationToken
    )
    {
        ReadOnlySpan<int> sizes = mesh.Sizes.Span;
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        var kept = new List<int>();
        var indices = new List<uint>();
        var split = new List<int>();
        var place = new List<Vector3>();
        var vertex = new List<uint>();
        Dictionary<int, uint>? alike = shared ? new(new Alike(mesh)) : null;
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (mesh.MaterialOf(face) != material)
                continue;
            place.Clear();
            split.Clear();
            vertex.Clear();
            foreach (int point in mesh.Corners.Span.Slice(first, sizes[face]))
                place.Add(points[point]);
            PolygonMesh.Cut(CollectionsMarshal.AsSpan(place), split);
            for (int corner = first; corner < first + sizes[face]; corner++)
            {
                uint number = (uint)kept.Count;
                if (alike is null || alike.TryAdd(corner, number))
                    kept.Add(corner);
                else
                    number = alike[corner];
                vertex.Add(number);
            }

            foreach (int corner in split)
                indices.Add(vertex[corner]);
        }

        if (kept.Count == 0)
            return null;
        return new MeshPrimitive
        {
            Positions = Pick(corner => PolygonMesh.YUp(mesh.Points.Span[mesh.Corners.Span[corner]])),
            Normals =
                mesh.Normals.Length > 0 ? Pick(corner => PolygonMesh.YUp(mesh.Normals.Span[corner]))
                : own.Length > 0 ? Pick(corner => PolygonMesh.YUp(own.Span[mesh.Corners.Span[corner]]))
                : default,
            TexCoords =
            [
                .. mesh.Uvs.Select(layer =>
                    (ReadOnlyMemory<Vector2>)
                        Pick(corner => new Vector2(layer.Values.Span[corner].X, 1 - layer.Values.Span[corner].Y))
                ),
            ],
            Colors = mesh.Colours.Count == 0 ? default : Pick(corner => mesh.Colours[0].Values.Span[corner]),
            Influences = mesh.Skin is { Bones.Count: > 0 } skin ? Pick(corner => WeightsOf(skin, corner)) : default,
            Indices = indices.ToArray(),
            Material = material,
        };

        JointInfluences WeightsOf(PolygonSkin skin, int corner)
        {
            JointInfluences at = skin.Weights.Span[mesh.Corners.Span[corner]];
            return at.Weights == Vector4.Zero ? new((ushort)skin.Bones.Count, 0, 0, 0, Vector4.UnitX) : PolygonSkin.Once(at);
        }

        T[] Pick<T>(Func<int, T> of)
        {
            var values = new T[kept.Count];
            for (int i = 0; i < values.Length; i++)
                values[i] = of(kept[i]);
            return values;
        }
    }

    /// <summary>Corners of one point with the same values in every layer that a model takes.</summary>
    private sealed class Alike(PolygonMesh mesh) : IEqualityComparer<int>
    {
        public bool Equals(int a, int b)
        {
            if (mesh.Corners.Span[a] != mesh.Corners.Span[b])
                return false;
            if (mesh.Normals.Length > 0 && mesh.Normals.Span[a] != mesh.Normals.Span[b])
                return false;
            if (mesh.Colours.Count > 0 && mesh.Colours[0].Values.Span[a] != mesh.Colours[0].Values.Span[b])
                return false;
            foreach (PolygonLayer<Vector2> layer in mesh.Uvs)
            {
                if (layer.Values.Span[a] != layer.Values.Span[b])
                    return false;
            }

            return true;
        }

        public int GetHashCode(int corner)
        {
            var hash = new HashCode();
            hash.Add(mesh.Corners.Span[corner]);
            if (mesh.Normals.Length > 0)
                hash.Add(mesh.Normals.Span[corner]);
            if (mesh.Colours.Count > 0)
                hash.Add(mesh.Colours[0].Values.Span[corner]);
            foreach (PolygonLayer<Vector2> layer in mesh.Uvs)
                hash.Add(layer.Values.Span[corner]);
            return hash.ToHashCode();
        }
    }
}
