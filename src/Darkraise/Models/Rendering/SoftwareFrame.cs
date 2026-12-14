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
    private const int TileSize = 32;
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
    private readonly ImagePoint[] _points;
    private readonly CornerDepth[] _depths;
    private readonly ushort[] _outcodes;
    private readonly SceneMaterial[] _materials;
    private readonly LightRig _rig;
    private readonly Vector3 _eye;
    private readonly bool _wireframe;

    // Premultiplied linear RGBA.
    private readonly Vector4 _wire;
    private readonly FloorGrid? _grid;
    private readonly Matrix4x4 _inverseViewProjection;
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
        _points = buffers.Points;
        _depths = buffers.Depths;
        _outcodes = buffers.Outcodes;
        _materials = [.. scene.Batches.Select(batch => scene.Materials[batch.Material])];
        ViewProjection = camera.View * camera.Projection((float)_width / _height);
        // The default lighting is the renderer's own rig, which tests replace; any other lighting builds its rig.
        _rig = options.Lighting.Equals(RenderLighting.Default)
            ? rig.Transform(Matrix4x4.Transpose(camera.View))
            : options.Lighting.ToRig(camera);
        _eye = camera.Position;
        _wireframe = options.Mode is RenderMode.Wireframe or RenderMode.ShadedWireframe;
        _wire = Premultiplied(options.WireColor);
        _grid = options.Grid is { CellSize: > 0 and < float.PositiveInfinity, Radius: > 0 } grid ? grid : null;
        if (!Matrix4x4.Invert(ViewProjection, out _inverseViewProjection))
            _grid = null;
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
        FrameBuffers buffers =
            Interlocked.Exchange(ref scene.SpareFrameBuffers, null) ?? new FrameBuffers(scene.Positions.Length);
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
        Parallel.ForEach(
            Partitioner.Create(0, positions.Length, 65536),
            parallel,
            range => TransformRange(range.Item1, range.Item2)
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void TransformRange(int first, int end)
    {
        Vector3[] positions = _scene.Positions;
        Matrix4x4 transform = ViewProjection;
        for (int i = first; i < end; i++)
        {
            Vector4 clip = Vector4.Transform(new Vector4(positions[i], 1), transform);
            int code = Outcode(clip);
            _outcodes[i] = (ushort)code;
            // A vertex outside a clip plane is never read from these: its triangles are clipped.
            if ((code & ClipPlanes) == 0)
            {
                Corner corner = Project(clip);
                _points[i] = new ImagePoint(corner.X, corner.Y);
                _depths[i] = new CornerDepth(corner.Z, corner.InverseW);
            }
        }
    }

    private void SetUpTriangles(ParallelOptions parallel)
    {
        int triangles = _scene.Indices.Length / 3;
        int size = Math.Max(MinimumChunk, (triangles + (Environment.ProcessorCount * 8) - 1) / (Environment.ProcessorCount * 8));
        _chunks = _buffers.Chunks((triangles + size - 1) / size, _tileCount);
        Parallel.For(
            0,
            _chunks.Length,
            parallel,
            index => SetUpChunk(_chunks[index], index * size, Math.Min((index + 1) * size, triangles))
        );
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
        int o0 = _outcodes[i0];
        int o1 = _outcodes[i1];
        int o2 = _outcodes[i2];
        if ((o0 & o1 & o2 & ViewPlanes) != 0)
            return;
        bool doubleSided = _materials[batch].DoubleSided;
        var source = new SourceTriangle(i0, i1, i2, batch, doubleSided);
        int crossed = (o0 | o1 | o2) & ClipPlanes;
        if (crossed == 0)
        {
            // Most triangles of a dense model cover no pixel centre: they are turned away on their image points alone,
            // before the depths are read.
            ImagePoint a = _points[i0];
            ImagePoint b = _points[i1];
            ImagePoint c = _points[i2];
            if (!MayCover(a, b, c, doubleSided))
                return;
            Emit(
                chunk,
                source,
                Corner.Of(a, _depths[i0]),
                Corner.Of(b, _depths[i1]),
                Corner.Of(c, _depths[i2]),
                Vector3.UnitX,
                Vector3.UnitY,
                Vector3.UnitZ,
                clipped: false
            );
            return;
        }

        Span<ClipVertex> polygon = stackalloc ClipVertex[12];
        Span<ClipVertex> scratch = stackalloc ClipVertex[12];
        // Clip coordinates are not kept per vertex (most triangles never need them): the same transform again.
        Vector3[] positions = _scene.Positions;
        Matrix4x4 transform = ViewProjection;
        polygon[0] = new ClipVertex(Vector4.Transform(new Vector4(positions[i0], 1), transform), Vector3.UnitX);
        polygon[1] = new ClipVertex(Vector4.Transform(new Vector4(positions[i1], 1), transform), Vector3.UnitY);
        polygon[2] = new ClipVertex(Vector4.Transform(new Vector4(positions[i2], 1), transform), Vector3.UnitZ);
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

    // Emit's own tests on the area, the facing and the covered pixels, for a triangle it would turn away.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool MayCover(ImagePoint p0, ImagePoint p1, ImagePoint p2, bool doubleSided)
    {
        long area = ((long)(p1.X - p0.X) * (p2.Y - p0.Y)) - ((long)(p2.X - p0.X) * (p1.Y - p0.Y));
        if (area == 0 || (area > 0 && !doubleSided))
            return false;
        int minX = Math.Max(0, CeilingPixel(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
        int maxX = Math.Min(_width - 1, FloorPixel(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        if (minX > maxX)
            return false;
        int minY = Math.Max(0, CeilingPixel(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(_height - 1, FloorPixel(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
        return minY <= maxY;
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
        return new Corner(
            (int)Math.Round(x * Subpixel),
            (int)Math.Round(y * Subpixel),
            (float)(clip.Z * inverseW),
            (float)inverseW
        );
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
                    Cover(
                        chunk,
                        c,
                        local,
                        material.AlphaMode == AlphaMode.Mask ? Coverage.Masked : Coverage.Opaque,
                        bounds,
                        buffers
                    );
                }

            if (chunk.BlendBins[tile] is { } blendBin)
                foreach (int local in blendBin)
                    buffers.Blends.Add((chunk.Triangles[local].SortDepth, ((long)c << 32) | (uint)local));
        }

        RenderColor background = _options.Background;
        Vector4 backgroundColor = Premultiplied(background);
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
                ref readonly RasterTriangle triangle = ref CollectionsMarshal.AsSpan(chunk.Triangles)[(int)id];
                Barycentrics at = Interpolate(chunk, in triangle, x, y);
                Vector4 color =
                    _options.Mode == RenderMode.Wireframe ? backgroundColor : new Vector4(Shade(in triangle, at).AsVector3(), 1);
                buffers.Color[offset] = _wireframe ? WireOver(color, at) : color;
            }
        }

        if (_grid is not null)
            DrawGrid(bounds, buffers);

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

    // Per pixel, where the pixel's ray meets the floor in front of the nearest surface: the distance to the nearest line
    // over the cell's change per pixel is how far the line is in pixels, as for the wireframe's edges.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawGrid(TileBounds tile, TileBuffers buffers)
    {
        FloorGrid grid = _grid!;
        Vector4 line = Premultiplied(grid.LineColor);
        Vector4 xAxis = Premultiplied(grid.XAxisColor);
        Vector4 zAxis = Premultiplied(grid.ZAxisColor);
        float inverseCell = 1 / grid.CellSize;
        var center = new Vector2(grid.Center.X, grid.Center.Z);
        float halfWidth = (_samples * 0.5f) + 0.5f;
        for (int y = tile.Top; y <= tile.Bottom; y++)
        {
            for (int x = tile.Left; x <= tile.Right; x++)
            {
                if (FloorHit(x, y, grid.Height) is not { } hit)
                    continue;
                Vector4 clip = Vector4.Transform(new Vector4(hit, 1), ViewProjection);
                int offset = ((y - tile.Top) * TileSize) + (x - tile.Left);
                if (!(clip.W > 0) || clip.Z / clip.W >= buffers.Depth[offset])
                    continue;

                // Past the horizon a neighbour's ray misses the floor: the lines there are crowded out anyway.
                if (FloorHit(x + 1, y, grid.Height) is not { } across || FloorHit(x, y + 1, grid.Height) is not { } down)
                    continue;
                var cell = new Vector2(hit.X, hit.Z) * inverseCell;
                Vector2 width =
                    (
                        Vector2.Abs(new Vector2(across.X - hit.X, across.Z - hit.Z))
                        + Vector2.Abs(new Vector2(down.X - hit.X, down.Z - hit.Z))
                    ) * inverseCell;
                float distance = Vector2.Distance(new Vector2(hit.X, hit.Z), center);
                float fade = Math.Clamp((grid.Radius - distance) / (0.3f * grid.Radius), 0, 1);
                if (fade <= 0)
                    continue;

                Vector2 nearest = new(MathF.Round(cell.X), MathF.Round(cell.Y));
                float alongX = Math.Clamp(halfWidth - (MathF.Abs(cell.X - nearest.X) / width.X), 0, 1);
                float alongZ = Math.Clamp(halfWidth - (MathF.Abs(cell.Y - nearest.Y) / width.Y), 0, 1);
                // Lines crowding closer than about seven pixels fade, and are gone at two.
                float crowdX = Math.Clamp(1 - (((width.X * _samples) - 0.15f) / 0.35f), 0, 1);
                float crowdZ = Math.Clamp(1 - (((width.Y * _samples) - 0.15f) / 0.35f), 0, 1);
                Vector4 colorX = nearest.X == 0 ? zAxis : line;
                Vector4 colorZ = nearest.Y == 0 ? xAxis : line;
                float coverX = alongX * (nearest.X == 0 ? 1 : crowdX) * fade;
                float coverZ = alongZ * (nearest.Y == 0 ? 1 : crowdZ) * fade;
                (Vector4 color, float cover) = coverX >= coverZ ? (colorX, coverX) : (colorZ, coverZ);
                if (cover <= 0)
                    continue;
                buffers.Color[offset] = (color * cover) + (buffers.Color[offset] * (1 - (color.W * cover)));
                buffers.Blended[offset] = true;
            }
        }
    }

    // Where the ray through the centre of frame pixel (x, y) meets the plane y = height between the near and far planes.
    private Vector3? FloorHit(int x, int y, float height)
    {
        float ndcX = ((x + 0.5f) / _width * 2) - 1;
        float ndcY = 1 - ((y + 0.5f) / _height * 2);
        Vector4 near = Vector4.Transform(new Vector4(ndcX, ndcY, 0, 1), _inverseViewProjection);
        Vector4 far = Vector4.Transform(new Vector4(ndcX, ndcY, 1, 1), _inverseViewProjection);
        Vector3 from = near.AsVector3() / near.W;
        Vector3 direction = (far.AsVector3() / far.W) - from;
        if (MathF.Abs(direction.Y) < 1e-12f)
            return null;
        float t = (height - from.Y) / direction.Y;
        return t is >= 0 and <= 1 ? from + (direction * t) : null;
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
                                Barycentrics at = Interpolate(chunk, in t, x, y);
                                Vector4 color = buffers.Color[offset];
                                if (_options.Mode != RenderMode.Wireframe)
                                {
                                    Vector4 source = Shade(in t, at);
                                    color = new Vector4(source.AsVector3() * source.W, source.W) + (color * (1 - source.W));
                                }

                                buffers.Color[offset] = _wireframe ? WireOver(color, at) : color;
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
    private Vector4 Shade(in RasterTriangle t, Barycentrics at)
    {
        SceneMaterial material = _materials[t.Batch];
        Vector4 baseColor = BaseColor(in t, at);
        Vector3 color = _options.Mode switch
        {
            RenderMode.Unlit => baseColor.AsVector3(),
            RenderMode.Normals => NormalColor(ShadingNormal(material, at, in t)),
            RenderMode.UvChecker => Checker(at, in t),
            _ => Light(material, baseColor, at, in t),
        };
        return new Vector4(color, material.AlphaMode == AlphaMode.Blend ? Math.Clamp(baseColor.W, 0, 1) : 1);
    }

    // The edges of the source triangle, not of the clipped polygon drawn: each vertex's weight is 0 along the opposite
    // edge, and the weight over its change per pixel is the pixel's distance to that edge.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector4 WireOver(Vector4 under, Barycentrics at)
    {
        float distance = MathF.Min(
            EdgeDistance(at.Weights.X, at.PerPixelX.X, at.PerPixelY.X),
            MathF.Min(
                EdgeDistance(at.Weights.Y, at.PerPixelX.Y, at.PerPixelY.Y),
                EdgeDistance(at.Weights.Z, at.PerPixelX.Z, at.PerPixelY.Z)
            )
        );
        // A line one target pixel wide, its coverage of each frame pixel a box filter's.
        float coverage = Math.Clamp((_samples * 0.5f) + 0.5f - distance, 0, 1);
        return coverage > 0 ? (_wire * coverage) + (under * (1 - (_wire.W * coverage))) : under;
    }

    private static float EdgeDistance(float weight, float perX, float perY)
    {
        float gradient = MathF.Sqrt((perX * perX) + (perY * perY));
        return gradient > 0 ? MathF.Abs(weight) / gradient : float.PositiveInfinity;
    }

    // Each component stored as the byte (n + 1) / 2 × 255, so the frame's sRGB encoding gives that byte back.
    private static Vector3 NormalColor(Vector3 normal) =>
        new(NormalComponent(normal.X), NormalComponent(normal.Y), NormalComponent(normal.Z));

    private static float NormalComponent(float value) =>
        SrgbEncoding.Decode((byte)MathF.Round(Math.Clamp((value + 1) * 0.5f, 0, 1) * 255));

    private static readonly Vector3 CheckerLight = new(0.6f);

    // A box-filtered checker of eight cells per UV unit (its filter the pixel's UV footprint, so distant cells blend
    // to grey instead of shimmering); one parity light grey, the other tinted by where in the unit it is.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector3 Checker(Barycentrics at, in RasterTriangle t)
    {
        Vector2[] uvs = _scene.TexCoords0;
        Vector2 u0 = uvs[t.I0];
        Vector2 u1 = uvs[t.I1];
        Vector2 u2 = uvs[t.I2];
        Vector2 uv = (u0 * at.Weights.X) + (u1 * at.Weights.Y) + (u2 * at.Weights.Z);
        Vector2 perX = (u0 * at.PerPixelX.X) + (u1 * at.PerPixelX.Y) + (u2 * at.PerPixelX.Z);
        Vector2 perY = (u0 * at.PerPixelY.X) + (u1 * at.PerPixelY.Y) + (u2 * at.PerPixelY.Z);
        const float Cells = 8;
        Vector2 p = uv * Cells;
        Vector2 width = (Vector2.Max(Vector2.Abs(perX), Vector2.Abs(perY)) * Cells) + new Vector2(1e-4f);
        float i = Integral(p.X, width.X);
        float j = Integral(p.Y, width.Y);
        float tinted = 0.5f - (0.5f * i * j);
        var tint = new Vector3(0.05f + (0.9f * Fraction(uv.X)), 0.05f + (0.9f * Fraction(uv.Y)), 0.25f);
        return Vector3.Lerp(CheckerLight, tint, tinted);

        // The average over [p - w/2, p + w/2] of a square wave of period 2 that is 1 then -1.
        static float Integral(float p, float w) =>
            2 * (MathF.Abs(Fraction((p - (0.5f * w)) * 0.5f) - 0.5f) - MathF.Abs(Fraction((p + (0.5f * w)) * 0.5f) - 0.5f)) / w;

        static float Fraction(float value) => value - MathF.Floor(value);
    }

    private static Vector4 Premultiplied(RenderColor color)
    {
        float alpha = color.A / 255f;
        return new Vector4(
            SrgbEncoding.Decode(color.R) * alpha,
            SrgbEncoding.Decode(color.G) * alpha,
            SrgbEncoding.Decode(color.B) * alpha,
            alpha
        );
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
        Vector3 toEye = Normalized(_eye - at.Of(_scene.Positions, in t));
        Vector3 normal = ShadingNormal(material, at, in t);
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

    // The interpolated normal, or the face's turned to the eye without one; turned round on a back face; then bent by
    // the normal map.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Vector3 ShadingNormal(SceneMaterial material, Barycentrics at, in RasterTriangle t)
    {
        SceneBatch batch = _scene.Batches[t.Batch];
        Vector3 normal = batch.HasNormals ? Normalized(at.Of(_scene.Normals, in t)) : default;
        if (normal == default)
        {
            normal = FaceNormal(in t);
            if (Vector3.Dot(normal, _eye - at.Of(_scene.Positions, in t)) < 0)
                normal = -normal;
        }
        else if (t.BackFacing)
        {
            normal = -normal;
        }

        return material.Normal is { } normalMap && batch.HasTangents
            ? MapNormal(normalMap, material.NormalScale, normal, at, in t)
            : normal;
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
        double a0 = e0.Start * s0,
            a1 = e1.Start * s1,
            a2 = e2.Start * s2;
        double ax0 = e0.StepX * s0,
            ax1 = e1.StepX * s1,
            ax2 = e2.StepX * s2;
        double ay0 = e0.StepY * s0,
            ay1 = e1.StepY * s1,
            ay2 = e2.StepY * s2;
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

    internal readonly record struct Corner(int X, int Y, float Z, float InverseW)
    {
        public static Corner Of(ImagePoint point, CornerDepth depth) => new(point.X, point.Y, depth.Z, depth.InverseW);
    }

    internal readonly record struct ImagePoint(int X, int Y);

    internal readonly record struct CornerDepth(float Z, float InverseW);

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

        // Per vertex: its outcode, and its snapped image position and depth when it is inside every clip plane.
        public ImagePoint[] Points { get; } = new ImagePoint[vertices];

        public CornerDepth[] Depths { get; } = new CornerDepth[vertices];

        public ushort[] Outcodes { get; } = new ushort[vertices];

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
