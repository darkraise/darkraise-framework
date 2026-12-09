using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Rendering;

/// <summary>
/// One frame of the software renderer: vertices to clip space; triangles clipped, culled, snapped and binned into
/// tiles, in chunks that keep the scene's order; then per tile the nearest triangle of each pixel centre (top-left fill
/// rule, ties to the triangle drawn first), and each covered pixel shaded once.
/// </summary>
internal sealed class SoftwareFrame
{
    private const int TileSize = 64;
    private const int Subpixel = 256;
    private const int HalfPixel = Subpixel / 2;

    // How far beyond each side of the image a clipped triangle may reach: it keeps snapped coordinates within 24 bits,
    // so edge-function products fit in a long with room to spare.
    private const double GuardPixels = 8192;
    private const int MinimumChunk = 4096;

    private const int OutLeft = 1,
        OutRight = 2,
        OutBottom = 4,
        OutTop = 8,
        OutNear = 16,
        OutFar = 32,
        OutGuardLeft = 64,
        OutGuardRight = 128,
        OutGuardBottom = 256,
        OutGuardTop = 512;
    private const int ViewPlanes = OutLeft | OutRight | OutBottom | OutTop | OutNear | OutFar;
    private const int ClipPlanes = OutNear | OutFar | OutGuardLeft | OutGuardRight | OutGuardBottom | OutGuardTop;

    private readonly SoftwareScene _scene;
    private readonly PixelBuffer _target;
    private readonly RenderOptions _options;
    // The frame is drawn at this many samples per target pixel along each axis; tiles hold whole target pixels.
    private readonly int _samples;
    private readonly int _width;
    private readonly int _height;
    private readonly int _tilesX;
    private readonly int _tileCount;
    private readonly float _guardX;
    private readonly float _guardY;
    private readonly FrameBuffers _buffers;
    private readonly Vector4[] _clip;
    private readonly Projected[] _projected;
    private readonly SceneMaterial[] _materials;
    private readonly LightRig _rig;
    private readonly Vector3 _eye;
    private Chunk[] _chunks = [];

    private SoftwareFrame(
        SoftwareScene scene,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        LightRig rig,
        FrameBuffers buffers
    )
    {
        _scene = scene;
        _target = target;
        _options = options;
        _samples = options.Supersampling;
        _width = target.Width * _samples;
        _height = target.Height * _samples;
        _tilesX = (_width + TileSize - 1) / TileSize;
        _tileCount = _tilesX * ((_height + TileSize - 1) / TileSize);
        _guardX = (float)(1 + (2 * GuardPixels / _width));
        _guardY = (float)(1 + (2 * GuardPixels / _height));
        _buffers = buffers;
        _clip = buffers.Clip;
        _projected = buffers.Projected;
        _materials = [.. scene.Batches.Select(batch => scene.Materials[batch.Material])];
        ViewProjection = camera.View * camera.Projection((float)_width / _height);
        _rig = rig.Transform(Matrix4x4.Transpose(camera.View));
        _eye = camera.Position;
    }

    private Matrix4x4 ViewProjection { get; }

    public static void Render(
        SoftwareScene scene,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        LightRig rig,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target.Width == 0 || target.Height == 0)
            return;
        // A scene keeps one frame's buffers for its next frame; frames drawn at the same time take their own.
        FrameBuffers buffers = Interlocked.Exchange(ref scene.SpareFrameBuffers, null) ?? new FrameBuffers(scene.Positions.Length);
        var frame = new SoftwareFrame(scene, camera, target, options, rig, buffers);
        var parallel = new ParallelOptions { CancellationToken = cancellationToken };
        frame.TransformVertices(parallel);
        frame.SetUpTriangles(parallel);
        frame.DrawTiles(parallel);
        scene.SpareFrameBuffers = buffers;
    }


    private void TransformVertices(ParallelOptions parallel)
    {
        Vector3[] positions = _scene.Positions;
        if (positions.Length == 0)
            return;
        Parallel.ForEach(Partitioner.Create(0, positions.Length, 65536), parallel, range => TransformRange(range.Item1, range.Item2));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void TransformRange(int first, int end)
    {
        Vector3[] positions = _scene.Positions;
        Matrix4x4 transform = ViewProjection;
        for (int i = first; i < end; i++)
        {
            Vector4 clip = Vector4.Transform(new Vector4(positions[i], 1), transform);
            _clip[i] = clip;
            int code = Outcode(clip);
            _projected[i] = (code & ClipPlanes) == 0 ? new Projected(Project(clip), code) : new Projected(default, code);
        }
    }

    private void SetUpTriangles(ParallelOptions parallel)
    {
        int triangles = _scene.Indices.Length / 3;
        int size = Math.Max(MinimumChunk, (triangles + (Environment.ProcessorCount * 8) - 1) / (Environment.ProcessorCount * 8));
        _chunks = _buffers.Chunks((triangles + size - 1) / size, _tileCount);
        Parallel.For(0, _chunks.Length, parallel, index => SetUpChunk(_chunks[index], index * size, Math.Min((index + 1) * size, triangles)));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SetUpChunk(Chunk chunk, int first, int end)
    {
        chunk.Reset();
        int batch = FindBatch(first);
        for (int triangle = first; triangle < end; triangle++)
        {
            while (triangle >= _scene.Batches[batch].FirstTriangle + _scene.Batches[batch].TriangleCount)
                batch++;
            SetUpTriangle(chunk, triangle, batch);
        }
    }

    private int FindBatch(int triangle)
    {
        SceneBatch[] batches = _scene.Batches;
        int low = 0;
        int high = batches.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (batches[middle].FirstTriangle <= triangle)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SetUpTriangle(Chunk chunk, int triangle, int batch)
    {
        int[] indices = _scene.Indices;
        int i0 = indices[triangle * 3];
        int i1 = indices[(triangle * 3) + 1];
        int i2 = indices[(triangle * 3) + 2];
        ref readonly Projected v0 = ref _projected[i0];
        ref readonly Projected v1 = ref _projected[i1];
        ref readonly Projected v2 = ref _projected[i2];
        if ((v0.Outcode & v1.Outcode & v2.Outcode & ViewPlanes) != 0)
            return;
        bool doubleSided = _materials[batch].DoubleSided;
        var source = new SourceTriangle(i0, i1, i2, batch, doubleSided);
        int crossed = (v0.Outcode | v1.Outcode | v2.Outcode) & ClipPlanes;
        if (crossed == 0)
        {
            Emit(chunk, source, v0.Corner, v1.Corner, v2.Corner, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, clipped: false);
            return;
        }

        Span<ClipVertex> polygon = stackalloc ClipVertex[12];
        Span<ClipVertex> scratch = stackalloc ClipVertex[12];
        polygon[0] = new ClipVertex(_clip[i0], Vector3.UnitX);
        polygon[1] = new ClipVertex(_clip[i1], Vector3.UnitY);
        polygon[2] = new ClipVertex(_clip[i2], Vector3.UnitZ);
        int count = 3;
        for (int plane = OutNear; plane <= OutGuardTop && count >= 3; plane <<= 1)
        {
            if ((crossed & plane) == 0)
                continue;
            count = ClipAgainst(polygon[..count], scratch, plane);
            scratch[..count].CopyTo(polygon);
        }

        Corner first = Project(polygon[0].Clip);
        for (int i = 1; i + 1 < count; i++)
            Emit(
                chunk,
                source,
                first,
                Project(polygon[i].Clip),
                Project(polygon[i + 1].Clip),
                polygon[0].Barycentric,
                polygon[i].Barycentric,
                polygon[i + 1].Barycentric,
                clipped: true
            );
    }

    private int Outcode(Vector4 c)
    {
        int code = 0;
        if (c.X < -c.W)
            code |= OutLeft;
        if (c.X > c.W)
            code |= OutRight;
        if (c.Y < -c.W)
            code |= OutBottom;
        if (c.Y > c.W)
            code |= OutTop;
        if (c.Z < 0)
            code |= OutNear;
        if (c.Z > c.W)
            code |= OutFar;
        if (c.X < -_guardX * c.W)
            code |= OutGuardLeft;
        if (c.X > _guardX * c.W)
            code |= OutGuardRight;
        if (c.Y < -_guardY * c.W)
            code |= OutGuardBottom;
        if (c.Y > _guardY * c.W)
            code |= OutGuardTop;
        return code;
    }

    private float Distance(Vector4 c, int plane) =>
        plane switch
        {
            OutNear => c.Z,
            OutFar => c.W - c.Z,
            OutGuardLeft => c.X + (_guardX * c.W),
            OutGuardRight => (_guardX * c.W) - c.X,
            OutGuardBottom => c.Y + (_guardY * c.W),
            _ => (_guardY * c.W) - c.Y,
        };

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int ClipAgainst(ReadOnlySpan<ClipVertex> polygon, Span<ClipVertex> result, int plane)
    {
        int count = 0;
        for (int i = 0; i < polygon.Length; i++)
        {
            ClipVertex a = polygon[i];
            ClipVertex b = polygon[(i + 1) % polygon.Length];
            float da = Distance(a.Clip, plane);
            float db = Distance(b.Clip, plane);
            if (da >= 0)
                result[count++] = a;
            if ((da >= 0) != (db >= 0))
            {
                float t = da / (da - db);
                result[count++] = new ClipVertex(Vector4.Lerp(a.Clip, b.Clip, t), Vector3.Lerp(a.Barycentric, b.Barycentric, t));
            }
        }

        return count;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Emit(
        Chunk chunk,
        SourceTriangle source,
        Corner p0,
        Corner p1,
        Corner p2,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        bool clipped
    )
    {
        long area = ((long)(p1.X - p0.X) * (p2.Y - p0.Y)) - ((long)(p2.X - p0.X) * (p1.Y - p0.Y));
        if (area == 0)
            return;

        // The image's Y runs down, so a triangle counter-clockwise in NDC, the front face, has a negative doubled area.
        if (area > 0 && !source.DoubleSided)
            return;
        int i1 = source.I1;
        int i2 = source.I2;
        bool backFacing = area > 0;
        if (area < 0)
        {
            (p1, p2) = (p2, p1);
            (b, c) = (c, b);
            (i1, i2) = (i2, i1);
            area = -area;
        }

        int minX = Math.Max(0, CeilingPixel(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
        int maxX = Math.Min(_width - 1, FloorPixel(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        int minY = Math.Max(0, CeilingPixel(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(_height - 1, FloorPixel(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
        if (minX > maxX || minY > maxY)
            return;

        int corners = -1;
        if (clipped)
        {
            corners = chunk.Corners.Count;
            chunk.Corners.Add(new CornerWeights(a, b, c));
            i1 = source.I1;
            i2 = source.I2;
        }

        int local = chunk.Triangles.Count;
        chunk.Triangles.Add(
            new RasterTriangle
            {
                X0 = p0.X,
                Y0 = p0.Y,
                X1 = p1.X,
                Y1 = p1.Y,
                X2 = p2.X,
                Y2 = p2.Y,
                MinX = minX,
                MinY = minY,
                MaxX = maxX,
                MaxY = maxY,
                Area = area,
                Z0 = p0.Z,
                Z1 = p1.Z,
                Z2 = p2.Z,
                InverseW0 = p0.InverseW,
                InverseW1 = p1.InverseW,
                InverseW2 = p2.InverseW,
                I0 = source.I0,
                I1 = i1,
                I2 = i2,
                Batch = source.Batch,
                Corners = corners,
                BackFacing = backFacing,
                SortDepth = (p0.Z + p1.Z + p2.Z) / 3,
            }
        );
        List<int>?[] bins = _materials[source.Batch].AlphaMode == AlphaMode.Blend ? chunk.BlendBins : chunk.Bins;
        for (int ty = minY / TileSize; ty <= maxY / TileSize; ty++)
            for (int tx = minX / TileSize; tx <= maxX / TileSize; tx++)
                (bins[(ty * _tilesX) + tx] ??= []).Add(local);
    }

    private Corner Project(Vector4 clip)
    {
        double inverseW = 1.0 / clip.W;
        double x = ((clip.X * inverseW * 0.5) + 0.5) * _width;
        double y = (0.5 - (clip.Y * inverseW * 0.5)) * _height;
        return new Corner((int)Math.Round(x * Subpixel), (int)Math.Round(y * Subpixel), (float)(clip.Z * inverseW), (float)inverseW);
    }

    // The first pixel whose centre is at or after the snapped coordinate, and the last at or before it (the arithmetic
    // shift floors negative values too).
    private static int CeilingPixel(int subpixels) => (subpixels - HalfPixel + Subpixel - 1) >> 8;

    private static int FloorPixel(int subpixels) => (subpixels - HalfPixel) >> 8;

    private void DrawTiles(ParallelOptions parallel)
    {
        Parallel.For(
            0,
            _tileCount,
            parallel,
            () => _buffers.TakeTileBuffers(),
            (tile, _, buffers) =>
            {
                DrawTile(tile, buffers);
                return buffers;
            },
            _buffers.ReturnTileBuffers
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawTile(int tile, TileBuffers buffers)
    {
        int left = tile % _tilesX * TileSize;
        int top = tile / _tilesX * TileSize;
        int right = Math.Min(left + TileSize, _width) - 1;
        int bottom = Math.Min(top + TileSize, _height) - 1;
        var bounds = new TileBounds(left, top, right, bottom);
        Array.Fill(buffers.Depth, float.MaxValue);
        Array.Fill(buffers.Ids, -1L);
        Array.Fill(buffers.Blended, false);
        buffers.Blends.Clear();
        for (int c = 0; c < _chunks.Length; c++)
        {
            Chunk chunk = _chunks[c];
            if (chunk.Bins[tile] is { } bin)
                foreach (int local in bin)
                {
                    SceneMaterial material = _materials[chunk.Triangles[local].Batch];
                    Cover(chunk, c, local, material.AlphaMode == AlphaMode.Mask ? Coverage.Masked : Coverage.Opaque, bounds, buffers);
                }

            if (chunk.BlendBins[tile] is { } blendBin)
                foreach (int local in blendBin)
                    buffers.Blends.Add((chunk.Triangles[local].SortDepth, ((long)c << 32) | (uint)local));
        }

        RenderColor background = _options.Background;
        float backgroundAlpha = background.A / 255f;
        var backgroundColor = new Vector4(
            SrgbEncoding.Decode(background.R) * backgroundAlpha,
            SrgbEncoding.Decode(background.G) * backgroundAlpha,
            SrgbEncoding.Decode(background.B) * backgroundAlpha,
            backgroundAlpha
        );
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int offset = ((y - top) * TileSize) + (x - left);
                long id = buffers.Ids[offset];
                if (id < 0)
                {
                    buffers.Color[offset] = backgroundColor;
                    continue;
                }

                Chunk chunk = _chunks[(int)(id >> 32)];
                buffers.Color[offset] = new Vector4(Shade(chunk, in CollectionsMarshal.AsSpan(chunk.Triangles)[(int)id], x, y).AsVector3(), 1);
            }
        }

        // Farthest first; scene order among equals.
        buffers.Blends.Sort((a, b) => a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth) : a.Id.CompareTo(b.Id));
        foreach ((_, long id) in buffers.Blends)
            Cover(_chunks[(int)(id >> 32)], (int)(id >> 32), (int)id, Coverage.Blended, bounds, buffers);

        int samples = _samples;
        float perSample = 1f / (samples * samples);
        for (int y = top; y <= bottom; y += samples)
        {
            Span<byte> row = _target.GetRow(0, y / samples);
            for (int x = left; x <= right; x += samples)
            {
                Span<byte> pixel = row.Slice(x / samples * 4, 4);
                Vector4 color = Vector4.Zero;
                bool covered = false;
                for (int sy = 0; sy < samples; sy++)
                    for (int sx = 0; sx < samples; sx++)
                    {
                        int offset = ((y + sy - top) * TileSize) + (x + sx - left);
                        covered |= buffers.Ids[offset] >= 0 || buffers.Blended[offset];
                        color += buffers.Color[offset];
                    }

                if (!covered)
                {
                    pixel[0] = background.B;
                    pixel[1] = background.G;
                    pixel[2] = background.R;
                    pixel[3] = background.A;
                    continue;
                }

                color *= perSample;
                if (!(color.W > 0))
                {
                    pixel.Clear();
                    continue;
                }

                Vector3 straight = color.AsVector3() / color.W;
                pixel[0] = SrgbEncoding.Encode(straight.Z);
                pixel[1] = SrgbEncoding.Encode(straight.Y);
                pixel[2] = SrgbEncoding.Encode(straight.X);
                pixel[3] = (byte)MathF.Round(Math.Clamp(color.W, 0, 1) * 255);
            }
        }
    }

    private enum Coverage
    {
        Opaque,
        Masked,
        Blended,
    }

    private readonly record struct TileBounds(int Left, int Top, int Right, int Bottom);

    // Visits the tile's pixel centres the triangle covers and passes the depth test: an opaque triangle writes depth
    // and its id, a masked one only where its alpha reaches the cutoff, a blended one only blends its colour over.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Cover(Chunk chunk, int chunkIndex, int local, Coverage coverage, TileBounds tile, TileBuffers buffers)
    {
        ref RasterTriangle t = ref CollectionsMarshal.AsSpan(chunk.Triangles)[local];
        int x0 = Math.Max(t.MinX, tile.Left);
        int x1 = Math.Min(t.MaxX, tile.Right);
        int y0 = Math.Max(t.MinY, tile.Top);
        int y1 = Math.Min(t.MaxY, tile.Bottom);
        if (x0 > x1 || y0 > y1)
            return;

        long id = ((long)chunkIndex << 32) | (uint)local;
        float cutoff = _materials[t.Batch].AlphaCutoff;
        long px = ((long)x0 * Subpixel) + HalfPixel;
        long py = ((long)y0 * Subpixel) + HalfPixel;
        var e0 = new Edge(t.X1, t.Y1, t.X2, t.Y2, px, py);
        var e1 = new Edge(t.X2, t.Y2, t.X0, t.Y0, px, py);
        var e2 = new Edge(t.X0, t.Y0, t.X1, t.Y1, px, py);
        double inverseArea = 1.0 / t.Area;
        double dz1 = (t.Z1 - t.Z0) * inverseArea;
        double dz2 = (t.Z2 - t.Z0) * inverseArea;
        long row0 = e0.Start;
        long row1 = e1.Start;
        long row2 = e2.Start;
        for (int y = y0; y <= y1; y++)
        {
            long v0 = row0;
            long v1 = row1;
            long v2 = row2;
            int offset = ((y - tile.Top) * TileSize) + (x0 - tile.Left);
            for (int x = x0; x <= x1; x++, offset++)
            {
                if (((v0 + e0.Bias) | (v1 + e1.Bias) | (v2 + e2.Bias)) >= 0)
                {
                    float z = (float)(t.Z0 + (v1 * dz1) + (v2 * dz2));
                    if (z < buffers.Depth[offset])
                    {
                        switch (coverage)
                        {
                            case Coverage.Opaque:
                                buffers.Depth[offset] = z;
                                buffers.Ids[offset] = id;
                                break;
                            case Coverage.Masked:
                                if (BaseColor(in t, Interpolate(chunk, in t, x, y)).W >= cutoff)
                                {
                                    buffers.Depth[offset] = z;
                                    buffers.Ids[offset] = id;
                                }

                                break;
                            default:
                                Vector4 source = Shade(chunk, in t, x, y);
                                var premultiplied = new Vector4(source.AsVector3() * source.W, source.W);
                                buffers.Color[offset] = premultiplied + (buffers.Color[offset] * (1 - source.W));
                                buffers.Blended[offset] = true;
                                break;
                        }
                    }
                }

                v0 += e0.StepX;
                v1 += e1.StepX;
                v2 += e2.StepX;
            }

            row0 += e0.StepY;
            row1 += e1.StepY;
            row2 += e2.StepY;
        }
    }

    // Linear RGB, and the alpha a blended material is drawn with (1 for the others).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector4 Shade(Chunk chunk, in RasterTriangle t, int x, int y)
    {
        Barycentrics at = Interpolate(chunk, in t, x, y);
        SceneMaterial material = _materials[t.Batch];
        Vector4 baseColor = BaseColor(in t, at);
        Vector3 color = _options.Mode == RenderMode.Unlit ? baseColor.AsVector3() : Light(material, baseColor, at, in t);
        return new Vector4(color, material.AlphaMode == AlphaMode.Blend ? Math.Clamp(baseColor.W, 0, 1) : 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector4 BaseColor(in RasterTriangle t, Barycentrics at)
    {
        SceneMaterial material = _materials[t.Batch];
        Vector4 baseColor = at.Of(_scene.Colors, in t) * material.BaseColorFactor;
        if (material.BaseColor is { } baseTexture)
            baseColor *= Sample(baseTexture, at, in t);
        return baseColor;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector3 Light(SceneMaterial material, Vector4 baseColor, Barycentrics at, in RasterTriangle t)
    {
        SceneBatch batch = _scene.Batches[t.Batch];
        Vector3 position = at.Of(_scene.Positions, in t);
        Vector3 toEye = Normalized(_eye - position);
        Vector3 normal = batch.HasNormals ? Normalized(at.Of(_scene.Normals, in t)) : default;
        if (normal == default)
        {
            normal = FaceNormal(in t);
            if (Vector3.Dot(normal, toEye) < 0)
                normal = -normal;
        }
        else if (t.BackFacing)
        {
            normal = -normal;
        }

        if (material.Normal is { } normalMap && batch.HasTangents)
            normal = MapNormal(normalMap, material.NormalScale, normal, at, in t);

        float metallic = material.MetallicFactor;
        float roughness = material.RoughnessFactor;
        if (material.MetallicRoughness is { } metallicRoughness)
        {
            Vector4 texel = Sample(metallicRoughness, at, in t);
            metallic *= texel.Z;
            roughness *= texel.Y;
        }

        float occlusion = material.Occlusion is { } occlusionMap
            ? 1 + (material.OcclusionStrength * (Sample(occlusionMap, at, in t).X - 1))
            : 1;
        Vector3 emissive = material.EmissiveFactor;
        if (material.Emissive is { } emissiveMap && emissive != default)
            emissive *= Sample(emissiveMap, at, in t).AsVector3();

        var surface = new SurfaceSample(normal, toEye, baseColor.AsVector3(), metallic, roughness, occlusion, emissive);
        return PbrShading.Shade(in surface, _rig);
    }

    // The tangent-space normal from the map, carried into model space by the interpolated tangent frame: T made
    // perpendicular to N, B = N × T × W; a back face turns the whole frame round.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector3 MapNormal(TextureBinding map, float scale, Vector3 normal, Barycentrics at, in RasterTriangle t)
    {
        Vector4 frame = at.Of(_scene.Tangents, in t);
        Vector3 geometric = t.BackFacing ? -normal : normal;
        Vector3 tangent = Normalized(frame.AsVector3() - (geometric * Vector3.Dot(geometric, frame.AsVector3())));
        if (tangent == default)
            return normal;
        Vector3 bitangent = Vector3.Cross(geometric, tangent) * (frame.W < 0 ? -1 : 1);
        if (t.BackFacing)
        {
            tangent = -tangent;
            bitangent = -bitangent;
        }

        Vector3 texel = (Sample(map, at, in t).AsVector3() * 2) - Vector3.One;
        Vector3 mapped = Normalized((tangent * (texel.X * scale)) + (bitangent * (texel.Y * scale)) + (normal * texel.Z));
        return mapped == default ? normal : mapped;
    }

    private Vector3 FaceNormal(in RasterTriangle t)
    {
        Vector3[] positions = _scene.Positions;
        return Normalized(Vector3.Cross(positions[t.I1] - positions[t.I0], positions[t.I2] - positions[t.I0]));
    }

    private static Vector3 Normalized(Vector3 value)
    {
        float length = value.Length();
        return length > 0 && float.IsFinite(length) ? value / length : default;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector4 Sample(TextureBinding binding, Barycentrics at, in RasterTriangle t)
    {
        Vector2[] uvs = binding.TexCoord == 0 ? _scene.TexCoords0 : _scene.TexCoords1;
        var u0 = uvs[t.I0];
        var u1 = uvs[t.I1];
        var u2 = uvs[t.I2];
        Vector2 uv = (u0 * at.Weights.X) + (u1 * at.Weights.Y) + (u2 * at.Weights.Z);
        Vector2 perX = (u0 * at.PerPixelX.X) + (u1 * at.PerPixelX.Y) + (u2 * at.PerPixelX.Z);
        Vector2 perY = (u0 * at.PerPixelY.X) + (u1 * at.PerPixelY.Y) + (u2 * at.PerPixelY.Z);
        return binding.Texture.Sample(uv, perX, perY, binding.Sampler);
    }

    // The perspective-correct weights of the source triangle's vertices at the pixel centre, and their change per pixel
    // across and down: the clipped corners' weights a_i = λ_i / w_i normalised by their sum, differentiated by the quotient rule.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static Barycentrics Interpolate(Chunk chunk, in RasterTriangle t, int x, int y)
    {
        long px = ((long)x * Subpixel) + HalfPixel;
        long py = ((long)y * Subpixel) + HalfPixel;
        var e0 = new Edge(t.X1, t.Y1, t.X2, t.Y2, px, py);
        var e1 = new Edge(t.X2, t.Y2, t.X0, t.Y0, px, py);
        var e2 = new Edge(t.X0, t.Y0, t.X1, t.Y1, px, py);
        double scale = 1.0 / t.Area;
        double s0 = scale * t.InverseW0;
        double s1 = scale * t.InverseW1;
        double s2 = scale * t.InverseW2;
        double a0 = e0.Start * s0, a1 = e1.Start * s1, a2 = e2.Start * s2;
        double ax0 = e0.StepX * s0, ax1 = e1.StepX * s1, ax2 = e2.StepX * s2;
        double ay0 = e0.StepY * s0, ay1 = e1.StepY * s1, ay2 = e2.StepY * s2;
        double q = a0 + a1 + a2;
        double qx = ax0 + ax1 + ax2;
        double qy = ay0 + ay1 + ay2;
        double q2 = q * q;
        var weights = new Vector3((float)(a0 / q), (float)(a1 / q), (float)(a2 / q));
        var perX = new Vector3(
            (float)(((ax0 * q) - (a0 * qx)) / q2),
            (float)(((ax1 * q) - (a1 * qx)) / q2),
            (float)(((ax2 * q) - (a2 * qx)) / q2)
        );
        var perY = new Vector3(
            (float)(((ay0 * q) - (a0 * qy)) / q2),
            (float)(((ay1 * q) - (a1 * qy)) / q2),
            (float)(((ay2 * q) - (a2 * qy)) / q2)
        );
        if (t.Corners >= 0)
        {
            CornerWeights corners = chunk.Corners[t.Corners];
            weights = corners.Map(weights);
            perX = corners.Map(perX);
            perY = corners.Map(perY);
        }

        return new Barycentrics(weights, perX, perY);
    }

    private readonly record struct SourceTriangle(int I0, int I1, int I2, int Batch, bool DoubleSided);

    private readonly record struct ClipVertex(Vector4 Clip, Vector3 Barycentric);

    internal readonly record struct Corner(int X, int Y, float Z, float InverseW);

    // A vertex's outcode, and its snapped image position when it is inside every clip plane.
    internal readonly record struct Projected(Corner Corner, int Outcode);

    internal readonly record struct CornerWeights(Vector3 A, Vector3 B, Vector3 C)
    {
        public Vector3 Map(Vector3 weights) => (A * weights.X) + (B * weights.Y) + (C * weights.Z);
    }

    /// <summary>Weights of the source triangle's three vertices, and their change per pixel across and down the image.</summary>
    private readonly record struct Barycentrics(Vector3 Weights, Vector3 PerPixelX, Vector3 PerPixelY)
    {
        public Vector4 Of(Vector4[] values, in RasterTriangle t) =>
            (values[t.I0] * Weights.X) + (values[t.I1] * Weights.Y) + (values[t.I2] * Weights.Z);

        public Vector3 Of(Vector3[] values, in RasterTriangle t) =>
            (values[t.I0] * Weights.X) + (values[t.I1] * Weights.Y) + (values[t.I2] * Weights.Z);
    }

    /// <summary>
    /// The edge function from (ax, ay) to (bx, by) in subpixels: positive inside a triangle of positive doubled area,
    /// its value at the first pixel centre and its steps per pixel. A pixel centre exactly on the edge is inside only
    /// for a top edge (horizontal, running right) or a left edge (running up).
    /// </summary>
    private readonly struct Edge
    {
        public Edge(int ax, int ay, int bx, int by, long px, long py)
        {
            long dx = bx - ax;
            long dy = by - ay;
            Start = (dx * (py - ay)) - (dy * (px - ax));
            StepX = -dy * Subpixel;
            StepY = dx * Subpixel;
            Bias = (dy < 0 || (dy == 0 && dx > 0)) ? 0 : -1;
        }

        public long Start { get; }

        public long StepX { get; }

        public long StepY { get; }

        public long Bias { get; }
    }

    internal struct RasterTriangle
    {
        public int X0,
            Y0,
            X1,
            Y1,
            X2,
            Y2;
        public int MinX,
            MinY,
            MaxX,
            MaxY;
        public long Area;
        public float Z0,
            Z1,
            Z2;
        public float InverseW0,
            InverseW1,
            InverseW2;
        public int I0,
            I1,
            I2;
        public int Batch;
        public int Corners;
        public bool BackFacing;
        public float SortDepth;
    }

    internal sealed class Chunk(int tiles)
    {
        public List<RasterTriangle> Triangles { get; } = [];

        public List<CornerWeights> Corners { get; } = [];

        public List<int>?[] Bins { get; } = new List<int>?[tiles];

        public List<int>?[] BlendBins { get; } = new List<int>?[tiles];

        public void Reset()
        {
            Triangles.Clear();
            Corners.Clear();
            foreach (List<int>? bin in Bins)
                bin?.Clear();
            foreach (List<int>? bin in BlendBins)
                bin?.Clear();
        }
    }

    /// <summary>The arrays and lists one frame fills, kept by the scene for its next frame.</summary>
    internal sealed class FrameBuffers(int vertices)
    {
        private readonly ConcurrentBag<TileBuffers> _tiles = [];
        private Chunk[] _chunks = [];

        public Vector4[] Clip { get; } = new Vector4[vertices];

        public Projected[] Projected { get; } = new Projected[vertices];

        public Chunk[] Chunks(int count, int tiles)
        {
            if (_chunks.Length != count || (count > 0 && _chunks[0].Bins.Length != tiles))
                _chunks = [.. Enumerable.Range(0, count).Select(_ => new Chunk(tiles))];
            return _chunks;
        }

        public TileBuffers TakeTileBuffers() => _tiles.TryTake(out TileBuffers? buffers) ? buffers : new TileBuffers();

        public void ReturnTileBuffers(TileBuffers buffers) => _tiles.Add(buffers);
    }

    internal sealed class TileBuffers
    {
        public float[] Depth { get; } = new float[TileSize * TileSize];

        public long[] Ids { get; } = new long[TileSize * TileSize];

        // Premultiplied linear RGBA.
        public Vector4[] Color { get; } = new Vector4[TileSize * TileSize];

        public bool[] Blended { get; } = new bool[TileSize * TileSize];

        public List<(float Depth, long Id)> Blends { get; } = [];
    }
}
