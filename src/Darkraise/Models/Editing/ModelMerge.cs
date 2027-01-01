using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>How <see cref="ModelMerge.Attach"/> joins a part to a body.</summary>
public sealed record AttachOptions
{
    /// <summary>True to keep the part's animation clips, after the body's; channels of nodes that were not kept are dropped.</summary>
    public bool KeepPartAnimations { get; init; }

    /// <summary>
    /// True to bind the part's skins to the body's joints of the same node names instead of bringing a second
    /// skeleton. False appends the part's whole hierarchy as it is.
    /// </summary>
    public bool MatchJointsByName { get; init; } = true;
}

/// <summary>Joins models and takes them apart. Each operation returns a new model that shares the buffers it did not change.</summary>
public static class ModelMerge
{
    /// <summary>
    /// One model holding <paramref name="body"/> and <paramref name="part"/>. The part's nodes, meshes, materials,
    /// textures and images follow the body's, their indices moved. A joint of a part's skin whose node has the name of
    /// a joint node of the body is that body node in the result, with the body skin's inverse bind matrix; the part's
    /// own node for it is dropped, with any node left holding nothing but dropped nodes. The body's animations are
    /// kept, and its morph target names and those of the part.
    /// </summary>
    /// <param name="body">The model attached to.</param>
    /// <param name="part">The model attached.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The joined model.</returns>
    public static Model Attach(Model body, Model part, AttachOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(part);
        options ??= new AttachOptions();
        int bodyNodes = body.Nodes.Count;
        int partNodes = part.Nodes.Count;

        // The body's joints by name, each with the inverse bind matrix its skin gives it.
        var bodyJoints = new Dictionary<string, int>(StringComparer.Ordinal);
        var bodyInverseBind = new Dictionary<int, Matrix4x4>();
        foreach (ModelSkin skin in body.Skins)
        {
            for (int j = 0; j < skin.Joints.Count; j++)
            {
                int joint = skin.Joints[j];
                if ((uint)joint >= (uint)bodyNodes)
                    continue;
                if (body.Nodes[joint].Name is { } name)
                    bodyJoints.TryAdd(name, joint);
                if (j < skin.InverseBindMatrices.Count)
                    bodyInverseBind.TryAdd(joint, skin.InverseBindMatrices[j]);
            }
        }

        bool[] partJoint = new bool[partNodes];
        foreach (ModelSkin skin in part.Skins)
        foreach (int joint in skin.Joints)
            if ((uint)joint < (uint)partNodes)
                partJoint[joint] = true;

        // Where each part node is in the result: a body node for a matched joint, a new node, or -1 when dropped.
        int[] map = new int[partNodes];
        Array.Fill(map, -1);
        bool[] matched = new bool[partNodes];
        if (options.MatchJointsByName)
        {
            for (int i = 0; i < partNodes; i++)
            {
                if (partJoint[i] && part.Nodes[i].Name is { } name && bodyJoints.TryGetValue(name, out int joint))
                {
                    map[i] = joint;
                    matched[i] = true;
                }
            }
        }

        bool[] dropped = (bool[])matched.Clone();
        // A node that only held dropped nodes goes too; repeat until nothing more does, so that a chain goes.
        for (bool again = true; again; )
        {
            again = false;
            for (int i = 0; i < partNodes; i++)
            {
                ModelNode node = part.Nodes[i];
                if (dropped[i] || partJoint[i] || node.Mesh is not null || node.Children.Count == 0)
                    continue;
                if (node.Children.All(child => (uint)child < (uint)partNodes && dropped[child]))
                {
                    dropped[i] = true;
                    again = true;
                }
            }
        }

        int next = bodyNodes;
        for (int i = 0; i < partNodes; i++)
            if (!dropped[i])
                map[i] = next++;

        int meshOffset = body.Meshes.Count;
        int materialOffset = body.Materials.Count;
        int textureOffset = body.Textures.Count;
        int imageOffset = body.Images.Count;

        // Skins: one per part skin, or the body's own when it has the same joints and matrices.
        List<ModelSkin> skins = [.. body.Skins];
        int[] skinMap = new int[part.Skins.Count];
        for (int s = 0; s < skinMap.Length; s++)
        {
            ModelSkin skin = part.Skins[s];
            int[] joints = [.. skin.Joints.Select(joint => (uint)joint < (uint)partNodes ? map[joint] : -1)];
            IReadOnlyList<Matrix4x4> inverseBind = skin.InverseBindMatrices;
            if (inverseBind.Count >= joints.Length)
            {
                var matrices = new Matrix4x4[joints.Length];
                for (int j = 0; j < joints.Length; j++)
                {
                    bool fromBody = (uint)skin.Joints[j] < (uint)partNodes && matched[skin.Joints[j]];
                    matrices[j] =
                        fromBody && bodyInverseBind.TryGetValue(joints[j], out Matrix4x4 bodyMatrix)
                            ? bodyMatrix
                            : inverseBind[j];
                }

                inverseBind = matrices;
            }

            int same = skins.FindIndex(existing =>
                existing.Joints.SequenceEqual(joints) && existing.InverseBindMatrices.SequenceEqual(inverseBind)
            );
            if (same >= 0)
            {
                skinMap[s] = same;
                continue;
            }

            skinMap[s] = skins.Count;
            skins.Add(
                new ModelSkin
                {
                    Name = skin.Name,
                    Joints = joints,
                    InverseBindMatrices = inverseBind,
                    Skeleton = skin.Skeleton is int root && (uint)root < (uint)partNodes && map[root] >= 0 ? map[root] : null,
                }
            );
        }

        List<ModelNode> nodes = [.. body.Nodes];
        var adopted = new Dictionary<int, List<int>>();
        var partRoots = new List<int>();
        for (int i = 0; i < partNodes; i++)
        {
            if (dropped[i])
                continue;
            ModelNode node = part.Nodes[i];
            int parent = (uint)node.Parent < (uint)partNodes ? map[node.Parent] : -1;
            if (parent >= 0 && parent < bodyNodes)
            {
                // A node that hung from a matched joint hangs from the body's joint.
                if (!adopted.TryGetValue(parent, out List<int>? children))
                    adopted[parent] = children = [];
                children.Add(map[i]);
            }

            if (parent < 0)
                partRoots.Add(map[i]);
            nodes.Add(
                new NodeEdit(node)
                {
                    Parent = parent,
                    Children =
                    [
                        .. node
                            .Children.Where(child => (uint)child < (uint)partNodes && !dropped[child])
                            .Select(child => map[child]),
                    ],
                    Mesh = node.Mesh is int mesh ? mesh + meshOffset : null,
                    Skin = node.Skin is int skin ? ((uint)skin < (uint)skinMap.Length ? skinMap[skin] : null) : null,
                }.Build()
            );
        }

        foreach ((int parent, List<int> children) in adopted)
            nodes[parent] = new NodeEdit(nodes[parent]) { Children = [.. nodes[parent].Children, .. children] }.Build();

        List<ModelMesh> meshes = [.. body.Meshes];
        foreach (ModelMesh mesh in part.Meshes)
        {
            meshes.Add(
                materialOffset == 0
                    ? mesh
                    : EditTools.WithPrimitives(
                        mesh,
                        [
                            .. mesh.Primitives.Select(primitive =>
                                primitive.Material is int material
                                    ? new PrimitiveEdit(primitive) { Material = material + materialOffset }.Build()
                                    : primitive
                            ),
                        ]
                    )
            );
        }

        List<ModelMaterial> materials = [.. body.Materials];
        foreach (ModelMaterial material in part.Materials)
        {
            materials.Add(
                textureOffset == 0
                    ? material
                    : material with
                    {
                        BaseColorTexture = Shift(material.BaseColorTexture, textureOffset),
                        MetallicRoughnessTexture = Shift(material.MetallicRoughnessTexture, textureOffset),
                        NormalTexture = Shift(material.NormalTexture, textureOffset),
                        OcclusionTexture = Shift(material.OcclusionTexture, textureOffset),
                        EmissiveTexture = Shift(material.EmissiveTexture, textureOffset),
                    }
            );
        }

        List<ModelTexture> textures = [.. body.Textures];
        foreach (ModelTexture texture in part.Textures)
            textures.Add(
                imageOffset == 0 || texture.Image is null ? texture : texture with { Image = texture.Image + imageOffset }
            );

        // The scene: when either model names its roots, the result names both models' roots.
        IReadOnlyList<int> sceneRoots = [];
        if (body.SceneRoots.Count > 0 || part.SceneRoots.Count > 0)
        {
            IEnumerable<int> bodyRoots = body.SceneRoots.Count > 0 ? body.SceneRoots : Parentless(body);
            IEnumerable<int> shown =
                part.SceneRoots.Count > 0
                    ? part.SceneRoots.Where(root => (uint)root < (uint)partNodes && !dropped[root]).Select(root => map[root])
                    : partRoots;
            sceneRoots = [.. bodyRoots.Concat(shown).Distinct()];
        }

        List<ModelAnimation> animations = [.. body.Animations];
        if (options.KeepPartAnimations)
        {
            foreach (ModelAnimation clip in part.Animations)
            {
                animations.Add(
                    new ModelAnimation
                    {
                        Name = clip.Name,
                        Rate = clip.Rate,
                        Channels =
                        [
                            .. clip
                                .Channels.Where(channel => (uint)channel.Node < (uint)partNodes && map[channel.Node] >= 0)
                                .Select(channel => Retarget(channel, map[channel.Node])),
                        ],
                    }
                );
            }
        }

        return new Model
        {
            Nodes = nodes,
            SceneRoots = sceneRoots,
            Meshes = meshes,
            Materials = materials,
            Textures = textures,
            Images = [.. body.Images, .. part.Images],
            Skins = skins,
            Animations = animations,
            Report = body.Report,
        };
    }

    /// <summary>
    /// Removes the mesh nodes <paramref name="remove"/> accepts, then every mesh, skin, material, texture and image
    /// nothing uses any more. A node with children, or one that is a joint, stays without its mesh.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="remove">Given a node that places a mesh, whether to remove it.</param>
    /// <returns>The model without those nodes; the model itself when none is accepted.</returns>
    public static Model RemoveMeshNodes(Model model, Func<ModelNode, bool> remove)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(remove);
        int count = model.Nodes.Count;
        bool[] isJoint = new bool[count];
        foreach (ModelSkin skin in model.Skins)
        {
            foreach (int joint in skin.Joints)
                if ((uint)joint < (uint)count)
                    isJoint[joint] = true;
            if (skin.Skeleton is int root && (uint)root < (uint)count)
                isJoint[root] = true;
        }

        ModelNode[] nodes = [.. model.Nodes];
        bool[] delete = new bool[count];
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            if (nodes[i].Mesh is null || !remove(nodes[i]))
                continue;
            any = true;
            if (nodes[i].Children.Count == 0 && !isJoint[i])
                delete[i] = true;
            else
                nodes[i] = new NodeEdit(nodes[i]) { Mesh = null, Skin = null }.Build();
        }

        if (!any)
            return model;
        return Compact(RemoveNodes(new ModelEdit(model) { Nodes = nodes }.Build(), delete));
    }

    /// <summary>
    /// A model holding only the given mesh nodes, with their ancestors, the skeletons of their skins and what their
    /// meshes use. Animation channels of the nodes kept stay.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="meshNodes">The indices of the nodes to keep; each must place a mesh.</param>
    /// <returns>The extracted model.</returns>
    public static Model Extract(Model model, IEnumerable<int> meshNodes)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(meshNodes);
        int count = model.Nodes.Count;
        bool[] wanted = new bool[count];
        bool[] keep = new bool[count];
        foreach (int node in meshNodes)
        {
            if ((uint)node >= (uint)count || model.Nodes[node].Mesh is null)
                throw new ArgumentException($"Node {node} is not a mesh node of the model.", nameof(meshNodes));
            wanted[node] = true;
            KeepWithAncestors(model, node, keep);
            if (model.Nodes[node].Skin is int skinIndex && (uint)skinIndex < (uint)model.Skins.Count)
            {
                ModelSkin skin = model.Skins[skinIndex];
                foreach (int joint in skin.Joints)
                    KeepWithAncestors(model, joint, keep);
                if (skin.Skeleton is int root)
                    KeepWithAncestors(model, root, keep);
            }
        }

        ModelNode[] nodes = [.. model.Nodes];
        bool[] delete = new bool[count];
        for (int i = 0; i < count; i++)
        {
            delete[i] = !keep[i];
            if (keep[i] && !wanted[i] && nodes[i].Mesh is not null)
                nodes[i] = new NodeEdit(nodes[i]) { Mesh = null, Skin = null }.Build();
        }

        // Skins nothing uses are dropped before their joints are, so that no skin is left naming a removed node.
        return Compact(RemoveNodes(Compact(new ModelEdit(model) { Nodes = nodes }.Build(), delete), delete));
    }

    private static void KeepWithAncestors(Model model, int node, bool[] keep)
    {
        for (int at = node; (uint)at < (uint)keep.Length && !keep[at]; at = model.Nodes[at].Parent)
            keep[at] = true;
    }

    private static IEnumerable<int> Parentless(Model model) =>
        Enumerable.Range(0, model.Nodes.Count).Where(node => model.Nodes[node].Parent < 0);

    private static TextureSlot? Shift(TextureSlot? slot, int offset) =>
        slot is { } used ? used with { Texture = used.Texture + offset } : null;

    private static AnimationChannel Retarget(AnimationChannel channel, int node) =>
        new()
        {
            Node = node,
            Path = channel.Path,
            Interpolation = channel.Interpolation,
            Times = channel.Times,
            Values = channel.Values,
        };

    /// <summary>
    /// The model without the nodes marked, every index to a node moved. A kept child of a removed node is left
    /// without a parent; a skin loses nothing, so no joint may be marked; channels of removed nodes are dropped, and a
    /// clip left without channels with them.
    /// </summary>
    internal static Model RemoveNodes(Model model, bool[] delete)
    {
        int count = model.Nodes.Count;
        if (!Array.Exists(delete, value => value))
            return model;
        int[] map = new int[count];
        int next = 0;
        for (int i = 0; i < count; i++)
            map[i] = delete[i] ? -1 : next++;
        var nodes = new List<ModelNode>(next);
        for (int i = 0; i < count; i++)
        {
            if (delete[i])
                continue;
            ModelNode node = model.Nodes[i];
            nodes.Add(
                new NodeEdit(node)
                {
                    Parent = (uint)node.Parent < (uint)count ? map[node.Parent] : -1,
                    Children =
                    [
                        .. node.Children.Where(child => (uint)child < (uint)count && map[child] >= 0).Select(child => map[child]),
                    ],
                }.Build()
            );
        }

        return new ModelEdit(model)
        {
            Nodes = nodes,
            SceneRoots =
            [
                .. model.SceneRoots.Where(root => (uint)root < (uint)count && map[root] >= 0).Select(root => map[root]),
            ],
            Skins =
            [
                .. model.Skins.Select(skin => new ModelSkin
                {
                    Name = skin.Name,
                    Joints = [.. skin.Joints.Select(joint => (uint)joint < (uint)count ? map[joint] : -1)],
                    InverseBindMatrices = skin.InverseBindMatrices,
                    Skeleton = skin.Skeleton is int root && (uint)root < (uint)count && map[root] >= 0 ? map[root] : null,
                }),
            ],
            Animations =
            [
                .. model
                    .Animations.Select(clip => new ModelAnimation
                    {
                        Name = clip.Name,
                        Rate = clip.Rate,
                        Channels =
                        [
                            .. clip
                                .Channels.Where(channel => (uint)channel.Node < (uint)count && map[channel.Node] >= 0)
                                .Select(channel => Retarget(channel, map[channel.Node])),
                        ],
                    })
                    .Where((clip, index) => clip.Channels.Count > 0 || model.Animations[index].Channels.Count == 0),
            ],
        }.Build();
    }

    /// <summary>
    /// The model without the meshes and skins no node uses, the materials no primitive uses, the textures no material
    /// uses and the images no texture uses. Nodes marked in <paramref name="ignore"/> do not count as users.
    /// </summary>
    internal static Model Compact(Model model, bool[]? ignore = null)
    {
        int[] meshMap = UsedMap(
            model.Meshes.Count,
            model.Nodes.Where((_, index) => ignore is null || !ignore[index]).Select(node => node.Mesh)
        );
        int[] skinMap = UsedMap(
            model.Skins.Count,
            model
                .Nodes.Where((node, index) => (ignore is null || !ignore[index]) && node.Mesh is not null)
                .Select(node => node.Skin)
        );
        var meshes = Kept(model.Meshes, meshMap);
        int[] materialMap = UsedMap(
            model.Materials.Count,
            meshes.SelectMany(mesh => mesh.Primitives).Select(primitive => primitive.Material)
        );
        var materials = Kept(model.Materials, materialMap);
        int[] textureMap = UsedMap(
            model.Textures.Count,
            materials
                .SelectMany(material =>
                    new[]
                    {
                        material.BaseColorTexture,
                        material.MetallicRoughnessTexture,
                        material.NormalTexture,
                        material.OcclusionTexture,
                        material.EmissiveTexture,
                    }
                )
                .Select(slot => slot?.Texture)
        );
        var textures = Kept(model.Textures, textureMap);
        int[] imageMap = UsedMap(model.Images.Count, textures.Select(texture => texture.Image));
        if (
            meshes.Count == model.Meshes.Count
            && materials.Count == model.Materials.Count
            && textures.Count == model.Textures.Count
            && imageMap.All(index => index >= 0)
            && skinMap.All(index => index >= 0)
        )
        {
            return model;
        }

        return new ModelEdit(model)
        {
            Nodes =
            [
                .. model.Nodes.Select(node =>
                    new NodeEdit(node)
                    {
                        Mesh = Mapped(node.Mesh, meshMap),
                        Skin = node.Mesh is null ? null : Mapped(node.Skin, skinMap),
                    }.Build()
                ),
            ],
            Meshes =
            [
                .. meshes.Select(mesh =>
                    EditTools.WithPrimitives(
                        mesh,
                        [
                            .. mesh.Primitives.Select(primitive =>
                                new PrimitiveEdit(primitive) { Material = Mapped(primitive.Material, materialMap) }.Build()
                            ),
                        ]
                    )
                ),
            ],
            Materials =
            [
                .. materials.Select(material =>
                    material with
                    {
                        BaseColorTexture = Mapped(material.BaseColorTexture, textureMap),
                        MetallicRoughnessTexture = Mapped(material.MetallicRoughnessTexture, textureMap),
                        NormalTexture = Mapped(material.NormalTexture, textureMap),
                        OcclusionTexture = Mapped(material.OcclusionTexture, textureMap),
                        EmissiveTexture = Mapped(material.EmissiveTexture, textureMap),
                    }
                ),
            ],
            Textures = [.. textures.Select(texture => texture with { Image = Mapped(texture.Image, imageMap) })],
            Images = Kept(model.Images, imageMap),
            Skins = Kept(model.Skins, skinMap),
        }.Build();
    }

    // Each index's new position among the used ones, or -1 when nothing uses it.
    private static int[] UsedMap(int count, IEnumerable<int?> used)
    {
        bool[] isUsed = new bool[count];
        foreach (int? index in used)
            if (index is int value && (uint)value < (uint)count)
                isUsed[value] = true;
        int[] map = new int[count];
        int next = 0;
        for (int i = 0; i < count; i++)
            map[i] = isUsed[i] ? next++ : -1;
        return map;
    }

    private static List<T> Kept<T>(IReadOnlyList<T> items, int[] map)
    {
        var kept = new List<T>();
        for (int i = 0; i < items.Count; i++)
            if (map[i] >= 0)
                kept.Add(items[i]);
        return kept;
    }

    private static int? Mapped(int? index, int[] map) =>
        index is int value && (uint)value < (uint)map.Length && map[value] >= 0 ? map[value] : null;

    private static TextureSlot? Mapped(TextureSlot? slot, int[] map) =>
        slot is { } used && Mapped(used.Texture, map) is int texture ? used with { Texture = texture } : null;
}
