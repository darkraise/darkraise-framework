using System.Buffers;
using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using AlphaMode = Darkraise.Models.AlphaMode;

namespace Darkraise.Win32UI.Rendering;

/// <summary>
/// A model on the GPU: the software renderer's scene in one structured vertex buffer and one index buffer, each batch's
/// constants and textures, and the blended triangles kept on the CPU too, to sort them each frame. The scene keeps the
/// software scene it was built from: a pose moves that on the CPU, morph targets first and skins after, and uploads its
/// vertices again when any moved.
/// </summary>
internal sealed unsafe class Direct3DScene : IPreparedModel
{
    private const int VertexFloats = 18;

    private readonly List<IntPtr> _owned = [];

    private readonly IPreparedModel _software;

    // The vertex buffer behind Vertices, written again by each pose.
    private IntPtr _vertexBuffer;

    // The bounds of the vertices as last posed, and the pose they were measured at.
    private ModelBounds _posedBounds = ModelBounds.Empty;
    private int _posedBoundsVersion = -1;

    private Direct3DScene(Direct3DRenderer renderer, IPreparedModel software)
    {
        Renderer = renderer;
        _software = software;
        Bounds = software.Bounds;
        TriangleCount = software.TriangleCount;
        Report = software.Report;
    }

    public Direct3DRenderer Renderer { get; }

    public ModelBounds Bounds { get; }

    public long TriangleCount { get; }

    public ModelLoadReport Report { get; }

    /// <summary>The bounds of the vertices where the last pose put them, which <see cref="Bounds"/> does not follow.</summary>
    public ModelBounds PosedBounds
    {
        get
        {
            RenderScene scene = RenderScene.Of(_software);
            int version = _gpu is null ? scene.PoseVersion : _gpuVersion;
            if (_posedBoundsVersion == version)
                return _posedBounds;
            ModelBounds bounds = ModelBounds.Empty;
            if (_gpu is { } gpu)
            {
                // The GPU holds the posed vertices: a few thousand of them, posed here too, tell the bounds closely
                // enough to fit the shadow map, with a little room.
                int step = Math.Max(1, gpu.Vertices.Length / 4000);
                for (int v = 0; v < gpu.Vertices.Length; v += step)
                    bounds = bounds.Include(gpu.Posed(v));
                if (!bounds.IsEmpty)
                {
                    Vector3 room = bounds.Size * 0.03f;
                    bounds = bounds.Include(bounds.Min - room).Include(bounds.Max + room);
                }
            }
            else
            {
                foreach (Vector3 position in scene.Positions.Span)
                    bounds = bounds.Include(position);
            }

            _posedBounds = bounds;
            _posedBoundsVersion = version;
            return bounds;
        }
    }

    public IntPtr Vertices { get; private set; }

    // The pose the GPU computes, or null when the software scene poses the vertices.
    private ScenePose? _gpu;
    private IntPtr _paletteBuffer;
    private IntPtr _weightBuffer;
    private Vector4[] _paletteRows = [];
    private Matrix4x4[] _gpuWorld = [];
    private ModelMorphWeights? _gpuMorphs;
    private int _gpuMorphVersion;
    private int _gpuVersion;
    private int[] _blendVertices = [];
    private Vector3[] _blendPosed = [];

    /// <summary>The views <c>Posed</c> reads in the vertex shaders, unbound (zero) for a scene posed on the CPU.</summary>
    public IntPtr[] PoseViews { get; } = new IntPtr[4];

    // The largest buffer every Direct3D 11 device takes.
    private const long MaxBufferBytes = 128L << 20;

    private void UploadPose(IntPtr device, RenderScene scene)
    {
        if (!Direct3DRenderer.GpuPosing || scene.GpuPose() is not { } pose || pose.Vertices.Length == 0)
            return;
        if (
            (long)pose.Deltas.Length * sizeof(float) > MaxBufferBytes
            || (long)pose.Vertices.Length * sizeof(ScenePoseVertex) > MaxBufferBytes
        )
            return;
        _gpu = pose;
        _paletteRows = new Vector4[pose.Palette.Length * 3];
        Rows(pose.Palette, _paletteRows);
        PoseViews[0] = Structured<ScenePoseVertex>(device, pose.Vertices, sizeof(ScenePoseVertex), D3D11.UsageImmutable, out _);
        PoseViews[1] = Structured<float>(
            device,
            pose.Deltas.Length > 0 ? pose.Deltas : new float[6],
            6 * sizeof(float),
            D3D11.UsageImmutable,
            out _
        );
        PoseViews[2] = Structured<Vector4>(device, _paletteRows, sizeof(Vector4), D3D11.UsageDefault, out _paletteBuffer);
        PoseViews[3] = Structured<float>(
            device,
            pose.WeightsNow.Length > 0 ? pose.WeightsNow : new float[1],
            sizeof(float),
            D3D11.UsageDefault,
            out _weightBuffer
        );
    }

    private IntPtr Structured<T>(IntPtr device, T[] data, int stride, uint usage, out IntPtr buffer)
        where T : unmanaged
    {
        uint bytes = checked((uint)(data.Length * sizeof(T)));
        fixed (T* p = data)
            buffer = Own(
                D3D11.CreateBuffer(
                    device,
                    new D3D11_BUFFER_DESC
                    {
                        ByteWidth = bytes,
                        Usage = usage,
                        BindFlags = D3D11.BindShaderResource,
                        MiscFlags = D3D11.MiscBufferStructured,
                        StructureByteStride = (uint)stride,
                    },
                    p
                )
            );
        var view = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = D3D11.FormatUnknown,
            ViewDimension = D3D11.SrvDimensionBuffer,
            NumElements = bytes / (uint)stride,
        };
        return Own(D3D11.CreateShaderResourceView(device, buffer, &view));
    }

    // Each matrix as the three rows a position (x, y, z, 1) is dotted with: System.Numerics' columns.
    private static void Rows(Matrix4x4[] palette, Vector4[] rows)
    {
        for (int i = 0; i < palette.Length; i++)
        {
            Matrix4x4 m = palette[i];
            rows[i * 3] = new Vector4(m.M11, m.M21, m.M31, m.M41);
            rows[(i * 3) + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42);
            rows[(i * 3) + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
        }
    }

    // A frame's pose for the GPU: the matrices and the targets' weights, and the blended triangles' corners, which are
    // sorted on the CPU.
    private void PoseOnGpu(ScenePose pose, ReadOnlySpan<Matrix4x4> world, ModelMorphWeights? morphs)
    {
        int morphVersion = morphs?.Version ?? 0;
        if (
            _gpuVersion > 0
            && ReferenceEquals(morphs, _gpuMorphs)
            && morphVersion == _gpuMorphVersion
            && world.SequenceEqual(_gpuWorld)
        )
            return;
        _gpuWorld = world.ToArray();
        _gpuMorphs = morphs;
        _gpuMorphVersion = morphVersion;
        _gpuVersion++;
        pose.Update(world, morphs);
        Rows(pose.Palette, _paletteRows);
        fixed (Vector4* rows = _paletteRows)
            Renderer.Update(_paletteBuffer, rows);
        if (pose.WeightsNow.Length > 0)
            fixed (float* weights = pose.WeightsNow)
                Renderer.Update(_weightBuffer, weights);
        Direct3DRenderer.CountGpuPose();
        BlendTriangle[] triangles = BlendTriangles;
        if (triangles.Length == 0)
            return;
        if (_blendPosed.Length == 0)
        {
            _blendVertices = [.. triangles.SelectMany(t => (int[])[(int)t.I0, (int)t.I1, (int)t.I2]).Distinct()];
            _blendPosed = new Vector3[pose.Vertices.Length];
        }

        Parallel.For(0, _blendVertices.Length, i => _blendPosed[_blendVertices[i]] = pose.Posed(_blendVertices[i]));
        for (int i = 0; i < triangles.Length; i++)
        {
            BlendTriangle t = triangles[i];
            triangles[i] = t with { P0 = _blendPosed[(int)t.I0], P1 = _blendPosed[(int)t.I1], P2 = _blendPosed[(int)t.I2] };
        }
    }

    public IntPtr Indices { get; private set; }

    public BatchDraw[] Batches { get; private set; } = [];

    /// <summary>The blended triangles in scene order: their corners' positions, batch and vertex indices.</summary>
    public BlendTriangle[] BlendTriangles { get; private set; } = [];

    /// <summary>The index buffer the blended triangles are written to each frame, farthest first.</summary>
    public IntPtr BlendIndices { get; private set; }

    /// <summary>Uploads <paramref name="software"/>, which the scene then owns.</summary>
    public static Direct3DScene Build(Direct3DRenderer renderer, IntPtr device, IPreparedModel software)
    {
        var scene = new Direct3DScene(renderer, software);
        try
        {
            scene.Upload(device, RenderScene.Of(software));
            return scene;
        }
        catch
        {
            scene.Dispose();
            throw;
        }
    }

    public void Pose(ReadOnlySpan<Matrix4x4> world) => Pose(world, null);

    public void Pose(ReadOnlySpan<Matrix4x4> world, ModelMorphWeights? morphs)
    {
        RenderScene scene = RenderScene.Of(_software);
        if (_gpu is { } gpu)
        {
            PoseOnGpu(gpu, world, morphs);
            return;
        }

        int version = scene.PoseVersion;
        _software.Pose(world, morphs);
        if (_vertexBuffer == IntPtr.Zero || scene.PoseVersion == version)
            return;
        int count = scene.Positions.Length;
        float[] packed = ArrayPool<float>.Shared.Rent(count * VertexFloats);
        try
        {
            Pack(scene, null, count, packed);
            fixed (float* data = packed)
                Renderer.Update(_vertexBuffer, data);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(packed);
        }

        ReadOnlySpan<Vector3> positions = scene.Positions.Span;
        BlendTriangle[] triangles = BlendTriangles;
        for (int i = 0; i < triangles.Length; i++)
        {
            BlendTriangle t = triangles[i];
            triangles[i] = t with { P0 = positions[(int)t.I0], P1 = positions[(int)t.I1], P2 = positions[(int)t.I2] };
        }
    }

    public void Dispose()
    {
        _software.Dispose();
        for (int i = 0; i < _owned.Count; i++)
        {
            IntPtr item = _owned[i];
            D3D11.Release(ref item);
        }

        _owned.Clear();
    }

    private IntPtr Own(IntPtr item)
    {
        _owned.Add(item);
        return item;
    }

    private void Upload(IntPtr device, RenderScene scene)
    {
        int vertexCount = scene.Positions.Length;
        UploadPose(device, scene);
        if (vertexCount > 0)
        {
            Vertices = Own(UploadVertices(device, scene, _gpu, vertexCount, out IntPtr buffer));
            _owned.Add(buffer);
            _vertexBuffer = buffer;
        }

        ReadOnlySpan<int> indices = scene.Indices.Span;
        if (indices.Length > 0)
            fixed (int* data = indices)
                Indices = Own(
                    D3D11.CreateBuffer(
                        device,
                        new D3D11_BUFFER_DESC
                        {
                            ByteWidth = checked((uint)(indices.Length * sizeof(int))),
                            Usage = D3D11.UsageImmutable,
                            BindFlags = D3D11.BindIndexBuffer,
                        },
                        data
                    )
                );

        var textures = new Dictionary<SoftwareTexture, IntPtr>();
        var batches = new BatchDraw[scene.Batches.Count];
        for (int i = 0; i < batches.Length; i++)
        {
            SceneBatch batch = scene.Batches[i];
            SceneMaterial material = scene.Materials[batch.Material];
            var views = new IntPtr[5];
            uint used = 0;
            var modes = new Direct3DShaders.SamplerArray();
            TextureBinding?[] bindings =
            [
                material.BaseColor,
                material.MetallicRoughness,
                material.Normal,
                material.Occlusion,
                material.Emissive,
            ];
            for (int b = 0; b < bindings.Length; b++)
            {
                if (bindings[b] is not { } binding)
                    continue;
                used |= 1u << b;
                if (!textures.TryGetValue(binding.Texture, out IntPtr view))
                    textures[binding.Texture] = view = Own(UploadTexture(device, binding.Texture));
                views[b] = view;
                modes[b] = new Direct3DShaders.SamplerModes(
                    (uint)binding.Sampler.MagFilter,
                    (uint)binding.Sampler.MinFilter,
                    (uint)binding.Sampler.WrapS,
                    (uint)binding.Sampler.WrapT
                );
            }

            var constants = new Direct3DShaders.BatchConstants
            {
                BaseColorFactor = material.BaseColorFactor,
                EmissiveFactor = new Vector4(material.EmissiveFactor, 0),
                Metallic = material.MetallicFactor,
                Roughness = material.RoughnessFactor,
                NormalScale = material.NormalScale,
                OcclusionStrength = material.OcclusionStrength,
                AlphaCutoff = material.AlphaCutoff,
                AlphaMode = (uint)material.AlphaMode,
                HasNormals = batch.HasNormals ? 1u : 0,
                HasTangents = batch.HasTangents ? 1u : 0,
                Textures = used,
                BaseTexCoord = (uint)(material.BaseColor?.TexCoord ?? 0),
                MetallicRoughnessTexCoord = (uint)(material.MetallicRoughness?.TexCoord ?? 0),
                NormalTexCoord = (uint)(material.Normal?.TexCoord ?? 0),
                OcclusionTexCoord = (uint)(material.Occlusion?.TexCoord ?? 0),
                EmissiveTexCoord = (uint)(material.Emissive?.TexCoord ?? 0),
                Samplers = modes,
            };
            IntPtr constantBuffer = Own(
                D3D11.CreateBuffer(
                    device,
                    new D3D11_BUFFER_DESC
                    {
                        ByteWidth = (uint)sizeof(Direct3DShaders.BatchConstants),
                        Usage = D3D11.UsageImmutable,
                        BindFlags = D3D11.BindConstantBuffer,
                    },
                    &constants
                )
            );
            batches[i] = new BatchDraw(
                (uint)batch.FirstTriangle * 3,
                (uint)batch.TriangleCount * 3,
                constantBuffer,
                views,
                material.DoubleSided,
                material.AlphaMode
            );
        }

        Batches = batches;
        CollectBlendTriangles(device, scene);
    }

    private static void Pack(RenderScene scene, ScenePose? pose, int count, float[] packed)
    {
        // A scene the GPU poses is uploaded as it is before any pose.
        ReadOnlySpan<Vector3> positions = pose is null ? scene.Positions.Span : pose.Positions;
        ReadOnlySpan<Vector3> normals = pose is null ? scene.Normals.Span : pose.Normals;
        ReadOnlySpan<Vector4> tangents = pose is null ? scene.Tangents.Span : pose.Tangents;
        ReadOnlySpan<Vector2> uv0 = scene.TexCoords0.Span;
        ReadOnlySpan<Vector2> uv1 = scene.TexCoords1.Span;
        ReadOnlySpan<Vector4> colors = scene.Colors.Span;
        for (int i = 0; i < count; i++)
        {
            Span<float> v = packed.AsSpan(i * VertexFloats, VertexFloats);
            positions[i].CopyTo(v[0..3]);
            normals[i].CopyTo(v[3..6]);
            tangents[i].CopyTo(v[6..10]);
            uv0[i].CopyTo(v[10..12]);
            uv1[i].CopyTo(v[12..14]);
            colors[i].CopyTo(v[14..18]);
        }
    }

    private static IntPtr UploadVertices(IntPtr device, RenderScene scene, ScenePose? pose, int count, out IntPtr buffer)
    {
        float[] packed = ArrayPool<float>.Shared.Rent(count * VertexFloats);
        try
        {
            Pack(scene, pose, count, packed);
            fixed (float* data = packed)
                buffer = D3D11.CreateBuffer(
                    device,
                    new D3D11_BUFFER_DESC
                    {
                        ByteWidth = checked((uint)(count * VertexFloats * sizeof(float))),
                        Usage = D3D11.UsageDefault,
                        BindFlags = D3D11.BindShaderResource,
                        MiscFlags = D3D11.MiscBufferStructured,
                        StructureByteStride = VertexFloats * sizeof(float),
                    },
                    data
                );
        }
        finally
        {
            ArrayPool<float>.Shared.Return(packed);
        }

        var view = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = D3D11.FormatUnknown,
            ViewDimension = D3D11.SrvDimensionBuffer,
            NumElements = (uint)count,
        };
        return D3D11.CreateShaderResourceView(device, buffer, &view);
    }

    private IntPtr UploadTexture(IntPtr device, SoftwareTexture texture)
    {
        int levels = texture.LevelCount;
        var data = new D3D11_SUBRESOURCE_DATA[levels];
        var pins = new MemoryHandle[levels];
        try
        {
            for (int i = 0; i < levels; i++)
            {
                TextureLevel level = texture.GetLevel(i);
                pins[i] = level.Texels.Pin();
                data[i] = new D3D11_SUBRESOURCE_DATA { SysMem = pins[i].Pointer, SysMemPitch = (uint)(level.Width * 4) };
            }

            TextureLevel top = texture.GetLevel(0);
            IntPtr resource;
            fixed (D3D11_SUBRESOURCE_DATA* initial = data)
                resource = D3D11.CreateTexture2D(
                    device,
                    new D3D11_TEXTURE2D_DESC
                    {
                        Width = (uint)top.Width,
                        Height = (uint)top.Height,
                        MipLevels = (uint)levels,
                        ArraySize = 1,
                        Format = texture.IsSrgb ? D3D11.FormatR8G8B8A8UnormSrgb : D3D11.FormatR8G8B8A8Unorm,
                        SampleCount = 1,
                        Usage = D3D11.UsageImmutable,
                        BindFlags = D3D11.BindShaderResource,
                    },
                    initial
                );
            Own(resource);
            return D3D11.CreateShaderResourceView(device, resource, null);
        }
        finally
        {
            foreach (MemoryHandle pin in pins)
                pin.Dispose();
        }
    }

    private void CollectBlendTriangles(IntPtr device, RenderScene scene)
    {
        ReadOnlySpan<Vector3> positions = scene.Positions.Span;
        ReadOnlySpan<int> indices = scene.Indices.Span;
        var triangles = new List<BlendTriangle>();
        for (int b = 0; b < Batches.Length; b++)
        {
            if (Batches[b].AlphaMode != AlphaMode.Blend)
                continue;
            SceneBatch batch = scene.Batches[b];
            for (int t = batch.FirstTriangle; t < batch.FirstTriangle + batch.TriangleCount; t++)
            {
                int i0 = indices[t * 3];
                int i1 = indices[(t * 3) + 1];
                int i2 = indices[(t * 3) + 2];
                triangles.Add(new BlendTriangle(positions[i0], positions[i1], positions[i2], b, (uint)i0, (uint)i1, (uint)i2));
            }
        }

        BlendTriangles = [.. triangles];
        if (triangles.Count > 0)
            BlendIndices = Own(
                D3D11.CreateBuffer(
                    device,
                    new D3D11_BUFFER_DESC
                    {
                        ByteWidth = checked((uint)(triangles.Count * 3 * sizeof(uint))),
                        Usage = D3D11.UsageDefault,
                        BindFlags = D3D11.BindIndexBuffer,
                    },
                    null
                )
            );
    }

    /// <summary>One batch's draw: its index range, constants, five texture views, culling and alpha mode.</summary>
    internal sealed record BatchDraw(
        uint FirstIndex,
        uint IndexCount,
        IntPtr Constants,
        IntPtr[] Views,
        bool DoubleSided,
        AlphaMode AlphaMode
    );

    internal readonly record struct BlendTriangle(Vector3 P0, Vector3 P1, Vector3 P2, int Batch, uint I0, uint I1, uint I2);
}
