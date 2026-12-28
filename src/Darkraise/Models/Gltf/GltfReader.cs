using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Models.Gltf.GltfJson;

namespace Darkraise.Models.Gltf;

/// <summary>Reads glTF 2.0 from <c>.gltf</c> JSON and <c>.glb</c> binary files, and VRM avatars (<c>.vrm</c>), which are GLB files.</summary>
public sealed class GltfReader : IModelReader
{
    /// <inheritdoc/>
    public ModelFormatInfo Format { get; } = new("gltf", "glTF 2.0", [".gltf", ".glb", ".vrm"]);

    /// <inheritdoc/>
    public bool CanRead(ReadOnlySpan<byte> header, string? extension) =>
        GlbContainer.IsGlb(header)
        || string.Equals(extension, ".gltf", StringComparison.OrdinalIgnoreCase)
        || string.Equals(extension, ".glb", StringComparison.OrdinalIgnoreCase)
        || string.Equals(extension, ".vrm", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Model Read(IByteSource source, ModelReadOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        ModelBudget.Check(source.Length, options.Limits.MaxInputBytes, "input bytes");

        Span<byte> magic = stackalloc byte[4];
        int read = source.ReadAt(0, magic);
        GlbChunk json;
        GlbChunk? binary = null;
        if (GlbContainer.IsGlb(magic[..read]))
            (json, binary) = GlbContainer.Read(source, cancellationToken);
        else
            json = new GlbChunk(0, source.Length);

        ModelBudget.Check(json.Length, options.Limits.MaxJsonBytes, "JSON bytes");
        var text = new byte[json.Length];
        source.ReadAt(json.Offset, text);
        ReadOnlyMemory<byte> utf8 = text.AsMemory();
        if (utf8.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            utf8 = utf8[3..];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = options.Limits.MaxNestingDepth });
        }
        catch (JsonException exception)
        {
            throw new MalformedFileException($"Malformed glTF: the JSON is invalid ({exception.Message})", exception);
        }

        using (document)
        {
            return new Loader(document.RootElement, source, binary, options, cancellationToken).Load();
        }
    }

    private sealed class Loader(
        JsonElement root,
        IByteSource source,
        GlbChunk? binary,
        ModelReadOptions options,
        CancellationToken cancellationToken
    )
    {
        // Each set is one more array per vertex: the cap bounds what one accessor named by many attributes can allocate.
        private const int MaxTexCoordSets = 8;

        private static readonly string[] SupportedExtensions = ["KHR_mesh_quantization", "KHR_materials_emissive_strength"];

        private readonly ModelNotes _notes = new();
        private readonly ModelBudget _budget = new(options.Limits);
        private GltfFiles _files = null!;
        private long _reducedVertices;

        // A clip's channels share their keys as a rule, so each accessor is read and charged once.
        private readonly Dictionary<int, float[]> _keyTimes = [];
        private readonly Dictionary<int, float[]> _keyValues = [];
        private GltfBuffers _buffers = null!;

        public Model Load()
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw Malformed("the document is not an object.");
            CheckVersion();
            CheckExtensions();
            ModelBudget.Check(Length(root, "nodes"), options.Limits.MaxNodes, "nodes");
            ModelBudget.Check(Length(root, "meshes"), options.Limits.MaxMeshes, "meshes");
            ModelBudget.Check(Length(root, "materials"), options.Limits.MaxMaterials, "materials");
            ModelBudget.Check(Length(root, "textures"), options.Limits.MaxMaterials, "textures");
            ModelBudget.Check(Length(root, "images"), options.Limits.MaxImages, "images");
            _files = new GltfFiles(options, _budget);
            _buffers = new GltfBuffers(_files, _budget, root, source, binary);

            ModelImage[] images = ReadImages();
            TextureSampler[] samplers = ReadSamplers();
            ModelTexture[] textures = ReadTextures(images.Length, samplers);
            ModelMaterial[] materials = ReadMaterials(textures.Length);
            ModelMesh[] meshes = ReadMeshes(materials.Length);
            ModelSkin[] skins = ReadSkins(Length(root, "nodes"));
            ModelNode[] nodes = ReadNodes(meshes.Length, skins.Length);
            CheckJoints(nodes, meshes, skins);
            int[] roots = ReadSceneRoots(nodes);
            ModelAnimation[] animations = ReadAnimations(nodes, meshes);
            if (_reducedVertices > 0)
            {
                Note(
                    ModelLoadNoteKind.ReducedInfluences,
                    _reducedVertices == 1
                        ? "1 vertex had more than four joint influences; its strongest four were kept."
                        : $"{_reducedVertices:N0} vertices had more than four joint influences; the strongest four of each were kept."
                );
            }

            NoteIfPresent("cameras", ModelLoadNoteKind.SkippedCamera, "cameras are not loaded.");
            return new Model
            {
                Nodes = nodes,
                SceneRoots = roots,
                Skins = skins,
                Animations = animations,
                Meshes = meshes,
                Materials = materials,
                Textures = textures,
                Images = images,
                Report = _notes.Report,
            };
        }

        private void CheckVersion()
        {
            JsonElement asset = GltfJson.Object(root, "asset");
            string version = String(asset, "version") ?? throw Malformed("asset.version is missing.");
            if (!version.StartsWith("2.", StringComparison.Ordinal))
                throw new UnsupportedFormatException($"glTF version {version} is not supported; this reader reads 2.x.");
        }

        private void CheckExtensions()
        {
            foreach (JsonElement required in Array(root, "extensionsRequired"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name =
                    required.ValueKind == JsonValueKind.String
                        ? StringValue(required, "extensionsRequired")
                        : throw Malformed("extensionsRequired holds a non-string.");
                if (!SupportedExtensions.Contains(name, StringComparer.Ordinal))
                    throw new UnsupportedModelExtensionException(name);
            }

            foreach (JsonElement used in Array(root, "extensionsUsed"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name =
                    used.ValueKind == JsonValueKind.String
                        ? StringValue(used, "extensionsUsed")
                        : throw Malformed("extensionsUsed holds a non-string.");
                if (!SupportedExtensions.Contains(name, StringComparer.Ordinal))
                    Note(
                        ModelLoadNoteKind.IgnoredExtension,
                        $"The optional extension '{ModelNotes.Short(name)}' is not supported and was ignored."
                    );
            }
        }

        private void NoteIfPresent(string member, ModelLoadNoteKind kind, string why)
        {
            int count = Length(root, member);
            if (count > 0)
                Note(kind, $"{count} {char.ToUpperInvariant(why[0])}{why[1..]}");
        }

        private void Note(ModelLoadNoteKind kind, string message) => _notes.Add(kind, message);

        private ModelImage[] ReadImages()
        {
            var images = new List<ModelImage>();
            foreach (JsonElement image in Array(root, "images"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? mimeType = String(image, "mimeType");
                string? uri = String(image, "uri");
                byte[] data;
                if (Index(image, "bufferView", _buffers.ViewCount) is { } view)
                {
                    _budget.ImageBytes(_buffers.View(view).Bytes.Length);
                    data = _buffers.CopyView(view);
                }
                else if (uri is not null)
                {
                    mimeType ??= GltfFiles.DataUriMimeType(uri);
                    data = _files.Read(uri) ?? [];
                    if (data.Length == 0 && !GltfFiles.IsDataUri(uri))
                        Note(ModelLoadNoteKind.MissingFile, $"The image file '{ModelNotes.Short(uri)}' was not found.");
                }
                else
                {
                    throw Malformed($"image {images.Count} has neither a uri nor a buffer view.");
                }

                bool external = uri is not null && GltfFiles.DataUriMimeType(uri) is null;
                mimeType = ModelFiles.Sniff(data) ?? mimeType;
                if (data.Length > 0 && mimeType is not ("image/png" or "image/jpeg"))
                    Note(
                        ModelLoadNoteKind.UnsupportedImage,
                        $"Image {images.Count} is {mimeType ?? "of an unknown type"}, neither PNG nor JPEG."
                    );
                images.Add(
                    new ModelImage
                    {
                        Name = String(image, "name"),
                        MimeType = mimeType,
                        Uri = external ? uri : null,
                        Data = data,
                    }
                );
            }

            return [.. images];
        }

        private TextureSampler[] ReadSamplers()
        {
            var samplers = new List<TextureSampler>();
            foreach (JsonElement sampler in Array(root, "samplers"))
            {
                samplers.Add(
                    new TextureSampler(
                        Integer(sampler, "magFilter", 9729, 0, int.MaxValue) switch
                        {
                            9728 => TextureFilter.Nearest,
                            9729 => TextureFilter.Linear,
                            var other => throw Malformed($"magFilter {other} is unknown."),
                        },
                        Integer(sampler, "minFilter", 9987, 0, int.MaxValue) switch
                        {
                            9728 => TextureMinFilter.Nearest,
                            9729 => TextureMinFilter.Linear,
                            9984 => TextureMinFilter.NearestMipmapNearest,
                            9985 => TextureMinFilter.LinearMipmapNearest,
                            9986 => TextureMinFilter.NearestMipmapLinear,
                            9987 => TextureMinFilter.LinearMipmapLinear,
                            var other => throw Malformed($"minFilter {other} is unknown."),
                        },
                        Wrap(sampler, "wrapS"),
                        Wrap(sampler, "wrapT")
                    )
                );
            }

            return [.. samplers];
        }

        private static TextureWrap Wrap(JsonElement sampler, string name) =>
            Integer(sampler, name, 10497, 0, int.MaxValue) switch
            {
                10497 => TextureWrap.Repeat,
                33071 => TextureWrap.ClampToEdge,
                33648 => TextureWrap.MirroredRepeat,
                var other => throw Malformed($"{name} {other} is unknown."),
            };

        private ModelTexture[] ReadTextures(int imageCount, TextureSampler[] samplers)
        {
            var textures = new List<ModelTexture>();
            foreach (JsonElement texture in Array(root, "textures"))
            {
                int? sampler = Index(texture, "sampler", samplers.Length);
                textures.Add(
                    new ModelTexture(
                        Index(texture, "source", imageCount),
                        sampler is { } s ? samplers[s] : TextureSampler.Default
                    )
                );
            }

            return [.. textures];
        }

        private ModelMaterial[] ReadMaterials(int textureCount)
        {
            var materials = new List<ModelMaterial>();
            foreach (JsonElement material in Array(root, "materials"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                JsonElement pbr = OptionalObject(material, "pbrMetallicRoughness") ?? default;
                bool hasPbr = pbr.ValueKind == JsonValueKind.Object;
                JsonElement? normal = OptionalObject(material, "normalTexture");
                JsonElement? occlusion = OptionalObject(material, "occlusionTexture");
                materials.Add(
                    new ModelMaterial
                    {
                        Name = String(material, "name"),
                        BaseColorFactor = hasPbr
                            ? GltfJson.Vector4(pbr, "baseColorFactor", System.Numerics.Vector4.One)
                            : System.Numerics.Vector4.One,
                        BaseColorTexture = hasPbr ? Slot(pbr, "baseColorTexture", textureCount) : null,
                        MetallicFactor = hasPbr ? Float(pbr, "metallicFactor", 1) : 1,
                        RoughnessFactor = hasPbr ? Float(pbr, "roughnessFactor", 1) : 1,
                        MetallicRoughnessTexture = hasPbr ? Slot(pbr, "metallicRoughnessTexture", textureCount) : null,
                        NormalTexture = Slot(material, "normalTexture", textureCount),
                        NormalScale = normal is { } n ? Float(n, "scale", 1) : 1,
                        OcclusionTexture = Slot(material, "occlusionTexture", textureCount),
                        OcclusionStrength = occlusion is { } o ? Float(o, "strength", 1) : 1,
                        EmissiveTexture = Slot(material, "emissiveTexture", textureCount),
                        EmissiveFactor =
                            GltfJson.Vector3(material, "emissiveFactor", System.Numerics.Vector3.Zero)
                            * EmissiveStrength(material),
                        AlphaMode = String(material, "alphaMode") switch
                        {
                            null or "OPAQUE" => AlphaMode.Opaque,
                            "MASK" => AlphaMode.Mask,
                            "BLEND" => AlphaMode.Blend,
                            var other => throw Malformed($"alphaMode '{other}' is unknown."),
                        },
                        AlphaCutoff = Float(material, "alphaCutoff", 0.5f),
                        DoubleSided = Bool(material, "doubleSided", false),
                    }
                );
            }

            return [.. materials];
        }

        private static float EmissiveStrength(JsonElement material)
        {
            if (OptionalObject(material, "extensions") is not { } extensions)
                return 1;
            return OptionalObject(extensions, "KHR_materials_emissive_strength") is { } strength
                ? Float(strength, "emissiveStrength", 1)
                : 1;
        }

        private static TextureSlot? Slot(JsonElement owner, string name, int textureCount)
        {
            if (OptionalObject(owner, name) is not { } info)
                return null;
            return new TextureSlot(
                RequiredIndex(info, "index", textureCount),
                (int)Integer(info, "texCoord", 0, 0, int.MaxValue)
            );
        }

        private ModelMesh[] ReadMeshes(int materialCount)
        {
            var meshes = new List<ModelMesh>();
            foreach (JsonElement mesh in Array(root, "meshes"))
            {
                var primitives = new List<MeshPrimitive>();
                foreach (JsonElement primitive in Array(mesh, "primitives"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ReadPrimitive(primitive, materialCount) is not { } read)
                        continue;
                    if (primitives.Count > 0 && read.Targets.Count != primitives[0].Targets.Count)
                        throw Malformed($"mesh {meshes.Count}'s primitives do not have the same number of morph targets.");
                    primitives.Add(read);
                }

                int targets = primitives.Count == 0 ? 0 : primitives[0].Targets.Count;
                float[] weights = targets == 0 ? [] : FloatList(mesh, "weights") ?? [];
                if (weights.Length != 0 && weights.Length != targets)
                    throw Malformed($"mesh {meshes.Count} has {weights.Length} weights for {targets} morph targets.");
                meshes.Add(
                    new ModelMesh
                    {
                        Name = String(mesh, "name"),
                        Primitives = primitives,
                        TargetNames = targets == 0 ? [] : TargetNames(mesh, targets),
                        Weights = weights,
                    }
                );
            }

            return [.. meshes];
        }

        // extras is the application's own: target names are taken when they are one string per target, as Blender and
        // other exporters write them, and anything else there is left alone.
        private static string[] TargetNames(JsonElement mesh, int targets)
        {
            if (
                !mesh.TryGetProperty("extras", out JsonElement extras)
                || extras.ValueKind != JsonValueKind.Object
                || !extras.TryGetProperty("targetNames", out JsonElement names)
                || names.ValueKind != JsonValueKind.Array
                || names.GetArrayLength() != targets
            )
                return [];
            var result = new string[targets];
            int i = 0;
            foreach (JsonElement name in names.EnumerateArray())
            {
                if (name.ValueKind != JsonValueKind.String)
                    return [];
                result[i++] = StringValue(name, "targetNames");
            }

            return result;
        }

        private List<MorphTarget> ReadTargets(JsonElement primitive, int vertexCount)
        {
            var targets = new List<MorphTarget>();
            foreach (JsonElement target in Array(primitive, "targets"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (target.ValueKind != JsonValueKind.Object)
                    throw Malformed("a morph target is not an object.");
                // A target is as many arrays again as the primitive's vertices.
                _budget.Vertices(vertexCount);
                targets.Add(
                    new MorphTarget
                    {
                        PositionDeltas = Deltas(target, "POSITION", vertexCount),
                        NormalDeltas = Deltas(target, "NORMAL", vertexCount),
                        TangentDeltas = Deltas(target, "TANGENT", vertexCount),
                    }
                );
            }

            return targets;
        }

        private ReadOnlyMemory<Vector3> Deltas(JsonElement target, string attribute, int vertexCount) =>
            Index(target, attribute, _buffers.AccessorCount) is { } accessor
                ? Attribute<Vector3>(accessor, vertexCount, "VEC3")
                : default;

        private MeshPrimitive? ReadPrimitive(JsonElement primitive, int materialCount)
        {
            JsonElement attributes = GltfJson.Object(primitive, "attributes");
            int positionAccessor =
                Index(attributes, "POSITION", _buffers.AccessorCount) ?? throw Malformed("a primitive has no POSITION.");
            (int vertexCount, _) = _buffers.Describe(positionAccessor);
            _budget.Primitives(1);
            _budget.Vertices(vertexCount);

            int mode = (int)Integer(primitive, "mode", 4, 0, 6);
            if (mode < 4)
            {
                Note(ModelLoadNoteKind.SkippedPrimitive, $"A primitive of mode {mode} (points or lines) was left out.");
                return null;
            }

            uint[] vertices;
            if (Index(primitive, "indices", _buffers.AccessorCount) is { } indexAccessor)
            {
                _budget.Indices(_buffers.Describe(indexAccessor).Count);
                vertices = _buffers.ReadIndices(indexAccessor);
                foreach (uint index in vertices)
                {
                    if (index >= vertexCount)
                        throw Malformed($"index {index} is past the primitive's {vertexCount} vertices.");
                }
            }
            else
            {
                _budget.Indices(vertexCount);
                vertices = new uint[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                    vertices[i] = (uint)i;
            }

            if (mode != 4)
                _budget.Indices(Math.Max(vertices.Length - 2, 0) * 3L);
            uint[] indices = Triangles(vertices, mode);

            var texCoords = new List<ReadOnlyMemory<Vector2>>();
            for (int set = 0; Index(attributes, $"TEXCOORD_{set}", _buffers.AccessorCount) is { } accessor; set++)
            {
                if (set == MaxTexCoordSets)
                {
                    Note(ModelLoadNoteKind.SkippedAttribute, $"TEXCOORD_{set} and later texture coordinate sets were left out.");
                    break;
                }

                texCoords.Add(Attribute<Vector2>(accessor, vertexCount, "VEC2"));
            }

            return new MeshPrimitive
            {
                Positions = Attribute<Vector3>(positionAccessor, vertexCount, "VEC3"),
                Normals = Index(attributes, "NORMAL", _buffers.AccessorCount) is { } normals
                    ? Attribute<Vector3>(normals, vertexCount, "VEC3")
                    : default,
                Tangents = Index(attributes, "TANGENT", _buffers.AccessorCount) is { } tangents
                    ? Attribute<Vector4>(tangents, vertexCount, "VEC4")
                    : default,
                TexCoords = texCoords,
                Colors = Index(attributes, "COLOR_0", _buffers.AccessorCount) is { } colors
                    ? Colors(colors, vertexCount)
                    : default,
                Indices = indices,
                Influences = Influences(attributes, vertexCount),
                Material = Index(primitive, "material", materialCount),
                Targets = ReadTargets(primitive, vertexCount),
            };
        }

        // Every JOINTS_n with its WEIGHTS_n; a vertex keeps its four strongest influences, its weights summing to 1, and
        // a joint without weight is joint 0, so no joint number past the skin's is ever followed.
        private JointInfluences[] Influences(JsonElement attributes, int vertexCount)
        {
            var sets = new List<(float[] Joints, float[] Weights)>();
            for (int set = 0; Index(attributes, $"JOINTS_{set}", _buffers.AccessorCount) is { } joints; set++)
            {
                if (set == MaxTexCoordSets)
                {
                    Note(ModelLoadNoteKind.SkippedAttribute, $"JOINTS_{set} and later joint sets were left out.");
                    break;
                }

                int weights =
                    Index(attributes, $"WEIGHTS_{set}", _buffers.AccessorCount)
                    ?? throw Malformed($"JOINTS_{set} has no WEIGHTS_{set}.");
                sets.Add((Attribute<float>(joints, vertexCount, "VEC4", 4), Attribute<float>(weights, vertexCount, "VEC4", 4)));
            }

            if (sets.Count == 0)
                return [];
            var result = new JointInfluences[vertexCount];
            Span<(float Weight, ushort Joint)> all = stackalloc (float, ushort)[MaxTexCoordSets * 4];
            Span<float> w = stackalloc float[4];
            Span<ushort> j = stackalloc ushort[4];
            for (int v = 0; v < vertexCount; v++)
            {
                int count = 0;
                foreach ((float[] joints, float[] weights) in sets)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        float weight = weights[(v * 4) + c];
                        float joint = joints[(v * 4) + c];
                        if (!(weight > 0))
                            continue;
                        if (joint < 0 || joint > ushort.MaxValue || joint != MathF.Floor(joint))
                            throw Malformed($"joint number {joint} is not an unsigned integer.");
                        all[count++] = (weight, (ushort)joint);
                    }
                }

                if (count > 4)
                {
                    _reducedVertices++;
                    all[..count].Sort((a, b) => b.Weight.CompareTo(a.Weight));
                    count = 4;
                }

                float sum = 0;
                for (int i = 0; i < count; i++)
                    sum += all[i].Weight;
                w.Clear();
                j.Clear();
                for (int i = 0; i < count; i++)
                {
                    w[i] = all[i].Weight / sum;
                    j[i] = all[i].Joint;
                }

                result[v] = new JointInfluences(j[0], j[1], j[2], j[3], new Vector4(w[0], w[1], w[2], w[3]));
            }

            return result;
        }

        private ModelSkin[] ReadSkins(int nodeCount)
        {
            var skins = new List<ModelSkin>();
            foreach (JsonElement skin in Array(root, "skins"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var joints = new List<int>();
                foreach (JsonElement joint in Array(skin, "joints"))
                    joints.Add(IndexValue(joint, "joints", nodeCount));
                if (joints.Count == 0)
                    throw Malformed("a skin has no joints.");

                _budget.BufferBytes(joints.Count * 64L);
                var binds = new Matrix4x4[joints.Count];
                if (Index(skin, "inverseBindMatrices", _buffers.AccessorCount) is { } accessor)
                {
                    (int count, string type) = _buffers.Describe(accessor);
                    if (type != "MAT4" || count < joints.Count)
                        throw Malformed($"accessor {accessor} does not hold {joints.Count} inverse bind matrices.");
                    float[] values = _buffers.ReadFloats(accessor, 16, joints.Count);
                    System.Runtime.InteropServices.MemoryMarshal.Cast<float, Matrix4x4>(values.AsSpan()).CopyTo(binds);
                }
                else
                {
                    System.Array.Fill(binds, Matrix4x4.Identity);
                }

                skins.Add(
                    new ModelSkin
                    {
                        Name = String(skin, "name"),
                        Joints = [.. joints],
                        InverseBindMatrices = binds,
                        Skeleton = Index(skin, "skeleton", nodeCount),
                    }
                );
            }

            return [.. skins];
        }

        private void CheckJoints(ModelNode[] nodes, ModelMesh[] meshes, ModelSkin[] skins)
        {
            // The last joint each mesh names, looked for once: any number of nodes may draw one long mesh.
            var lastOf = new Dictionary<int, int>();
            foreach (ModelNode node in nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node is not { Mesh: { } mesh, Skin: { } skin })
                    continue;
                int joints = skins[skin].Joints.Count;
                if (!lastOf.TryGetValue(mesh, out int last))
                    lastOf[mesh] = last = LastJoint(meshes[mesh]);
                if (last >= joints)
                    throw Malformed($"a vertex names a joint past its skin's {joints} joints.");
            }

            static int LastJoint(ModelMesh mesh)
            {
                int last = -1;
                foreach (MeshPrimitive primitive in mesh.Primitives)
                {
                    foreach (JointInfluences at in primitive.Influences.Span)
                        last = Math.Max(last, Math.Max(Math.Max(at.Joint0, at.Joint1), Math.Max(at.Joint2, at.Joint3)));
                }

                return last;
            }
        }

        private ModelAnimation[] ReadAnimations(ModelNode[] nodes, ModelMesh[] meshes)
        {
            var animations = new List<ModelAnimation>();
            bool skippedWeights = false;
            bool skippedMatrix = false;
            foreach (JsonElement animation in Array(root, "animations"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                _budget.BufferBytes(128);
                JsonElement[] samplers = [.. Array(animation, "samplers")];
                var read = new (AnimationInterpolation, int, int)?[samplers.Length];
                var channels = new List<AnimationChannel>();
                foreach (JsonElement channel in Array(animation, "channels"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    JsonElement target = GltfJson.Object(channel, "target");
                    string path = String(target, "path") ?? throw Malformed("an animation channel has no target path.");
                    int sampler = RequiredIndex(channel, "sampler", samplers.Length);
                    if (Index(target, "node", nodes.Length) is not { } node)
                        continue;
                    AnimationPath? kind = path switch
                    {
                        "translation" => AnimationPath.Translation,
                        "rotation" => AnimationPath.Rotation,
                        "scale" => AnimationPath.Scale,
                        "weights" => AnimationPath.Weights,
                        _ => null,
                    };
                    if (kind is null)
                    {
                        Note(
                            ModelLoadNoteKind.SkippedAnimation,
                            $"An animation channel's path '{ModelNotes.Short(path)}' is not played."
                        );
                        continue;
                    }

                    int width = kind == AnimationPath.Rotation ? 4 : 3;
                    if (kind == AnimationPath.Weights)
                    {
                        width = nodes[node].Mesh is int mesh ? meshes[mesh].TargetCount : 0;
                        if (width == 0)
                        {
                            skippedWeights = true;
                            continue;
                        }
                    }
                    else if (nodes[node].Rest is null)
                    {
                        skippedMatrix = true;
                        continue;
                    }

                    channels.Add(Channel(read[sampler] ??= Sampler(samplers[sampler]), node, kind.Value, width));
                }

                animations.Add(new ModelAnimation { Name = String(animation, "name"), Channels = [.. channels] });
            }

            if (skippedWeights)
                Note(
                    ModelLoadNoteKind.SkippedAnimation,
                    "Animation channels of weights for nodes whose mesh has no morph target are not played."
                );
            if (skippedMatrix)
                Note(ModelLoadNoteKind.SkippedAnimation, "Animation channels of nodes given as a matrix are not played.");
            return [.. animations];
        }

        private (AnimationInterpolation Interpolation, int Input, int Output) Sampler(JsonElement sampler)
        {
            AnimationInterpolation interpolation = (String(sampler, "interpolation") ?? "LINEAR") switch
            {
                "LINEAR" => AnimationInterpolation.Linear,
                "STEP" => AnimationInterpolation.Step,
                "CUBICSPLINE" => AnimationInterpolation.CubicSpline,
                string other => throw Malformed($"interpolation '{other}' is not glTF's."),
            };
            return (
                interpolation,
                RequiredIndex(sampler, "input", _buffers.AccessorCount),
                RequiredIndex(sampler, "output", _buffers.AccessorCount)
            );
        }

        // Weights are scalars, as many per key as the mesh has targets; the other paths one vector per key.
        private AnimationChannel Channel(
            (AnimationInterpolation Interpolation, int Input, int Output) sampler,
            int node,
            AnimationPath path,
            int width
        )
        {
            (AnimationInterpolation interpolation, int input, int output) = sampler;
            (int keys, string inputType) = _buffers.Describe(input);
            if (inputType != "SCALAR")
                throw Malformed($"animation input accessor {input} is {inputType}.");
            float[] times = KeyTimes(input, keys);
            bool weights = path == AnimationPath.Weights;
            (int count, string outputType) = _buffers.Describe(output);
            long perKey = (interpolation == AnimationInterpolation.CubicSpline ? 3 : 1) * (weights ? width : 1);
            if (outputType != (weights ? "SCALAR" : $"VEC{width}") || count != keys * perKey)
                throw Malformed($"animation output accessor {output} does not hold {keys * perKey} {path} values.");
            int components = weights ? 1 : width;
            if (!_keyValues.TryGetValue(output, out float[]? values))
            {
                _budget.BufferBytes((long)count * components * sizeof(float));
                _keyValues[output] = values = _buffers.ReadFloats(output, components);
            }

            return new AnimationChannel
            {
                Node = node,
                Path = path,
                Interpolation = interpolation,
                Times = times,
                Values = values,
            };
        }

        private float[] KeyTimes(int input, int keys)
        {
            if (_keyTimes.TryGetValue(input, out float[]? times))
                return times;
            _budget.BufferBytes((long)keys * sizeof(float));
            times = _buffers.ReadFloats(input, 1);
            for (int k = 1; k < times.Length; k++)
            {
                if (!(times[k] > times[k - 1]))
                    throw Malformed($"animation input accessor {input} does not increase.");
            }

            return _keyTimes[input] = times;
        }

        // A list keeps whole triangles; a strip alternates its winding so every triangle faces the same way; a fan
        // shares its first vertex.
        private static uint[] Triangles(uint[] vertices, int mode)
        {
            if (mode == 4)
                return vertices.Length % 3 == 0 ? vertices : vertices[..(vertices.Length / 3 * 3)];
            int count = Math.Max(vertices.Length - 2, 0);
            var triangles = new uint[count * 3];
            for (int i = 0; i < count; i++)
            {
                (uint a, uint b, uint c) =
                    mode == 5
                        ? (
                            i % 2 == 0
                                ? (vertices[i], vertices[i + 1], vertices[i + 2])
                                : (vertices[i + 1], vertices[i], vertices[i + 2])
                        )
                        : (vertices[0], vertices[i + 1], vertices[i + 2]);
                triangles[i * 3] = a;
                triangles[(i * 3) + 1] = b;
                triangles[(i * 3) + 2] = c;
            }

            return triangles;
        }

        private T[] Attribute<T>(int accessor, int vertexCount, string type)
            where T : struct => Attribute<T>(accessor, vertexCount, type, type[^1] - '0');

        private T[] Attribute<T>(int accessor, int vertexCount, string type, int components)
            where T : struct
        {
            (int count, string actual) = _buffers.Describe(accessor);
            if (count != vertexCount)
                throw Malformed($"accessor {accessor} has {count} elements; the primitive has {vertexCount} vertices.");
            if (actual != type)
                throw Malformed($"accessor {accessor} is {actual}, not {type}.");
            return System
                .Runtime.InteropServices.MemoryMarshal.Cast<float, T>(_buffers.ReadFloats(accessor, components))
                .ToArray();
        }

        private Vector4[] Colors(int accessor, int vertexCount)
        {
            (_, string type) = _buffers.Describe(accessor);
            if (type == "VEC4")
                return Attribute<Vector4>(accessor, vertexCount, "VEC4");
            Vector3[] rgb = Attribute<Vector3>(accessor, vertexCount, "VEC3");
            var rgba = new Vector4[rgb.Length];
            for (int i = 0; i < rgb.Length; i++)
                rgba[i] = new Vector4(rgb[i], 1);
            return rgba;
        }

        private ModelNode[] ReadNodes(int meshCount, int skinCount)
        {
            JsonElement[] elements = [.. Array(root, "nodes")];
            var parents = new int[elements.Length];
            System.Array.Fill(parents, -1);
            var children = new int[elements.Length][];
            for (int i = 0; i < elements.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var list = new List<int>();
                foreach (JsonElement child in Array(elements[i], "children"))
                {
                    int index = IndexValue(child, "children", elements.Length);
                    if (parents[index] >= 0 || index == i)
                        throw Malformed($"node {index} has more than one parent.");
                    parents[index] = i;
                    list.Add(index);
                }

                children[i] = [.. list];
            }

            // Each node is walked over once: a walk up ends where an earlier one has been.
            var walk = new int[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int at = i;
                for (; at >= 0 && walk[at] == 0; at = parents[at])
                    walk[at] = i + 1;
                if (at >= 0 && walk[at] == i + 1)
                    throw Malformed($"node {i} is in a cycle.");
            }

            var nodes = new ModelNode[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                nodes[i] = new ModelNode
                {
                    Name = String(elements[i], "name"),
                    Parent = parents[i],
                    Children = children[i],
                    LocalTransform = Transform(elements[i]),
                    Rest = Rest(elements[i]),
                    Mesh = Index(elements[i], "mesh", meshCount),
                    Skin = Index(elements[i], "skin", skinCount),
                };
            }

            return nodes;
        }

        private static Matrix4x4 Transform(JsonElement node)
        {
            if (Floats(node, "matrix", 16) is { } m)
            {
                return new Matrix4x4(
                    m[0],
                    m[1],
                    m[2],
                    m[3],
                    m[4],
                    m[5],
                    m[6],
                    m[7],
                    m[8],
                    m[9],
                    m[10],
                    m[11],
                    m[12],
                    m[13],
                    m[14],
                    m[15]
                );
            }

            return Rest(node)!.Value.ToMatrix();
        }

        private static NodeTransform? Rest(JsonElement node)
        {
            if (Floats(node, "matrix", 16) is not null)
                return null;
            Vector4 rotation = GltfJson.Vector4(node, "rotation", new Vector4(0, 0, 0, 1));
            return new NodeTransform(
                GltfJson.Vector3(node, "translation", System.Numerics.Vector3.Zero),
                new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W),
                GltfJson.Vector3(node, "scale", System.Numerics.Vector3.One)
            );
        }

        private int[] ReadSceneRoots(ModelNode[] nodes)
        {
            int sceneCount = Length(root, "scenes");
            if (sceneCount == 0)
                return [.. Enumerable.Range(0, nodes.Length).Where(i => nodes[i].Parent < 0)];

            int scene = Index(root, "scene", sceneCount) ?? 0;
            JsonElement[] scenes = [.. Array(root, "scenes")];
            var roots = new List<int>();
            foreach (JsonElement node in Array(scenes[scene], "nodes"))
            {
                int index = IndexValue(node, "nodes", nodes.Length);
                if (nodes[index].Parent >= 0)
                    throw Malformed($"scene {scene} lists node {index}, which has a parent.");
                roots.Add(index);
            }

            return [.. roots];
        }
    }
}
