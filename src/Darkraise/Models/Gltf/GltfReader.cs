using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Models.Gltf.GltfJson;

namespace Darkraise.Models.Gltf;

/// <summary>Reads glTF 2.0 from <c>.gltf</c> JSON and <c>.glb</c> binary files.</summary>
public sealed class GltfReader : IModelReader
{
    /// <inheritdoc/>
    public ModelFormatInfo Format { get; } = new("gltf", "glTF 2.0", [".gltf", ".glb"]);

    /// <inheritdoc/>
    public bool CanRead(ReadOnlySpan<byte> header, string? extension) =>
        GlbContainer.IsGlb(header)
        || string.Equals(extension, ".gltf", StringComparison.OrdinalIgnoreCase)
        || string.Equals(extension, ".glb", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Model Read(IByteSource source, ModelReadOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        GltfBudget.Check(source.Length, options.Limits.MaxInputBytes, "input bytes");

        Span<byte> magic = stackalloc byte[4];
        int read = source.ReadAt(0, magic);
        GlbChunk json;
        GlbChunk? binary = null;
        if (GlbContainer.IsGlb(magic[..read]))
            (json, binary) = GlbContainer.Read(source, cancellationToken);
        else
            json = new GlbChunk(0, source.Length);

        GltfBudget.Check(json.Length, options.Limits.MaxJsonBytes, "JSON bytes");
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

        private static readonly string[] SupportedExtensions = ["KHR_mesh_quantization"];

        private readonly List<ModelLoadNote> _notes = [];
        private readonly GltfBudget _budget = new(options.Limits);
        private GltfFiles _files = null!;
        private bool _morphTargets;
        private GltfBuffers _buffers = null!;

        public Model Load()
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw Malformed("the document is not an object.");
            CheckVersion();
            CheckExtensions();
            GltfBudget.Check(Length(root, "nodes"), options.Limits.MaxNodes, "nodes");
            GltfBudget.Check(Length(root, "meshes"), options.Limits.MaxMeshes, "meshes");
            GltfBudget.Check(Length(root, "images"), options.Limits.MaxImages, "images");
            _files = new GltfFiles(options, _budget);
            _buffers = new GltfBuffers(_files, _budget, root, source, binary);

            ModelImage[] images = ReadImages();
            TextureSampler[] samplers = ReadSamplers();
            ModelTexture[] textures = ReadTextures(images.Length, samplers);
            ModelMaterial[] materials = ReadMaterials(textures.Length);
            ModelMesh[] meshes = ReadMeshes(materials.Length);
            ModelNode[] nodes = ReadNodes(meshes.Length);
            int[] roots = ReadSceneRoots(nodes);
            if (_morphTargets)
                Note(ModelLoadNoteKind.SkippedMorphTargets, "Morph targets are not loaded; the model renders undeformed.");
            NoteIfPresent("skins", ModelLoadNoteKind.SkippedSkin, "skins are not loaded yet; the model renders in its bind pose.");
            NoteIfPresent("animations", ModelLoadNoteKind.SkippedAnimation, "animation clips are not loaded yet.");
            NoteIfPresent("cameras", ModelLoadNoteKind.SkippedCamera, "cameras are not loaded.");
            return new Model
            {
                Nodes = nodes,
                SceneRoots = roots,
                Meshes = meshes,
                Materials = materials,
                Textures = textures,
                Images = images,
                Report = _notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport([.. _notes]),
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
                string name = required.ValueKind == JsonValueKind.String ? required.GetString()! : throw Malformed("extensionsRequired holds a non-string.");
                if (!SupportedExtensions.Contains(name, StringComparer.Ordinal))
                    throw new UnsupportedModelExtensionException(name);
            }

            foreach (JsonElement used in Array(root, "extensionsUsed"))
            {
                string name = used.ValueKind == JsonValueKind.String ? used.GetString()! : throw Malformed("extensionsUsed holds a non-string.");
                if (!SupportedExtensions.Contains(name, StringComparer.Ordinal))
                    Note(ModelLoadNoteKind.IgnoredExtension, $"The optional extension '{name}' is not supported and was ignored.");
            }
        }

        private void NoteIfPresent(string member, ModelLoadNoteKind kind, string why)
        {
            int count = Length(root, member);
            if (count > 0)
                Note(kind, $"{count} {char.ToUpperInvariant(why[0])}{why[1..]}");
        }

        private void Note(ModelLoadNoteKind kind, string message) => _notes.Add(new ModelLoadNote(kind, message));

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
                        Note(ModelLoadNoteKind.MissingFile, $"The image file '{uri}' was not found.");
                }
                else
                {
                    throw Malformed($"image {images.Count} has neither a uri nor a buffer view.");
                }

                bool external = uri is not null && GltfFiles.DataUriMimeType(uri) is null;
                mimeType = Sniff(data) ?? mimeType;
                if (data.Length > 0 && mimeType is not ("image/png" or "image/jpeg"))
                    Note(ModelLoadNoteKind.UnsupportedImage, $"Image {images.Count} is {mimeType ?? "of an unknown type"}, neither PNG nor JPEG.");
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

        private static string? Sniff(ReadOnlySpan<byte> data)
        {
            if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
                return "image/png";
            if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
                return "image/jpeg";
            return null;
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
                        EmissiveFactor = GltfJson.Vector3(material, "emissiveFactor", System.Numerics.Vector3.Zero),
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
                    if (ReadPrimitive(primitive, materialCount) is { } read)
                        primitives.Add(read);
                }

                meshes.Add(new ModelMesh { Name = String(mesh, "name"), Primitives = primitives });
            }

            return [.. meshes];
        }

        private MeshPrimitive? ReadPrimitive(JsonElement primitive, int materialCount)
        {
            JsonElement attributes = GltfJson.Object(primitive, "attributes");
            int positionAccessor =
                Index(attributes, "POSITION", _buffers.AccessorCount) ?? throw Malformed("a primitive has no POSITION.");
            (int vertexCount, _) = _buffers.Describe(positionAccessor);
            _budget.Primitives(1);
            _budget.Vertices(vertexCount);

            _morphTargets |= Length(primitive, "targets") > 0;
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
                Material = Index(primitive, "material", materialCount),
            };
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
                (uint a, uint b, uint c) = mode == 5
                    ? (i % 2 == 0 ? (vertices[i], vertices[i + 1], vertices[i + 2]) : (vertices[i + 1], vertices[i], vertices[i + 2]))
                    : (vertices[0], vertices[i + 1], vertices[i + 2]);
                triangles[i * 3] = a;
                triangles[(i * 3) + 1] = b;
                triangles[(i * 3) + 2] = c;
            }

            return triangles;
        }

        private T[] Attribute<T>(int accessor, int vertexCount, string type)
            where T : struct
        {
            (int count, string actual) = _buffers.Describe(accessor);
            if (count != vertexCount)
                throw Malformed($"accessor {accessor} has {count} elements; the primitive has {vertexCount} vertices.");
            if (actual != type)
                throw Malformed($"accessor {accessor} is {actual}, not {type}.");
            int components = type[^1] - '0';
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

        private ModelNode[] ReadNodes(int meshCount)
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

            for (int i = 0; i < elements.Length; i++)
            {
                int steps = 0;
                for (int at = parents[i]; at >= 0; at = parents[at])
                {
                    if (++steps > elements.Length)
                        throw Malformed($"node {i} is in a cycle.");
                }
            }

            var nodes = new ModelNode[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                nodes[i] = new ModelNode
                {
                    Name = String(elements[i], "name"),
                    Parent = parents[i],
                    Children = children[i],
                    LocalTransform = Transform(elements[i]),
                    Mesh = Index(elements[i], "mesh", meshCount),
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

            Vector3 scale = GltfJson.Vector3(node, "scale", System.Numerics.Vector3.One);
            Vector4 rotation = GltfJson.Vector4(node, "rotation", new Vector4(0, 0, 0, 1));
            Vector3 translation = GltfJson.Vector3(node, "translation", System.Numerics.Vector3.Zero);
            return Matrix4x4.CreateScale(scale)
                * Matrix4x4.CreateFromQuaternion(new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W))
                * Matrix4x4.CreateTranslation(translation);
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
