using System.Collections.Concurrent;
using System.Numerics;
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
    private readonly int _width;
    private readonly int _height;
    private readonly int _tilesX;
    private readonly int _tileCount;
    private readonly float _guardX;
    private readonly float _guardY;
    private readonly Vector4[] _clip;
    private readonly Vector4[] _baseColors;
    private Chunk[] _chunks = [];

    private SoftwareFrame(SoftwareScene scene, ModelCamera camera, PixelBuffer target, RenderOptions options)
    {
        _scene = scene;
        _target = target;
        _options = options;
        _width = target.Width;
        _height = target.Height;
        _tilesX = (_width + TileSize - 1) / TileSize;
        _tileCount = _tilesX * ((_height + TileSize - 1) / TileSize);
        _guardX = (float)(1 + (2 * GuardPixels / _width));
        _guardY = (float)(1 + (2 * GuardPixels / _height));
        _clip = new Vector4[scene.Positions.Length];
        _baseColors = [.. scene.Batches.Select(batch => Material(batch).BaseColorFactor)];
        ViewProjection = camera.View * camera.Projection((float)_width / _height);
    }

    private Matrix4x4 ViewProjection { get; }

    public static void Render(
        SoftwareScene scene,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target.Width == 0 || target.Height == 0)
            return;
        var frame = new SoftwareFrame(scene, camera, target, options);
        var parallel = new ParallelOptions { CancellationToken = cancellationToken };
        frame.TransformVertices(parallel);
        frame.SetUpTriangles(parallel);
        frame.DrawTiles(parallel);
    }

    private ModelMaterial Material(SceneBatch batch) => batch.Material is int index ? _scene.Materials[index] : DefaultMaterial;

    private static readonly ModelMaterial DefaultMaterial = new();

    private void TransformVertices(ParallelOptions parallel)
    {
        Vector3[] positions = _scene.Positions;
        if (positions.Length == 0)
            return;
        Matrix4x4 transform = ViewProjection;
        Parallel.ForEach(
            Partitioner.Create(0, positions.Length, 65536),
            parallel,
            range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                    _clip[i] = Vector4.Transform(new Vector4(positions[i], 1), transform);
            }
        );
    }

    private void SetUpTriangles(ParallelOptions parallel)
    {
        int triangles = _scene.Indices.Length / 3;
        int size = Math.Max(MinimumChunk, (triangles + (Environment.ProcessorCount * 8) - 1) / (Environment.ProcessorCount * 8));
        _chunks = new Chunk[(triangles + size - 1) / size];
        Parallel.For(
            0,
            _chunks.Length,
            parallel,
            index =>
            {
                var chunk = new Chunk(_tileCount);
                int first = index * size;
                int end = Math.Min(first + size, triangles);
                int batch = FindBatch(first);
                for (int triangle = first; triangle < end; triangle++)
                {
                    while (triangle >= _scene.Batches[batch].FirstTriangle + _scene.Batches[batch].TriangleCount)
                        batch++;
                    SetUpTriangle(chunk, triangle, batch);
                }

                _chunks[index] = chunk;
            }
        );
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

    private void SetUpTriangle(Chunk chunk, int triangle, int batch)
    {
        int[] indices = _scene.Indices;
        int i0 = indices[triangle * 3];
        int i1 = indices[(triangle * 3) + 1];
        int i2 = indices[(triangle * 3) + 2];
        Vector4 c0 = _clip[i0];
        Vector4 c1 = _clip[i1];
        Vector4 c2 = _clip[i2];
        int out0 = Outcode(c0);
        int out1 = Outcode(c1);
        int out2 = Outcode(c2);
        if ((out0 & out1 & out2 & ViewPlanes) != 0)
            return;
        bool doubleSided = Material(_scene.Batches[batch]).DoubleSided;
        var source = new SourceTriangle(i0, i1, i2, batch, doubleSided);
        int crossed = (out0 | out1 | out2) & ClipPlanes;
        if (crossed == 0)
        {
            Emit(
                chunk,
                source,
                new ClipVertex(c0, Vector3.UnitX),
                new ClipVertex(c1, Vector3.UnitY),
                new ClipVertex(c2, Vector3.UnitZ),
                clipped: false
            );
            return;
        }

        Span<ClipVertex> polygon = stackalloc ClipVertex[12];
        Span<ClipVertex> scratch = stackalloc ClipVertex[12];
        polygon[0] = new ClipVertex(c0, Vector3.UnitX);
        polygon[1] = new ClipVertex(c1, Vector3.UnitY);
        polygon[2] = new ClipVertex(c2, Vector3.UnitZ);
        int count = 3;
        for (int plane = OutNear; plane <= OutGuardTop && count >= 3; plane <<= 1)
        {
            if ((crossed & plane) == 0)
                continue;
            count = ClipAgainst(polygon[..count], scratch, plane);
            scratch[..count].CopyTo(polygon);
        }

        for (int i = 1; i + 1 < count; i++)
            Emit(chunk, source, polygon[0], polygon[i], polygon[i + 1], clipped: true);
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

    private void Emit(Chunk chunk, SourceTriangle source, ClipVertex a, ClipVertex b, ClipVertex c, bool clipped)
    {
        Corner p0 = Project(a);
        Corner p1 = Project(b);
        Corner p2 = Project(c);
        long area = ((long)(p1.X - p0.X) * (p2.Y - p0.Y)) - ((long)(p2.X - p0.X) * (p1.Y - p0.Y));
        if (area == 0)
            return;

        // The image's Y runs down, so a triangle counter-clockwise in NDC, the front face, has a negative doubled area.
        if (area > 0 && !source.DoubleSided)
            return;
        int i1 = source.I1;
        int i2 = source.I2;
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
            chunk.Corners.Add(new CornerWeights(a.Barycentric, b.Barycentric, c.Barycentric));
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
            }
        );
        for (int ty = minY / TileSize; ty <= maxY / TileSize; ty++)
        for (int tx = minX / TileSize; tx <= maxX / TileSize; tx++)
            (chunk.Bins[(ty * _tilesX) + tx] ??= []).Add(local);
    }

    private Corner Project(ClipVertex vertex)
    {
        double inverseW = 1.0 / vertex.Clip.W;
        double x = ((vertex.Clip.X * inverseW * 0.5) + 0.5) * _width;
        double y = (0.5 - (vertex.Clip.Y * inverseW * 0.5)) * _height;
        return new Corner(
            (int)Math.Round(x * Subpixel),
            (int)Math.Round(y * Subpixel),
            (float)(vertex.Clip.Z * inverseW),
            (float)inverseW
        );
    }

    // The first pixel whose centre is at or after the snapped coordinate, and the last at or before it.
    private static int CeilingPixel(int subpixels) => (int)Math.Ceiling((subpixels - HalfPixel) / (double)Subpixel);

    private static int FloorPixel(int subpixels) => (int)Math.Floor((subpixels - HalfPixel) / (double)Subpixel);

    private void DrawTiles(ParallelOptions parallel)
    {
        Parallel.For(
            0,
            _tileCount,
            parallel,
            () => new TileBuffers(),
            (tile, _, buffers) =>
            {
                DrawTile(tile, buffers);
                return buffers;
            },
            _ => { }
        );
    }

    private void DrawTile(int tile, TileBuffers buffers)
    {
        int left = tile % _tilesX * TileSize;
        int top = tile / _tilesX * TileSize;
        int right = Math.Min(left + TileSize, _width) - 1;
        int bottom = Math.Min(top + TileSize, _height) - 1;
        Array.Fill(buffers.Depth, float.MaxValue);
        Array.Fill(buffers.Ids, -1L);
        for (int c = 0; c < _chunks.Length; c++)
        {
            List<int>? bin = _chunks[c].Bins[tile];
            if (bin is null)
                continue;
            Span<RasterTriangle> triangles = CollectionsMarshal.AsSpan(_chunks[c].Triangles);
            foreach (int local in bin)
                Rasterize(in triangles[local], ((long)c << 32) | (uint)local, left, top, right, bottom, buffers);
        }

        RenderColor background = _options.Background;
        for (int y = top; y <= bottom; y++)
        {
            Span<byte> row = _target.GetRow(0, y);
            for (int x = left; x <= right; x++)
            {
                long id = buffers.Ids[((y - top) * TileSize) + (x - left)];
                Span<byte> pixel = row.Slice(x * 4, 4);
                if (id < 0)
                {
                    pixel[0] = background.B;
                    pixel[1] = background.G;
                    pixel[2] = background.R;
                    pixel[3] = background.A;
                    continue;
                }

                Chunk chunk = _chunks[(int)(id >> 32)];
                Shade(chunk, in CollectionsMarshal.AsSpan(chunk.Triangles)[(int)id], x, y, pixel);
            }
        }
    }

    private static void Rasterize(in RasterTriangle t, long id, int left, int top, int right, int bottom, TileBuffers buffers)
    {
        int x0 = Math.Max(t.MinX, left);
        int x1 = Math.Min(t.MaxX, right);
        int y0 = Math.Max(t.MinY, top);
        int y1 = Math.Min(t.MaxY, bottom);
        if (x0 > x1 || y0 > y1)
            return;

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
            int offset = ((y - top) * TileSize) + (x0 - left);
            for (int x = x0; x <= x1; x++, offset++)
            {
                if (((v0 + e0.Bias) | (v1 + e1.Bias) | (v2 + e2.Bias)) >= 0)
                {
                    float z = (float)(t.Z0 + (v1 * dz1) + (v2 * dz2));
                    if (z < buffers.Depth[offset])
                    {
                        buffers.Depth[offset] = z;
                        buffers.Ids[offset] = id;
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

    private void Shade(Chunk chunk, in RasterTriangle t, int x, int y, Span<byte> pixel)
    {
        long px = ((long)x * Subpixel) + HalfPixel;
        long py = ((long)y * Subpixel) + HalfPixel;
        double w0 = new Edge(t.X1, t.Y1, t.X2, t.Y2, px, py).Start * (double)t.InverseW0;
        double w1 = new Edge(t.X2, t.Y2, t.X0, t.Y0, px, py).Start * (double)t.InverseW1;
        double w2 = new Edge(t.X0, t.Y0, t.X1, t.Y1, px, py).Start * (double)t.InverseW2;
        double sum = w0 + w1 + w2;
        var weights = new Vector3((float)(w0 / sum), (float)(w1 / sum), (float)(w2 / sum));
        if (t.Corners >= 0)
        {
            CornerWeights corners = chunk.Corners[t.Corners];
            weights = (corners.A * weights.X) + (corners.B * weights.Y) + (corners.C * weights.Z);
        }

        Vector4[] colors = _scene.Colors;
        Vector4 color = (colors[t.I0] * weights.X) + (colors[t.I1] * weights.Y) + (colors[t.I2] * weights.Z);
        color *= _baseColors[t.Batch];
        pixel[0] = SrgbEncoding.Encode(color.Z);
        pixel[1] = SrgbEncoding.Encode(color.Y);
        pixel[2] = SrgbEncoding.Encode(color.X);
        pixel[3] = 255;
    }

    private readonly record struct SourceTriangle(int I0, int I1, int I2, int Batch, bool DoubleSided);

    private readonly record struct ClipVertex(Vector4 Clip, Vector3 Barycentric);

    private readonly record struct Corner(int X, int Y, float Z, float InverseW);

    private readonly record struct CornerWeights(Vector3 A, Vector3 B, Vector3 C);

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

    private struct RasterTriangle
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
    }

    private sealed class Chunk(int tiles)
    {
        public List<RasterTriangle> Triangles { get; } = [];

        public List<CornerWeights> Corners { get; } = [];

        public List<int>?[] Bins { get; } = new List<int>?[tiles];
    }

    private sealed class TileBuffers
    {
        public float[] Depth { get; } = new float[TileSize * TileSize];

        public long[] Ids { get; } = new long[TileSize * TileSize];
    }
}
