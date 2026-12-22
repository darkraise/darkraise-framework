using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Models.Gltf;

/// <summary>How <see cref="GlbWriter"/> writes a model.</summary>
public sealed record GlbWriteOptions
{
    /// <summary>The default options.</summary>
    public static GlbWriteOptions Default { get; } = new();

    /// <summary>
    /// The codecs that decode an image which is neither PNG nor JPEG so it can be written as PNG; null uses
    /// <see cref="CodecRegistry.CreateDefault"/>. An image none of them decodes is left out.
    /// </summary>
    public CodecRegistry? Codecs { get; init; }

    /// <summary>The limits an image converted to PNG is decoded within.</summary>
    public DecodeLimits ImageLimits { get; init; } =
        DecodeLimits.Default with
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 268_435_456,
        };
}

/// <summary>What <see cref="GlbWriter"/> converted or left out of a model, and why.</summary>
/// <param name="Notes">One note per converted or left-out part, in the order met.</param>
public sealed record GlbWriteResult(IReadOnlyList<GlbWriteNote> Notes);

/// <summary>One converted or left-out part of a written model.</summary>
/// <param name="Kind">What happened to it.</param>
/// <param name="Message">Which part, and why.</param>
public sealed record GlbWriteNote(GlbWriteNoteKind Kind, string Message);

/// <summary>What a write note is about.</summary>
public enum GlbWriteNoteKind
{
    /// <summary>An image that is neither PNG nor JPEG, written as PNG.</summary>
    ConvertedImage,

    /// <summary>An image with no data or that no codec decodes; the material slots of its textures were left out.</summary>
    LeftOutImage,

    /// <summary>A texture that names no image; the material slots using it were left out.</summary>
    LeftOutTexture,

    /// <summary>A primitive without triangles, or a mesh left with none, which glTF cannot hold.</summary>
    LeftOutPrimitive,

    /// <summary>
    /// An animation channel of a node given as a matrix, a weights channel of a node whose mesh was left out, or a clip
    /// left with no channel.
    /// </summary>
    LeftOutAnimation,

    /// <summary>A node matrix that does not decompose into translation, rotation and scale, which glTF requires; it is written as it is.</summary>
    NonTrsMatrix,
}

/// <summary>
/// Writes a <see cref="Model"/> as a GLB file: nodes, meshes with their morph targets, materials, textures with their
/// images embedded, skins and animation clips. Floats are written so that <see cref="GltfReader"/> reads every value back bit for bit.
/// </summary>
public static class GlbWriter
{
    /// <summary>Writes <paramref name="model"/> to <paramref name="output"/> as GLB.</summary>
    /// <param name="model">The model.</param>
    /// <param name="output">The stream the file is written to, from its current position.</param>
    /// <param name="options">The codecs for image conversion; <see cref="GlbWriteOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the write; what was written to <paramref name="output"/> is then incomplete.</param>
    /// <returns>What was converted or left out.</returns>
    /// <exception cref="ArgumentException">
    /// The model refers to a part it does not hold, holds a value JSON cannot (NaN or infinity), or needs a file larger
    /// than GLB's 4 GiB.
    /// </exception>
    /// <exception cref="OperationCanceledException">The write was cancelled.</exception>
    public static GlbWriteResult Write(
        Model model,
        Stream output,
        GlbWriteOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(output);
        var builder = new Builder(model, options ?? GlbWriteOptions.Default, cancellationToken);
        builder.Build();
        builder.WriteTo(output);
        return new GlbWriteResult([.. builder.Notes]);
    }

    private sealed class Builder(Model model, GlbWriteOptions options, CancellationToken cancellationToken)
    {
        private const int Float = 5126;
        private const int UnsignedShort = 5123;
        private const int UnsignedInt = 5125;
        private const int ArrayBuffer = 34962;
        private const int ElementArrayBuffer = 34963;
        private const string EmissiveStrength = "KHR_materials_emissive_strength";

        private readonly List<IPiece> _pieces = [];
        private readonly List<(long Offset, long Length, int? Target)> _views = [];
        private readonly List<Accessor> _accessors = [];
        private readonly Dictionary<(object, int, int), int> _timeAccessors = [];
        private readonly ArrayBufferWriter<byte> _json = new();
        private long _binaryLength;
        private bool _emissiveStrength;

        public List<GlbWriteNote> Notes { get; } = [];

        public void Build()
        {
            Check(model);
            int[] images = Images(out List<ReadOnlyMemory<byte>> imageData, out List<(string? Name, string Mime)> imageInfo);
            int[] textures = TextureMap(images);
            int[] meshes = MeshMap();

            using var json = new Utf8JsonWriter(_json);
            json.WriteStartObject();
            json.WriteStartObject("asset");
            json.WriteString("version", "2.0");
            json.WriteString("generator", "Darkraise GlbWriter");
            json.WriteEndObject();

            WriteScene(json);
            WriteNodes(json, meshes);
            WriteMeshes(json, meshes);
            WriteMaterials(json, textures);
            WriteTextures(json, images, textures);
            WriteImages(json, imageData, imageInfo);
            WriteSkins(json);
            WriteAnimations(json, meshes);
            if (_emissiveStrength)
            {
                json.WriteStartArray("extensionsUsed");
                json.WriteStringValue(EmissiveStrength);
                json.WriteEndArray();
            }

            WriteAccessors(json);
            WriteViews(json);
            json.WriteEndObject();
        }

        public void WriteTo(Stream output)
        {
            long jsonLength = Align(_json.WrittenCount);
            long binaryLength = Align(_binaryLength);
            long total = 12 + 8 + jsonLength + (binaryLength > 0 ? 8 + binaryLength : 0);
            if (total > uint.MaxValue)
                throw new ArgumentException($"The model needs a {total:N0}-byte GLB; the format holds at most 4 GiB.");

            Span<byte> header = stackalloc byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(header, GlbContainer.Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 2);
            BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)total);
            output.Write(header);

            WriteChunkHeader(output, jsonLength, 0x4E4F534A);
            output.Write(_json.WrittenSpan);
            for (long pad = _json.WrittenCount; pad < jsonLength; pad++)
                output.WriteByte(0x20);
            if (binaryLength == 0)
                return;

            WriteChunkHeader(output, binaryLength, 0x004E4942);
            long at = 0;
            foreach (IPiece piece in _pieces)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Zeros(output, Align(at) - at);
                piece.WriteTo(output);
                at = Align(at) + piece.Length;
            }

            Zeros(output, binaryLength - at);
        }

        private static void WriteChunkHeader(Stream output, long length, uint type)
        {
            Span<byte> chunk = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(chunk, (uint)length);
            BinaryPrimitives.WriteUInt32LittleEndian(chunk[4..], type);
            output.Write(chunk);
        }

        private static void Zeros(Stream output, long count)
        {
            for (long i = 0; i < count; i++)
                output.WriteByte(0);
        }

        private static long Align(long value) => (value + 3) & ~3L;

        private void Note(GlbWriteNoteKind kind, string message) => Notes.Add(new GlbWriteNote(kind, message));

        // Images: PNG and JPEG as they are, others converted to PNG; an image with no data, or that no codec decodes, is
        // left out (-1), and every texture using it with it.
        private int[] Images(out List<ReadOnlyMemory<byte>> data, out List<(string? Name, string Mime)> info)
        {
            data = [];
            info = [];
            var map = new int[model.Images.Count];
            CodecRegistry? codecs = null;
            for (int i = 0; i < model.Images.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ModelImage image = model.Images[i];
                string label = image.Name ?? image.Uri ?? "embedded";
                map[i] = -1;
                if (image.Data.IsEmpty)
                {
                    Note(
                        GlbWriteNoteKind.LeftOutImage,
                        $"Image {i} ({label}) has no data; the material slots of its textures were left out."
                    );
                    continue;
                }

                string? mime = ModelFiles.Sniff(image.Data.Span);
                ReadOnlyMemory<byte> bytes = image.Data;
                if (mime is null)
                {
                    codecs ??= options.Codecs ?? CodecRegistry.CreateDefault();
                    try
                    {
                        bytes = ToPng(codecs, image.Data);
                        mime = "image/png";
                        Note(
                            GlbWriteNoteKind.ConvertedImage,
                            $"Image {i} ({label}) is {image.MimeType ?? "neither PNG nor JPEG"}; it was written as PNG."
                        );
                    }
                    catch (Exception exception)
                        when (exception is ImagingException or InvalidDataException or EndOfStreamException)
                    {
                        Note(
                            GlbWriteNoteKind.LeftOutImage,
                            $"Image {i} ({label}) could not be decoded ({exception.Message}); the material slots of its textures were left out."
                        );
                        continue;
                    }
                }

                map[i] = data.Count;
                data.Add(bytes);
                info.Add((image.Name, mime));
            }

            return map;
        }

        private byte[] ToPng(CodecRegistry codecs, ReadOnlyMemory<byte> data)
        {
            using IByteSource source = ByteSource.FromMemory(data);
            ImageInfo info = codecs.Identify(source, options.ImageLimits, null, cancellationToken);
            PixelFormat format = info.BitsPerSample > 8 ? PixelFormat.Rgba16 : PixelFormat.Rgba8;
            using PixelBuffer pixels = codecs.DecodeToBuffer(source, 0, options.ImageLimits, format, null, cancellationToken);
            using var png = new MemoryStream();
            codecs.Encode("png", [new EncodeFrame(pixels)], png, new EncoderOptions(), cancellationToken);
            return png.ToArray();
        }

        private int[] TextureMap(int[] images)
        {
            var map = new int[model.Textures.Count];
            int next = 0;
            for (int t = 0; t < map.Length; t++)
            {
                if (model.Textures[t].Image is not int image)
                {
                    map[t] = -1;
                    Note(
                        GlbWriteNoteKind.LeftOutTexture,
                        $"Texture {t} names no image; the material slots using it were left out."
                    );
                }
                else
                {
                    map[t] = images[image] < 0 ? -1 : next++;
                }
            }

            return map;
        }

        // glTF holds no mesh without a primitive and no primitive without a triangle.
        private int[] MeshMap()
        {
            var map = new int[model.Meshes.Count];
            int next = 0;
            for (int m = 0; m < map.Length; m++)
            {
                ModelMesh mesh = model.Meshes[m];
                int kept = 0;
                for (int p = 0; p < mesh.Primitives.Count; p++)
                {
                    if (HasTriangles(mesh.Primitives[p]))
                        kept++;
                    else
                        Note(
                            GlbWriteNoteKind.LeftOutPrimitive,
                            $"Primitive {p} of mesh {m} ({mesh.Name ?? "unnamed"}) has no triangle and was left out."
                        );
                }

                map[m] = kept > 0 ? next++ : -1;
                if (kept == 0 && mesh.Primitives.Count > 0)
                    Note(
                        GlbWriteNoteKind.LeftOutPrimitive,
                        $"Mesh {m} ({mesh.Name ?? "unnamed"}) has no triangle left and was left out."
                    );
            }

            return map;
        }

        private static bool HasTriangles(MeshPrimitive primitive) =>
            primitive.Positions.Length > 0 && primitive.Indices.Length >= 3;

        private void WriteScene(Utf8JsonWriter json)
        {
            IEnumerable<int> roots =
                model.SceneRoots.Count > 0
                    ? model.SceneRoots
                    : Enumerable.Range(0, model.Nodes.Count).Where(node => model.Nodes[node].Parent < 0);
            json.WriteNumber("scene", 0);
            json.WriteStartArray("scenes");
            json.WriteStartObject();
            WriteIndices(json, "nodes", roots);
            json.WriteEndObject();
            json.WriteEndArray();
        }

        private void WriteNodes(Utf8JsonWriter json, int[] meshes)
        {
            if (model.Nodes.Count == 0)
                return;
            json.WriteStartArray("nodes");
            for (int n = 0; n < model.Nodes.Count; n++)
            {
                ModelNode node = model.Nodes[n];
                json.WriteStartObject();
                if (node.Name is not null)
                    json.WriteString("name", node.Name);
                if (node.Children.Count > 0)
                    WriteIndices(json, "children", node.Children);
                if (node.Mesh is int mesh && meshes[mesh] >= 0)
                    json.WriteNumber("mesh", meshes[mesh]);
                if (node.Skin is int skin)
                    json.WriteNumber("skin", skin);
                if (node.Rest is { } rest)
                {
                    WriteFloats(json, "translation", rest.Translation.X, rest.Translation.Y, rest.Translation.Z);
                    WriteFloats(json, "rotation", rest.Rotation.X, rest.Rotation.Y, rest.Rotation.Z, rest.Rotation.W);
                    WriteFloats(json, "scale", rest.Scale.X, rest.Scale.Y, rest.Scale.Z);
                }
                else
                {
                    Matrix4x4 m = node.LocalTransform;
                    if (!IsTrs(m))
                        Note(
                            GlbWriteNoteKind.NonTrsMatrix,
                            $"Node {n} ({node.Name ?? "unnamed"}) has a matrix with shear or projection, which glTF does not allow."
                        );
                    WriteFloats(
                        json,
                        "matrix",
                        m.M11,
                        m.M12,
                        m.M13,
                        m.M14,
                        m.M21,
                        m.M22,
                        m.M23,
                        m.M24,
                        m.M31,
                        m.M32,
                        m.M33,
                        m.M34,
                        m.M41,
                        m.M42,
                        m.M43,
                        m.M44
                    );
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private static bool IsTrs(Matrix4x4 m)
        {
            if (m.M14 != 0 || m.M24 != 0 || m.M34 != 0 || m.M44 != 1)
                return false;
            if (!Matrix4x4.Decompose(m, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
                return m.GetDeterminant() == 0;
            Matrix4x4 again = new NodeTransform(translation, rotation, scale).ToMatrix();
            float size = MathF.Max(1, MathF.Max(MathF.Abs(scale.X), MathF.Max(MathF.Abs(scale.Y), MathF.Abs(scale.Z))));
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    if (MathF.Abs(m[row, column] - again[row, column]) > 1e-4f * size)
                        return false;
                }
            }

            return true;
        }

        private void WriteMeshes(Utf8JsonWriter json, int[] meshes)
        {
            if (!meshes.Any(m => m >= 0))
                return;
            json.WriteStartArray("meshes");
            for (int m = 0; m < model.Meshes.Count; m++)
            {
                if (meshes[m] < 0)
                    continue;
                ModelMesh mesh = model.Meshes[m];
                json.WriteStartObject();
                if (mesh.Name is not null)
                    json.WriteString("name", mesh.Name);
                json.WriteStartArray("primitives");
                foreach (MeshPrimitive primitive in mesh.Primitives)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (HasTriangles(primitive))
                        WritePrimitive(json, primitive);
                }

                json.WriteEndArray();
                if (mesh.TargetCount > 0)
                    WriteTargetInfo(json, mesh);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        // The rest weights, and the targets' names where exporters and viewers agree to keep them: extras.targetNames.
        private static void WriteTargetInfo(Utf8JsonWriter json, ModelMesh mesh)
        {
            if (mesh.Weights.Count > 0)
                WriteFloats(json, "weights", [.. mesh.Weights]);
            if (mesh.TargetNames.Count == 0)
                return;
            json.WriteStartObject("extras");
            json.WriteStartArray("targetNames");
            foreach (string name in mesh.TargetNames)
                json.WriteStringValue(name);
            json.WriteEndArray();
            json.WriteEndObject();
        }

        // glTF holds no target without an attribute: one that moves nothing is written as position deltas of zero.
        private void WriteTargets(Utf8JsonWriter json, MeshPrimitive primitive, int count)
        {
            json.WriteStartArray("targets");
            foreach (MorphTarget target in primitive.Targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                json.WriteStartObject();
                bool empty = target.NormalDeltas.IsEmpty && target.TangentDeltas.IsEmpty;
                if (!target.PositionDeltas.IsEmpty || empty)
                {
                    ReadOnlyMemory<Vector3> deltas = target.PositionDeltas.IsEmpty ? new Vector3[count] : target.PositionDeltas;
                    (Vector3 min, Vector3 max) = Bounds(deltas.Span);
                    json.WriteNumber(
                        "POSITION",
                        AddAccessor(
                            new Piece<Vector3>(deltas),
                            ArrayBuffer,
                            Float,
                            count,
                            "VEC3",
                            [min.X, min.Y, min.Z],
                            [max.X, max.Y, max.Z]
                        )
                    );
                }

                if (!target.NormalDeltas.IsEmpty)
                    json.WriteNumber(
                        "NORMAL",
                        AddAccessor(new Piece<Vector3>(target.NormalDeltas), ArrayBuffer, Float, count, "VEC3")
                    );
                if (!target.TangentDeltas.IsEmpty)
                    json.WriteNumber(
                        "TANGENT",
                        AddAccessor(new Piece<Vector3>(target.TangentDeltas), ArrayBuffer, Float, count, "VEC3")
                    );
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private void WritePrimitive(Utf8JsonWriter json, MeshPrimitive primitive)
        {
            int count = primitive.Positions.Length;
            json.WriteStartObject();
            json.WriteStartObject("attributes");
            (Vector3 min, Vector3 max) = Bounds(primitive.Positions.Span);
            json.WriteNumber(
                "POSITION",
                AddAccessor(
                    new Piece<Vector3>(primitive.Positions),
                    ArrayBuffer,
                    Float,
                    count,
                    "VEC3",
                    [min.X, min.Y, min.Z],
                    [max.X, max.Y, max.Z]
                )
            );
            if (!primitive.Normals.IsEmpty)
                json.WriteNumber("NORMAL", AddAccessor(new Piece<Vector3>(primitive.Normals), ArrayBuffer, Float, count, "VEC3"));
            if (!primitive.Tangents.IsEmpty)
                json.WriteNumber(
                    "TANGENT",
                    AddAccessor(new Piece<Vector4>(primitive.Tangents), ArrayBuffer, Float, count, "VEC4")
                );
            for (int set = 0; set < primitive.TexCoords.Count; set++)
                json.WriteNumber(
                    $"TEXCOORD_{set}",
                    AddAccessor(new Piece<Vector2>(primitive.TexCoords[set]), ArrayBuffer, Float, count, "VEC2")
                );
            if (!primitive.Colors.IsEmpty)
                json.WriteNumber("COLOR_0", AddAccessor(new Piece<Vector4>(primitive.Colors), ArrayBuffer, Float, count, "VEC4"));
            if (!primitive.Influences.IsEmpty)
            {
                ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
                var joints = new ushort[count * 4];
                var weights = new Vector4[count];
                for (int v = 0; v < count; v++)
                {
                    JointInfluences at = influences[v];
                    joints[v * 4] = at.Joint0;
                    joints[(v * 4) + 1] = at.Joint1;
                    joints[(v * 4) + 2] = at.Joint2;
                    joints[(v * 4) + 3] = at.Joint3;
                    weights[v] = at.Weights;
                }

                json.WriteNumber("JOINTS_0", AddAccessor(new Piece<ushort>(joints), ArrayBuffer, UnsignedShort, count, "VEC4"));
                json.WriteNumber("WEIGHTS_0", AddAccessor(new Piece<Vector4>(weights), ArrayBuffer, Float, count, "VEC4"));
            }

            json.WriteEndObject();

            // 65,535 is the primitive restart value glTF reserves in 16-bit indices.
            int indices = primitive.Indices.Length / 3 * 3;
            ReadOnlyMemory<uint> triangles = primitive.Indices[..indices];
            if (count <= ushort.MaxValue)
            {
                ReadOnlySpan<uint> source = triangles.Span;
                var narrow = new ushort[indices];
                for (int i = 0; i < indices; i++)
                    narrow[i] = (ushort)source[i];
                json.WriteNumber(
                    "indices",
                    AddAccessor(new Piece<ushort>(narrow), ElementArrayBuffer, UnsignedShort, indices, "SCALAR")
                );
            }
            else
            {
                json.WriteNumber(
                    "indices",
                    AddAccessor(new Piece<uint>(triangles), ElementArrayBuffer, UnsignedInt, indices, "SCALAR")
                );
            }

            if (primitive.Material is int material)
                json.WriteNumber("material", material);
            if (primitive.Targets.Count > 0)
                WriteTargets(json, primitive, count);
            json.WriteEndObject();
        }

        private static (Vector3 Min, Vector3 Max) Bounds(ReadOnlySpan<Vector3> positions)
        {
            Vector3 min = positions[0];
            Vector3 max = positions[0];
            foreach (Vector3 position in positions)
            {
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
            }

            return (min, max);
        }

        private void WriteMaterials(Utf8JsonWriter json, int[] textures)
        {
            if (model.Materials.Count == 0)
                return;
            json.WriteStartArray("materials");
            foreach (ModelMaterial material in model.Materials)
            {
                json.WriteStartObject();
                if (material.Name is not null)
                    json.WriteString("name", material.Name);
                json.WriteStartObject("pbrMetallicRoughness");
                Vector4 color = material.BaseColorFactor;
                WriteFloats(json, "baseColorFactor", color.X, color.Y, color.Z, color.W);
                WriteSlot(json, "baseColorTexture", material.BaseColorTexture, textures);
                WriteFloat(json, "metallicFactor", material.MetallicFactor);
                WriteFloat(json, "roughnessFactor", material.RoughnessFactor);
                WriteSlot(json, "metallicRoughnessTexture", material.MetallicRoughnessTexture, textures);
                json.WriteEndObject();
                if (WriteSlot(json, "normalTexture", material.NormalTexture, textures, close: false))
                {
                    WriteFloat(json, "scale", material.NormalScale);
                    json.WriteEndObject();
                }

                if (WriteSlot(json, "occlusionTexture", material.OcclusionTexture, textures, close: false))
                {
                    WriteFloat(json, "strength", material.OcclusionStrength);
                    json.WriteEndObject();
                }

                WriteSlot(json, "emissiveTexture", material.EmissiveTexture, textures);
                WriteEmissive(json, material.EmissiveFactor);
                json.WriteString(
                    "alphaMode",
                    material.AlphaMode switch
                    {
                        AlphaMode.Mask => "MASK",
                        AlphaMode.Blend => "BLEND",
                        _ => "OPAQUE",
                    }
                );
                if (material.AlphaMode == AlphaMode.Mask)
                    WriteFloat(json, "alphaCutoff", material.AlphaCutoff);
                json.WriteBoolean("doubleSided", material.DoubleSided);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        // glTF's emissive factor stops at 1; a brighter colour is a factor times a strength. A power-of-two strength
        // makes both the division here and the reader's multiplication exact.
        private void WriteEmissive(Utf8JsonWriter json, Vector3 emissive)
        {
            float brightest = MathF.Max(emissive.X, MathF.Max(emissive.Y, emissive.Z));
            if (!(brightest > 1))
            {
                WriteFloats(json, "emissiveFactor", emissive.X, emissive.Y, emissive.Z);
                return;
            }

            Finite(brightest, "an emissive factor");
            int exponent = (int)Math.Ceiling(Math.Log2(brightest));
            while (MathF.ScaleB(brightest, -exponent) > 1)
                exponent++;
            WriteFloats(
                json,
                "emissiveFactor",
                MathF.ScaleB(emissive.X, -exponent),
                MathF.ScaleB(emissive.Y, -exponent),
                MathF.ScaleB(emissive.Z, -exponent)
            );
            json.WriteStartObject("extensions");
            json.WriteStartObject(EmissiveStrength);
            WriteFloat(json, "emissiveStrength", MathF.ScaleB(1, exponent));
            json.WriteEndObject();
            json.WriteEndObject();
            _emissiveStrength = true;
        }

        private static bool WriteSlot(Utf8JsonWriter json, string name, TextureSlot? slot, int[] textures, bool close = true)
        {
            if (slot is not { } s || textures[s.Texture] < 0)
                return false;
            json.WriteStartObject(name);
            json.WriteNumber("index", textures[s.Texture]);
            if (s.TexCoord != 0)
                json.WriteNumber("texCoord", s.TexCoord);
            if (close)
                json.WriteEndObject();
            return true;
        }

        private void WriteTextures(Utf8JsonWriter json, int[] images, int[] textures)
        {
            if (!textures.Any(t => t >= 0))
                return;
            var samplers = new List<TextureSampler>();
            json.WriteStartArray("textures");
            for (int t = 0; t < model.Textures.Count; t++)
            {
                if (textures[t] < 0)
                    continue;
                ModelTexture texture = model.Textures[t];
                int sampler = samplers.IndexOf(texture.Sampler);
                if (sampler < 0)
                {
                    sampler = samplers.Count;
                    samplers.Add(texture.Sampler);
                }

                json.WriteStartObject();
                json.WriteNumber("source", images[texture.Image!.Value]);
                json.WriteNumber("sampler", sampler);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("samplers");
            foreach (TextureSampler sampler in samplers)
            {
                json.WriteStartObject();
                json.WriteNumber("magFilter", sampler.MagFilter == TextureFilter.Nearest ? 9728 : 9729);
                json.WriteNumber(
                    "minFilter",
                    sampler.MinFilter switch
                    {
                        TextureMinFilter.Nearest => 9728,
                        TextureMinFilter.Linear => 9729,
                        TextureMinFilter.NearestMipmapNearest => 9984,
                        TextureMinFilter.LinearMipmapNearest => 9985,
                        TextureMinFilter.NearestMipmapLinear => 9986,
                        _ => 9987,
                    }
                );
                json.WriteNumber("wrapS", Wrap(sampler.WrapS));
                json.WriteNumber("wrapT", Wrap(sampler.WrapT));
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private static int Wrap(TextureWrap wrap) =>
            wrap switch
            {
                TextureWrap.ClampToEdge => 33071,
                TextureWrap.MirroredRepeat => 33648,
                _ => 10497,
            };

        private void WriteImages(Utf8JsonWriter json, List<ReadOnlyMemory<byte>> data, List<(string? Name, string Mime)> info)
        {
            if (data.Count == 0)
                return;
            json.WriteStartArray("images");
            for (int i = 0; i < data.Count; i++)
            {
                json.WriteStartObject();
                if (info[i].Name is { } name)
                    json.WriteString("name", name);
                json.WriteString("mimeType", info[i].Mime);
                json.WriteNumber("bufferView", AddView(new Piece<byte>(data[i]), null));
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private void WriteSkins(Utf8JsonWriter json)
        {
            if (model.Skins.Count == 0)
                return;
            json.WriteStartArray("skins");
            foreach (ModelSkin skin in model.Skins)
            {
                json.WriteStartObject();
                if (skin.Name is not null)
                    json.WriteString("name", skin.Name);
                WriteIndices(json, "joints", skin.Joints);
                Matrix4x4[] binds = [.. skin.InverseBindMatrices];
                json.WriteNumber(
                    "inverseBindMatrices",
                    AddAccessor(new Piece<Matrix4x4>(binds), null, Float, binds.Length, "MAT4")
                );
                if (skin.Skeleton is int skeleton)
                    json.WriteNumber("skeleton", skeleton);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private void WriteAnimations(Utf8JsonWriter json, int[] meshes)
        {
            var written = new List<(ModelAnimation Clip, List<AnimationChannel> Channels)>();
            bool skippedMatrix = false;
            bool skippedWeights = false;
            for (int a = 0; a < model.Animations.Count; a++)
            {
                ModelAnimation clip = model.Animations[a];
                var channels = new List<AnimationChannel>();
                foreach (AnimationChannel channel in clip.Channels)
                {
                    ModelNode node = model.Nodes[channel.Node];
                    if (channel.Path == AnimationPath.Weights)
                    {
                        if (node.Mesh is int mesh && meshes[mesh] >= 0)
                            channels.Add(channel);
                        else
                            skippedWeights = true;
                    }
                    else if (node.Rest is not null)
                    {
                        channels.Add(channel);
                    }
                    else
                    {
                        skippedMatrix = true;
                    }
                }

                if (channels.Count == 0)
                    Note(
                        GlbWriteNoteKind.LeftOutAnimation,
                        $"Clip {a} ({clip.Name ?? "unnamed"}) has no channel glTF can hold and was left out."
                    );
                else
                    written.Add((clip, channels));
            }

            if (skippedMatrix)
                Note(GlbWriteNoteKind.LeftOutAnimation, "Animation channels of nodes given as a matrix were left out.");
            if (skippedWeights)
                Note(
                    GlbWriteNoteKind.LeftOutAnimation,
                    "Animation channels of weights for nodes whose mesh was left out were left out."
                );
            if (written.Count == 0)
                return;

            json.WriteStartArray("animations");
            foreach ((ModelAnimation clip, List<AnimationChannel> channels) in written)
            {
                cancellationToken.ThrowIfCancellationRequested();
                json.WriteStartObject();
                if (clip.Name is not null)
                    json.WriteString("name", clip.Name);
                json.WriteStartArray("samplers");
                foreach (AnimationChannel channel in channels)
                {
                    // Weights are scalars, as many per key as the mesh has targets; the other paths one vector per key.
                    bool weights = channel.Path == AnimationPath.Weights;
                    int keys = channel.Times.Length;
                    json.WriteStartObject();
                    json.WriteNumber("input", TimeAccessor(channel.Times));
                    json.WriteString(
                        "interpolation",
                        channel.Interpolation switch
                        {
                            AnimationInterpolation.Step => "STEP",
                            AnimationInterpolation.CubicSpline => "CUBICSPLINE",
                            _ => "LINEAR",
                        }
                    );
                    int perKey = channel.Interpolation == AnimationInterpolation.CubicSpline ? 3 : 1;
                    json.WriteNumber(
                        "output",
                        weights
                            ? AddAccessor(new Piece<float>(channel.Values), null, Float, channel.Values.Length, "SCALAR")
                            : AddAccessor(
                                new Piece<float>(channel.Values),
                                null,
                                Float,
                                keys * perKey,
                                channel.Path == AnimationPath.Rotation ? "VEC4" : "VEC3"
                            )
                    );
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteStartArray("channels");
                for (int c = 0; c < channels.Count; c++)
                {
                    json.WriteStartObject();
                    json.WriteNumber("sampler", c);
                    json.WriteStartObject("target");
                    json.WriteNumber("node", channels[c].Node);
                    json.WriteString(
                        "path",
                        channels[c].Path switch
                        {
                            AnimationPath.Rotation => "rotation",
                            AnimationPath.Scale => "scale",
                            AnimationPath.Weights => "weights",
                            _ => "translation",
                        }
                    );
                    json.WriteEndObject();
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        // Clips sampled from one timeline share their key times: one accessor serves every channel over the same array.
        private int TimeAccessor(ReadOnlyMemory<float> times)
        {
            (object, int, int)? key = MemoryMarshal.TryGetArray(times, out ArraySegment<float> segment)
                ? (segment.Array!, segment.Offset, segment.Count)
                : null;
            if (key is { } k && _timeAccessors.TryGetValue(k, out int shared))
                return shared;
            ReadOnlySpan<float> span = times.Span;
            int accessor = AddAccessor(new Piece<float>(times), null, Float, span.Length, "SCALAR", [span[0]], [span[^1]]);
            if (key is { } added)
                _timeAccessors[added] = accessor;
            return accessor;
        }

        private int AddView(IPiece piece, int? target)
        {
            long offset = Align(_binaryLength);
            _pieces.Add(piece);
            _binaryLength = offset + piece.Length;
            _views.Add((offset, piece.Length, target));
            return _views.Count - 1;
        }

        private int AddAccessor(
            IPiece piece,
            int? target,
            int componentType,
            int count,
            string type,
            float[]? min = null,
            float[]? max = null
        )
        {
            if (min is not null)
            {
                foreach (float value in min.Concat(max!))
                    Finite(value, "an accessor bound");
            }

            _accessors.Add(new Accessor(AddView(piece, target), componentType, count, type, min, max));
            return _accessors.Count - 1;
        }

        private void WriteAccessors(Utf8JsonWriter json)
        {
            if (_accessors.Count == 0)
                return;
            json.WriteStartArray("accessors");
            foreach (Accessor accessor in _accessors)
            {
                json.WriteStartObject();
                json.WriteNumber("bufferView", accessor.View);
                json.WriteNumber("componentType", accessor.ComponentType);
                json.WriteNumber("count", accessor.Count);
                json.WriteString("type", accessor.Type);
                if (accessor.Min is not null)
                {
                    WriteFloats(json, "min", accessor.Min);
                    WriteFloats(json, "max", accessor.Max!);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        private void WriteViews(Utf8JsonWriter json)
        {
            if (_views.Count == 0)
                return;
            json.WriteStartArray("bufferViews");
            foreach ((long offset, long length, int? target) in _views)
            {
                json.WriteStartObject();
                json.WriteNumber("buffer", 0);
                json.WriteNumber("byteOffset", offset);
                json.WriteNumber("byteLength", length);
                if (target is int t)
                    json.WriteNumber("target", t);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("buffers");
            json.WriteStartObject();
            json.WriteNumber("byteLength", Align(_binaryLength));
            json.WriteEndObject();
            json.WriteEndArray();
        }

        private static void WriteIndices(Utf8JsonWriter json, string name, IEnumerable<int> values)
        {
            json.WriteStartArray(name);
            foreach (int value in values)
                json.WriteNumberValue(value);
            json.WriteEndArray();
        }

        // A float widened to double is written in the shortest form that parses back to that double, which the reader
        // narrows to the same float: every value round-trips bit for bit.
        private static void WriteFloat(Utf8JsonWriter json, string name, float value)
        {
            Finite(value, $"'{name}'");
            json.WriteNumber(name, (double)value);
        }

        private static void WriteFloats(Utf8JsonWriter json, string name, params ReadOnlySpan<float> values)
        {
            json.WriteStartArray(name);
            foreach (float value in values)
            {
                Finite(value, $"'{name}'");
                json.WriteNumberValue((double)value);
            }

            json.WriteEndArray();
        }

        private static void Finite(float value, string what)
        {
            if (!float.IsFinite(value))
                throw new ArgumentException($"The model holds {value} in {what}, which JSON cannot hold.");
        }

        private sealed record Accessor(int View, int ComponentType, int Count, string Type, float[]? Min, float[]? Max);
    }

    // A reader's model is consistent; a hand-built one is checked so that no index is followed out of its list.
    private static void Check(Model model)
    {
        int nodes = model.Nodes.Count;
        for (int n = 0; n < nodes; n++)
        {
            ModelNode node = model.Nodes[n];
            Require(node.Parent >= -1 && node.Parent < nodes, $"node {n}'s parent {node.Parent}");
            foreach (int child in node.Children)
                Require((uint)child < (uint)nodes && model.Nodes[child].Parent == n, $"node {n}'s child {child}");
            Require(node.Mesh is not int mesh || (uint)mesh < (uint)model.Meshes.Count, $"node {n}'s mesh {node.Mesh}");
            Require(node.Skin is not int skin || (uint)skin < (uint)model.Skins.Count, $"node {n}'s skin {node.Skin}");
        }

        foreach (int root in model.SceneRoots)
            Require((uint)root < (uint)nodes, $"the scene root {root}");
        for (int m = 0; m < model.Meshes.Count; m++)
        {
            foreach (MeshPrimitive primitive in model.Meshes[m].Primitives)
            {
                int count = primitive.Positions.Length;
                string at = $"a primitive of mesh {m}";
                Require(primitive.Normals.IsEmpty || primitive.Normals.Length == count, $"{at}'s normals");
                Require(primitive.Tangents.IsEmpty || primitive.Tangents.Length == count, $"{at}'s tangents");
                Require(primitive.Colors.IsEmpty || primitive.Colors.Length == count, $"{at}'s colours");
                Require(primitive.Influences.IsEmpty || primitive.Influences.Length == count, $"{at}'s joint influences");
                foreach (ReadOnlyMemory<Vector2> set in primitive.TexCoords)
                    Require(set.Length == count, $"{at}'s texture coordinates");
                foreach (uint index in primitive.Indices.Span)
                    Require(index < (uint)count, $"{at}'s index {index}");
                Require(
                    primitive.Material is not int material || (uint)material < (uint)model.Materials.Count,
                    $"{at}'s material {primitive.Material}"
                );
                Require(primitive.Targets.Count == model.Meshes[m].TargetCount, $"{at}'s number of morph targets");
                foreach (MorphTarget target in primitive.Targets)
                {
                    Require(target.PositionDeltas.IsEmpty || target.PositionDeltas.Length == count, $"{at}'s morph positions");
                    Require(target.NormalDeltas.IsEmpty || target.NormalDeltas.Length == count, $"{at}'s morph normals");
                    Require(target.TangentDeltas.IsEmpty || target.TangentDeltas.Length == count, $"{at}'s morph tangents");
                }
            }

            int targets = model.Meshes[m].TargetCount;
            Require(model.Meshes[m].Weights.Count == 0 || model.Meshes[m].Weights.Count == targets, $"mesh {m}'s weights");
            Require(
                model.Meshes[m].TargetNames.Count == 0 || model.Meshes[m].TargetNames.Count == targets,
                $"mesh {m}'s morph target names"
            );
        }

        foreach (ModelMaterial material in model.Materials)
        {
            foreach (
                TextureSlot? slot in (TextureSlot?[])
                    [
                        material.BaseColorTexture,
                        material.MetallicRoughnessTexture,
                        material.NormalTexture,
                        material.OcclusionTexture,
                        material.EmissiveTexture,
                    ]
            )
            {
                Require(
                    slot is not { } s || (uint)s.Texture < (uint)model.Textures.Count,
                    $"material {material.Name}'s texture {slot?.Texture}"
                );
            }
        }

        foreach (ModelTexture texture in model.Textures)
            Require(
                texture.Image is not int image || (uint)image < (uint)model.Images.Count,
                $"a texture's image {texture.Image}"
            );
        foreach (ModelSkin skin in model.Skins)
        {
            Require(skin.Joints.Count > 0 && skin.Joints.All(joint => (uint)joint < (uint)nodes), $"skin {skin.Name}'s joints");
            Require(skin.InverseBindMatrices.Count == skin.Joints.Count, $"skin {skin.Name}'s inverse bind matrices");
            Require(skin.Skeleton is not int skeleton || (uint)skeleton < (uint)nodes, $"skin {skin.Name}'s skeleton");
        }

        foreach (ModelAnimation clip in model.Animations)
        {
            foreach (AnimationChannel channel in clip.Channels)
            {
                Require((uint)channel.Node < (uint)nodes, $"clip {clip.Name}'s node {channel.Node}");
                int width = channel.Path switch
                {
                    AnimationPath.Rotation => 4,
                    AnimationPath.Weights => model.Nodes[channel.Node].Mesh is int mesh ? model.Meshes[mesh].TargetCount : 0,
                    _ => 3,
                };
                int perKey = channel.Interpolation == AnimationInterpolation.CubicSpline ? 3 : 1;
                long values = (long)channel.Times.Length * width * perKey;
                Require(
                    width > 0 && channel.Times.Length > 0 && channel.Values.Length == values,
                    $"clip {clip.Name}'s keys of node {channel.Node}"
                );
            }
        }
    }

    private static void Require(bool valid, string what)
    {
        if (!valid)
            throw new ArgumentException($"The model's {what} is out of range or does not match.");
    }

    private interface IPiece
    {
        long Length { get; }

        void WriteTo(Stream output);
    }

    private sealed class Piece<T>(ReadOnlyMemory<T> data) : IPiece
        where T : unmanaged
    {
        public long Length => (long)data.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();

        public void WriteTo(Stream output) => output.Write(MemoryMarshal.AsBytes(data.Span));
    }
}
