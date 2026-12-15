using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Core;
using AlphaMode = Darkraise.Models.AlphaMode;

namespace Darkraise.Win32UI.Rendering;

/// <summary>The device a <see cref="Direct3DRenderer"/> draws with.</summary>
internal enum Direct3DDriver
{
    /// <summary>The GPU.</summary>
    Hardware = 1,

    /// <summary>Windows' software rasteriser: no GPU needed, the same output on every machine; for tests.</summary>
    Warp = 5,
}

/// <summary>
/// Draws models with Direct3D 11 into an offscreen target read back into the caller's buffer, as the software renderer
/// draws them. Create it with <see cref="TryCreate()"/>; dispose it after the models it prepared. Frames are drawn one at
/// a time; preparing may run alongside.
/// </summary>
public sealed unsafe class Direct3DRenderer : IModelRenderer, IDisposable
{
    private const uint SdkVersion = 7;
    private const int FeatureLevel11 = 0xB000;

    private readonly Lock _gate = new();
    private readonly SoftwareRenderer _preparation = new();
    private readonly List<IntPtr> _owned = [];
    private IntPtr _device;
    private IntPtr _context;
    private IntPtr _sceneVertex;
    private IntPtr _sceneGeometry;
    private IntPtr _opaque;
    private IntPtr _blend;
    private IntPtr _fullScreen;
    private IntPtr _grid;
    private IntPtr _resolve;
    private IntPtr _shadowVertex;
    private IntPtr _shadowPixel;
    private IntPtr _shadowColorView;
    private IntPtr _shadowDepthView;
    private IntPtr _shadowResourceView;
    private IntPtr _cullBack;
    private IntPtr _cullNone;
    private IntPtr _depthWrite;
    private IntPtr _depthTest;
    private IntPtr _premultiplied;
    private IntPtr _frameConstants;
    // The targets of the frame sizes drawn lately, the last one first. Two views side by side, or one that is drawn finer
    // at rest than in motion, ask for another size at every frame, and each set is tens of megabytes of video memory.
    private readonly List<FrameTargets> _targets = [];

    private const int MaxTargets = 3;

    private Direct3DRenderer(IntPtr device, IntPtr context)
    {
        _device = device;
        _context = context;
    }

    /// <summary>
    /// The folder the compiled shaders are kept in between runs, or null (the default) to compile them in every
    /// process, which takes many seconds. Set it before the first renderer is created; the folder is created when
    /// needed, and a file that cannot be read or written is ignored.
    /// </summary>
    public static string? ShaderCacheDirectory
    {
        get => Direct3DShaders.CacheDirectory;
        set => Direct3DShaders.CacheDirectory = value;
    }

    /// <summary>A renderer on the GPU, or null when no Direct3D 11 device or shader compiler is available.</summary>
    public static Direct3DRenderer? TryCreate() => TryCreate(Direct3DDriver.Hardware);

    internal static Direct3DRenderer? TryCreate(Direct3DDriver driver)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        int result;
        IntPtr device;
        IntPtr context;
        int level;
        try
        {
            result = NativeMethods.D3D11CreateDevice(
                IntPtr.Zero,
                (int)driver,
                IntPtr.Zero,
                0,
                IntPtr.Zero,
                0,
                SdkVersion,
                out device,
                out level,
                out context
            );
        }
        catch (DllNotFoundException)
        {
            return null;
        }

        if (result < 0)
            return null;
        var renderer = new Direct3DRenderer(device, context);
        if (level < FeatureLevel11 || Direct3DShaders.Get() is not { } shaders)
        {
            renderer.Dispose();
            return null;
        }

        try
        {
            renderer.CreatePipeline(shaders);
        }
        catch
        {
            renderer.Dispose();
            throw;
        }

        return renderer;
    }

    /// <inheritdoc/>
    /// <exception cref="ModelLimitExceededException">The scene draws more than the software renderer's triangle limit.</exception>
    public IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
        IPreparedModel software = _preparation.Prepare(model, cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            software.Dispose();
            throw;
        }

        return Direct3DScene.Build(this, _device, software);
    }

    /// <inheritdoc/>
    public void Render(
        IPreparedModel model,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
        if (model is not Direct3DScene scene || scene.Renderer != this)
            throw new ArgumentException("The model was not prepared by this renderer.", nameof(model));
        if (target.Format != PixelFormat.Bgra8)
            throw new ArgumentException("The target must be Bgra8.", nameof(target));
        if (options.Supersampling is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(options), options.Supersampling, "Supersampling must be 1 or 2.");
        cancellationToken.ThrowIfCancellationRequested();
        if (target.Width == 0 || target.Height == 0)
            return;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
            try
            {
                Draw(scene, camera, target, options, cancellationToken);
            }
            finally
            {
                D3D11.ClearState(_context);
            }
        }
    }

    /// <summary>
    /// Whether models prepared from now on are skinned and morphed by the GPU (the default); false poses their vertices
    /// on the CPU, as the software renderer does: for comparing the two.
    /// </summary>
    public static bool GpuPosing { get; set; } = true;

    /// <summary>How many poses the GPU computed so far, over every model: proof that the fast path is the one in use.</summary>
    public static long GpuPoses => Interlocked.Read(ref s_gpuPoses);

    private static long s_gpuPoses;

    internal static void CountGpuPose() => Interlocked.Increment(ref s_gpuPoses);

    /// <summary>Replaces the whole content of a default-usage resource, between frames.</summary>
    internal void Update(IntPtr resource, void* data)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
            D3D11.UpdateSubresource(_context, resource, data);
        }
    }

    /// <summary>Releases the device and everything made on it but the prepared models, which their owners dispose.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            foreach (FrameTargets targets in _targets)
                targets.Dispose();
            _targets.Clear();
            for (int i = 0; i < _owned.Count; i++)
            {
                IntPtr item = _owned[i];
                D3D11.Release(ref item);
            }

            _owned.Clear();
            D3D11.Release(ref _context);
            D3D11.Release(ref _device);
        }
    }

    private IntPtr Own(IntPtr item)
    {
        _owned.Add(item);
        return item;
    }

    private void CreatePipeline(Direct3DShaders.Compiled shaders)
    {
        _sceneVertex = Own(D3D11.CreateShader(_device, D3D11.VertexShaderSlot, shaders.SceneVertex));
        _sceneGeometry = Own(D3D11.CreateShader(_device, D3D11.GeometryShaderSlot, shaders.SceneGeometry));
        _opaque = Own(D3D11.CreateShader(_device, D3D11.PixelShaderSlot, shaders.Opaque));
        _blend = Own(D3D11.CreateShader(_device, D3D11.PixelShaderSlot, shaders.Blend));
        _fullScreen = Own(D3D11.CreateShader(_device, D3D11.VertexShaderSlot, shaders.FullScreen));
        _grid = Own(D3D11.CreateShader(_device, D3D11.PixelShaderSlot, shaders.Grid));
        _resolve = Own(D3D11.CreateShader(_device, D3D11.PixelShaderSlot, shaders.Resolve));
        _shadowVertex = Own(D3D11.CreateShader(_device, D3D11.VertexShaderSlot, shaders.ShadowVertex));
        _shadowPixel = Own(D3D11.CreateShader(_device, D3D11.PixelShaderSlot, shaders.ShadowPixel));

        // The scene's front faces are counter-clockwise, as the software renderer's.
        var rasterizer = new D3D11_RASTERIZER_DESC
        {
            FillMode = 3,
            CullMode = 3,
            FrontCounterClockwise = 1,
            DepthClipEnable = 1,
        };
        _cullBack = Own(D3D11.CreateRasterizerState(_device, rasterizer));
        _cullNone = Own(D3D11.CreateRasterizerState(_device, rasterizer with { CullMode = 1 }));

        var keep = new D3D11_DEPTH_STENCILOP_DESC
        {
            StencilFailOp = 1,
            StencilDepthFailOp = 1,
            StencilPassOp = 1,
            StencilFunc = 8,
        };
        var depth = new D3D11_DEPTH_STENCIL_DESC
        {
            DepthEnable = 1,
            DepthWriteMask = 1,
            DepthFunc = 2,
            StencilReadMask = 0xFF,
            StencilWriteMask = 0xFF,
            FrontFace = keep,
            BackFace = keep,
        };
        _depthWrite = Own(D3D11.CreateDepthStencilState(_device, depth));
        _depthTest = Own(D3D11.CreateDepthStencilState(_device, depth with { DepthWriteMask = 0 }));

        _premultiplied = Own(
            D3D11.CreateBlendState(
                _device,
                new D3D11_BLEND_DESC
                {
                    RenderTarget0 = new D3D11_RENDER_TARGET_BLEND_DESC
                    {
                        BlendEnable = 1,
                        SrcBlend = 2,
                        DestBlend = 6,
                        BlendOp = 1,
                        SrcBlendAlpha = 2,
                        DestBlendAlpha = 6,
                        BlendOpAlpha = 1,
                        RenderTargetWriteMask = 0xF,
                    },
                }
            )
        );

        _frameConstants = Own(
            D3D11.CreateBuffer(
                _device,
                new D3D11_BUFFER_DESC
                {
                    ByteWidth = (uint)sizeof(Direct3DShaders.FrameConstants),
                    Usage = D3D11.UsageDefault,
                    BindFlags = D3D11.BindConstantBuffer,
                },
                null
            )
        );
    }

    // The GPU's clock at a frame's start and end, and whether it ran evenly between them.
    private IntPtr _clock;
    private IntPtr _frameStart;
    private IntPtr _frameEnd;

    /// <summary>
    /// How long the GPU worked on the last frame drawn, in ms, from its own clock: what a frame costs it, whatever paces
    /// the frames. Null before the first frame, and when the clock was not steady.
    /// </summary>
    public double? LastGpuMs { get; private set; }

    private void BeginTiming()
    {
        if (_clock == IntPtr.Zero)
        {
            _clock = Own(D3D11.CreateQuery(_device, D3D11.QueryTimestampDisjoint));
            _frameStart = Own(D3D11.CreateQuery(_device, D3D11.QueryTimestamp));
            _frameEnd = Own(D3D11.CreateQuery(_device, D3D11.QueryTimestamp));
        }

        D3D11.Begin(_context, _clock);
        D3D11.End(_context, _frameStart);
    }

    // Read once the frame's pixels are: the GPU is past both marks, so this does not wait for it.
    private void ReadTiming()
    {
        ulong* clock = stackalloc ulong[2];
        ulong start = 0, end = 0;
        LastGpuMs = null;
        for (int tries = 0; tries < 1000; tries++)
        {
            if (
                D3D11.GetData(_context, _clock, clock, 16)
                && D3D11.GetData(_context, _frameStart, &start, 8)
                && D3D11.GetData(_context, _frameEnd, &end, 8)
            )
            {
                if ((uint)clock[1] == 0 && clock[0] > 0 && end >= start)
                    LastGpuMs = (end - start) * 1000.0 / clock[0];
                return;
            }

            Thread.SpinWait(50);
        }
    }

    private void Draw(
        Direct3DScene scene,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken
    )
    {
        BeginTiming();
        bool timed = false;
        try
        {
            DrawFrame(scene, camera, target, options, cancellationToken, ref timed);
        }
        finally
        {
            // A cancelled frame still closes its queries, so the next one can begin them.
            if (!timed)
                EndTiming();
        }

        ReadTiming();
    }

    private void EndTiming()
    {
        D3D11.End(_context, _frameEnd);
        D3D11.End(_context, _clock);
    }

    private FrameTargets TargetsOf(int width, int height, int samples)
    {
        int at = _targets.FindIndex(t => t.Width == width && t.Height == height && t.Samples == samples);
        if (at == 0)
            return _targets[0];
        FrameTargets targets;
        if (at > 0)
        {
            targets = _targets[at];
            _targets.RemoveAt(at);
        }
        else
        {
            if (_targets.Count == MaxTargets)
            {
                _targets[^1].Dispose();
                _targets.RemoveAt(MaxTargets - 1);
                // Released resources are freed only once the device takes its commands.
                D3D11.Flush(_context);
            }

            targets = FrameTargets.Create(_device, width, height, samples);
        }

        _targets.Insert(0, targets);
        return targets;
    }

    private void DrawFrame(
        Direct3DScene scene,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken,
        ref bool timed
    )
    {
        int samples = options.Supersampling;
        int frameWidth = target.Width * samples;
        int frameHeight = target.Height * samples;
        FrameTargets targets = TargetsOf(target.Width, target.Height, samples);

        Matrix4x4 viewProjection = camera.View * camera.Projection((float)frameWidth / frameHeight);
        Direct3DShaders.FrameConstants frame = FrameConstantsFor(
            scene,
            camera,
            options,
            viewProjection,
            frameWidth,
            frameHeight
        );
        D3D11.UpdateSubresource(_context, _frameConstants, &frame);
        D3D11.IASetPrimitiveTopology(_context, D3D11.TopologyTriangleList);
        D3D11.VSSetConstantBuffers(_context, 0, [_frameConstants]);
        bool shadows = frame.ShadowKernel.Z > 0;
        if (shadows)
            DrawShadowMap(scene);

        D3D11.ClearRenderTargetView(_context, targets.ColorView, frame.Background);
        D3D11.ClearDepthStencilView(_context, targets.DepthView);
        D3D11.OMSetRenderTargets(_context, targets.ColorView, targets.DepthView);
        D3D11.RSSetViewport(_context, frameWidth, frameHeight);
        if (shadows)
            D3D11.PSSetShaderResources(_context, 7, [_shadowResourceView]);

        if (scene.Vertices != IntPtr.Zero && scene.Indices != IntPtr.Zero)
        {
            UseScenePipeline(scene, scene.Indices, _opaque);
            D3D11.OMSetDepthStencilState(_context, _depthWrite);
            foreach (Direct3DScene.BatchDraw batch in scene.Batches)
            {
                if (batch.AlphaMode == AlphaMode.Blend || batch.IndexCount == 0)
                    continue;
                DrawBatch(batch, batch.FirstIndex, batch.IndexCount);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (frame.HasGrid != 0)
        {
            D3D11.VSSetShader(_context, _fullScreen);
            D3D11.GSSetShader(_context, IntPtr.Zero);
            D3D11.PSSetShader(_context, _grid);
            D3D11.PSSetConstantBuffers(_context, 0, [_frameConstants]);
            D3D11.RSSetState(_context, _cullNone);
            D3D11.OMSetDepthStencilState(_context, _depthTest);
            D3D11.OMSetBlendState(_context, _premultiplied);
            D3D11.Draw(_context, 3);
        }

        if (scene.BlendTriangles.Length > 0)
            DrawBlended(scene, viewProjection);

        cancellationToken.ThrowIfCancellationRequested();
        D3D11.OMSetRenderTargets(_context, targets.ResolveView, IntPtr.Zero);
        D3D11.RSSetViewport(_context, target.Width, target.Height);
        D3D11.VSSetShader(_context, _fullScreen);
        D3D11.GSSetShader(_context, IntPtr.Zero);
        D3D11.PSSetShader(_context, _resolve);
        D3D11.PSSetConstantBuffers(_context, 0, [_frameConstants]);
        D3D11.PSSetShaderResources(_context, 6, [targets.ColorResourceView]);
        D3D11.RSSetState(_context, _cullNone);
        D3D11.OMSetBlendState(_context, IntPtr.Zero);
        D3D11.OMSetDepthStencilState(_context, IntPtr.Zero);
        D3D11.Draw(_context, 3);

        D3D11.CopyResource(_context, targets.Staging, targets.Resolve);
        EndTiming();
        timed = true;
        D3D11_MAPPED_SUBRESOURCE mapped = D3D11.Map(_context, targets.Staging, D3D11.MapRead);
        try
        {
            int rowBytes = target.Width * 4;
            for (int y = 0; y < target.Height; y++)
                new ReadOnlySpan<byte>((byte*)mapped.Data + ((long)y * mapped.RowPitch), rowBytes).CopyTo(target.GetRow(0, y));
        }
        finally
        {
            D3D11.Unmap(_context, targets.Staging);
        }
    }

    // The key light's view of what casts shadows: the opaque and masked batches' depth along the light, nearest kept.
    private void DrawShadowMap(Direct3DScene scene)
    {
        if (_shadowColorView == IntPtr.Zero)
        {
            var map = new D3D11_TEXTURE2D_DESC
            {
                Width = Direct3DShaders.ShadowMapSize,
                Height = Direct3DShaders.ShadowMapSize,
                MipLevels = 1,
                ArraySize = 1,
                Format = D3D11.FormatR32Float,
                SampleCount = 1,
                Usage = D3D11.UsageDefault,
                BindFlags = D3D11.BindRenderTarget | D3D11.BindShaderResource,
            };
            IntPtr color = Own(D3D11.CreateTexture2D(_device, map, null));
            IntPtr colorView = Own(D3D11.CreateRenderTargetView(_device, color));
            _shadowResourceView = Own(D3D11.CreateShaderResourceView(_device, color, null));
            IntPtr depth = Own(
                D3D11.CreateTexture2D(
                    _device,
                    map with
                    {
                        Format = D3D11.FormatD32Float,
                        BindFlags = D3D11.BindDepthStencil,
                    },
                    null
                )
            );
            _shadowDepthView = Own(D3D11.CreateDepthStencilView(_device, depth));
            _shadowColorView = colorView;
        }

        // Where nothing casts the map holds a depth no surface is behind.
        D3D11.ClearRenderTargetView(_context, _shadowColorView, new Vector4(float.MaxValue));
        D3D11.ClearDepthStencilView(_context, _shadowDepthView);
        D3D11.OMSetRenderTargets(_context, _shadowColorView, _shadowDepthView);
        D3D11.RSSetViewport(_context, Direct3DShaders.ShadowMapSize, Direct3DShaders.ShadowMapSize);
        D3D11.IASetIndexBuffer(_context, scene.Indices);
        D3D11.VSSetShader(_context, _shadowVertex);
        D3D11.VSSetShaderResources(_context, 0, [scene.Vertices]);
        D3D11.VSSetShaderResources(_context, 20, scene.PoseViews);
        D3D11.GSSetShader(_context, IntPtr.Zero);
        D3D11.PSSetShader(_context, _shadowPixel);
        D3D11.RSSetState(_context, _cullNone);
        D3D11.OMSetBlendState(_context, IntPtr.Zero);
        D3D11.OMSetDepthStencilState(_context, _depthWrite);
        foreach (Direct3DScene.BatchDraw batch in scene.Batches)
        {
            if (batch.AlphaMode == AlphaMode.Blend || batch.IndexCount == 0)
                continue;
            D3D11.PSSetConstantBuffers(_context, 0, [_frameConstants, batch.Constants]);
            D3D11.PSSetShaderResources(_context, 1, batch.Views.AsSpan(0, 1));
            D3D11.DrawIndexed(_context, batch.IndexCount, batch.FirstIndex);
        }
    }

    // The key light's orthographic view of the posed model, as tight as its bounds allow, and the filter and biases in
    // that view's texels; nothing is set when the frame draws no shadows.
    private static void SetShadow(
        ref Direct3DShaders.FrameConstants frame,
        Direct3DScene scene,
        RenderOptions options,
        Vector3 toKey
    )
    {
        RenderLighting lighting = options.Lighting;
        float strength = Math.Clamp(lighting.ShadowStrength, 0, 1);
        ModelBounds bounds = scene.PosedBounds;
        if (
            !lighting.Shadows
            || !(strength > 0)
            || options.Mode is not (RenderMode.Shaded or RenderMode.ShadedWireframe)
            || bounds.IsEmpty
            || scene.Vertices == IntPtr.Zero
            || scene.Indices == IntPtr.Zero
        )
            return;

        Vector3 along = -toKey;
        Vector3 right = Vector3.Normalize(Vector3.Cross(MathF.Abs(along.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY, along));
        Vector3 up = Vector3.Cross(along, right);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (Vector3 corner in bounds.Corners())
        {
            var seen = new Vector3(Vector3.Dot(corner, right), Vector3.Dot(corner, up), Vector3.Dot(corner, along));
            min = Vector3.Min(min, seen);
            max = Vector3.Max(max, seen);
        }

        float size = MathF.Max(bounds.Size.Length(), 1e-6f);
        float softness = lighting.ShadowSoftness > 0 && float.IsFinite(lighting.ShadowSoftness) ? lighting.ShadowSoftness : 0;
        float radius = softness * 0.005f * size;
        const float Texels = Direct3DShaders.ShadowMapSize;

        // The map covers the model and, around it, the filter's reach and two texels.
        float halfX = MathF.Max((max.X - min.X) / 2, size * 1e-3f);
        float halfY = MathF.Max((max.Y - min.Y) / 2, size * 1e-3f);
        halfX = (halfX + radius) / (1 - (4 / Texels));
        halfY = (halfY + radius) / (1 - (4 / Texels));
        float near = min.Z - (size * 0.01f);
        float depth = max.Z + (size * 0.01f) - near;
        if (!float.IsFinite(halfX + halfY + depth) || !(depth > 0))
            return;

        float centerX = (min.X + max.X) / 2;
        float centerY = (min.Y + max.Y) / 2;
        frame.ShadowMatrix = new Matrix4x4(
            right.X / halfX,
            up.X / halfY,
            along.X / depth,
            0,
            right.Y / halfX,
            up.Y / halfY,
            along.Y / depth,
            0,
            right.Z / halfX,
            up.Z / halfY,
            along.Z / depth,
            0,
            -centerX / halfX,
            -centerY / halfY,
            -near / depth,
            1
        );
        float texelX = 2 * halfX / Texels;
        float texelY = 2 * halfY / Texels;
        float texel = MathF.Max(texelX, texelY);
        frame.ShadowKernel = new Vector4(
            MathF.Min(radius / texelX, MaxShadowRadius),
            MathF.Min(radius / texelY, MaxShadowRadius),
            strength,
            0
        );
        frame.ShadowBias = new Vector4(texel, texel / depth, 0, 0);
    }

    // The filter's radius is bounded, in texels, so its sixteen comparisons stay close enough to hide their steps.
    private const float MaxShadowRadius = 24;

    private void UseScenePipeline(Direct3DScene scene, IntPtr indices, IntPtr pixelShader)
    {
        D3D11.IASetIndexBuffer(_context, indices);
        D3D11.VSSetShader(_context, _sceneVertex);
        D3D11.VSSetShaderResources(_context, 0, [scene.Vertices]);
        D3D11.VSSetShaderResources(_context, 20, scene.PoseViews);
        D3D11.GSSetShader(_context, _sceneGeometry);
        D3D11.PSSetShader(_context, pixelShader);
    }

    private void DrawBatch(Direct3DScene.BatchDraw batch, uint firstIndex, uint indexCount)
    {
        D3D11.PSSetConstantBuffers(_context, 0, [_frameConstants, batch.Constants]);
        D3D11.PSSetShaderResources(_context, 1, batch.Views);
        D3D11.RSSetState(_context, batch.DoubleSided ? _cullNone : _cullBack);
        D3D11.DrawIndexed(_context, indexCount, firstIndex);
    }

    // Blended triangles farthest first by their corners' mean depth, scene order among equals, as the software renderer
    // sorts them; consecutive triangles of one batch share a draw.
    private void DrawBlended(Direct3DScene scene, Matrix4x4 viewProjection)
    {
        Direct3DScene.BlendTriangle[] triangles = scene.BlendTriangles;
        var order = new (float Depth, int Index)[triangles.Length];
        for (int i = 0; i < triangles.Length; i++)
        {
            Direct3DScene.BlendTriangle t = triangles[i];
            order[i] = ((Depth(t.P0) + Depth(t.P1) + Depth(t.P2)) / 3, i);
        }

        Array.Sort(order, (a, b) => a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth) : a.Index.CompareTo(b.Index));
        var indices = new uint[triangles.Length * 3];
        for (int i = 0; i < order.Length; i++)
        {
            Direct3DScene.BlendTriangle t = triangles[order[i].Index];
            indices[i * 3] = t.I0;
            indices[(i * 3) + 1] = t.I1;
            indices[(i * 3) + 2] = t.I2;
        }

        fixed (uint* data = indices)
            D3D11.UpdateSubresource(_context, scene.BlendIndices, data);
        UseScenePipeline(scene, scene.BlendIndices, _blend);
        D3D11.OMSetDepthStencilState(_context, _depthTest);
        D3D11.OMSetBlendState(_context, _premultiplied);
        int run = 0;
        for (int i = 1; i <= order.Length; i++)
        {
            int batch = triangles[order[run].Index].Batch;
            if (i < order.Length && triangles[order[i].Index].Batch == batch)
                continue;
            DrawBatch(scene.Batches[batch], (uint)run * 3, (uint)(i - run) * 3);
            run = i;
        }

        float Depth(Vector3 position)
        {
            Vector4 clip = Vector4.Transform(new Vector4(position, 1), viewProjection);
            return clip.Z / clip.W;
        }
    }

    private static Direct3DShaders.FrameConstants FrameConstantsFor(
        Direct3DScene scene,
        ModelCamera camera,
        RenderOptions options,
        Matrix4x4 viewProjection,
        int frameWidth,
        int frameHeight
    )
    {
        LightRig rig = options.Lighting.ToRig(camera);
        var frame = new Direct3DShaders.FrameConstants
        {
            ViewProjection = viewProjection,
            Eye = new Vector4(camera.Position, 1),
            Sky = new Vector4(rig.Sky, 0),
            Ground = new Vector4(rig.Ground, 0),
            Up = new Vector4(rig.Up, 0),
            Background = Premultiplied(options.Background),
            Wire = Premultiplied(options.WireColor),
            FrameSize = new Vector2(frameWidth, frameHeight),
            Samples = options.Supersampling,
            Mode = (uint)options.Mode,
            LightCount = (uint)Math.Min(rig.Lights.Count, Direct3DShaders.MaxLights),
            BackgroundStraight =
                new Vector4(options.Background.R, options.Background.G, options.Background.B, options.Background.A) / 255,
        };
        for (int i = 0; i < frame.LightCount; i++)
        {
            frame.LightToward[i] = new Vector4(rig.Lights[i].ToLight, 0);
            frame.LightRadiance[i] = new Vector4(rig.Lights[i].Radiance, 0);
        }

        if (frame.LightCount > 0)
            SetShadow(ref frame, scene, options, rig.Lights[0].ToLight);

        if (
            options.Grid is { CellSize: > 0 and < float.PositiveInfinity, Radius: > 0 } grid
            && Matrix4x4.Invert(viewProjection, out Matrix4x4 inverse)
        )
        {
            frame.HasGrid = 1;
            frame.InverseViewProjection = inverse;
            frame.GridLine = Premultiplied(grid.LineColor);
            frame.GridXAxis = Premultiplied(grid.XAxisColor);
            frame.GridZAxis = Premultiplied(grid.ZAxisColor);
            frame.GridPlane = new Vector4(grid.Height, 1 / grid.CellSize, grid.Radius, 0);
            frame.GridCenter = new Vector4(grid.Center.X, grid.Center.Z, 0, 0);
        }

        return frame;
    }

    private static Vector4 Premultiplied(RenderColor color)
    {
        float alpha = color.A / 255f;
        return new Vector4(Decode(color.R) * alpha, Decode(color.G) * alpha, Decode(color.B) * alpha, alpha);

        static float Decode(byte value)
        {
            double encoded = value / 255.0;
            return (float)(encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4));
        }
    }

    /// <summary>The offscreen targets of one frame size: the supersampled colour and depth, the resolved image and its copy for reading.</summary>
    private sealed class FrameTargets : IDisposable
    {
        private readonly List<IntPtr> _owned = [];

        public int Width { get; private init; }

        public int Height { get; private init; }

        public int Samples { get; private init; }

        public IntPtr ColorView { get; private set; }

        public IntPtr ColorResourceView { get; private set; }

        public IntPtr DepthView { get; private set; }

        public IntPtr Resolve { get; private set; }

        public IntPtr ResolveView { get; private set; }

        public IntPtr Staging { get; private set; }

        public static FrameTargets Create(IntPtr device, int width, int height, int samples)
        {
            var targets = new FrameTargets
            {
                Width = width,
                Height = height,
                Samples = samples,
            };
            try
            {
                var frame = new D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)(width * samples),
                    Height = (uint)(height * samples),
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = D3D11.FormatR32G32B32A32Float,
                    SampleCount = 1,
                    Usage = D3D11.UsageDefault,
                    BindFlags = D3D11.BindRenderTarget | D3D11.BindShaderResource,
                };
                IntPtr color = targets.Own(D3D11.CreateTexture2D(device, frame, null));
                targets.ColorView = targets.Own(D3D11.CreateRenderTargetView(device, color));
                targets.ColorResourceView = targets.Own(D3D11.CreateShaderResourceView(device, color, null));
                IntPtr depth = targets.Own(
                    D3D11.CreateTexture2D(
                        device,
                        frame with
                        {
                            Format = D3D11.FormatD32Float,
                            BindFlags = D3D11.BindDepthStencil,
                        },
                        null
                    )
                );
                targets.DepthView = targets.Own(D3D11.CreateDepthStencilView(device, depth));
                var resolved = frame with
                {
                    Width = (uint)width,
                    Height = (uint)height,
                    Format = D3D11.FormatB8G8R8A8Unorm,
                    BindFlags = D3D11.BindRenderTarget,
                };
                targets.Resolve = targets.Own(D3D11.CreateTexture2D(device, resolved, null));
                targets.ResolveView = targets.Own(D3D11.CreateRenderTargetView(device, targets.Resolve));
                targets.Staging = targets.Own(
                    D3D11.CreateTexture2D(
                        device,
                        resolved with
                        {
                            Usage = D3D11.UsageStaging,
                            BindFlags = 0,
                            CPUAccessFlags = D3D11.CpuAccessRead,
                        },
                        null
                    )
                );
                return targets;
            }
            catch
            {
                targets.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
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
    }
}
