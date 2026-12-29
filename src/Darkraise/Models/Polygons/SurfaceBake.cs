using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Polygons;

/// <summary>The pictures a <see cref="SurfaceBake"/> made, each a PNG of <paramref name="Size"/> by <paramref name="Size"/> texels.</summary>
/// <param name="Size">The side in texels.</param>
/// <param name="Colour">The colours, sRGB; black where nothing lies.</param>
/// <param name="Normals">The normal map: green points up the picture, for tangents as <see cref="MikkTangents"/> gives them.</param>
/// <param name="Mask">Grey: white where a face or the margin round it lies, else black.</param>
[Experimental("DRMODEL001")]
public sealed record BakedPictures(
    int Size,
    ReadOnlyMemory<byte> Colour,
    ReadOnlyMemory<byte> Normals,
    ReadOnlyMemory<byte> Mask
);

/// <summary>
/// Takes the colours and the shape of one mesh over to the pictures of another that lies on the same place, such as the same
/// thing with fewer triangles.
/// </summary>
[Experimental("DRMODEL001")]
public static class SurfaceBake
{
    /// <summary>The widest margin, in texels.</summary>
    internal const int LargestMargin = 64;

    /// <summary>The longest side of the pictures, in texels, whatever the limits say.</summary>
    internal const int LargestSize = 16_384;

    // The rows of texels one thread does at a time.
    private const int BandRows = 16;

    // So many faces seen from behind are passed over before the nearest one is taken.
    private const int MostPassed = 32;

    // How far from its corner, as a share of the way to the face's middle, a face asks the source which way it faces there: on
    // the corner itself an edge of the source would give the way of either side.
    private const float Beside = 0.05f;

    // The least cosine between that way and the mesh's own; what is farther off belongs to another wall.
    private const float Alike = 0.5f;

    // The least cosine between the normals of two corners of a point that belong to one side: 45 degrees.
    private const float SameSide = 0.707f;

    // Where in a texel its four samples lie: no two in one row or column of a grid of eight.
    private static readonly Vector2[] Spots =
    [
        new(0.375f, 0.125f),
        new(0.875f, 0.375f),
        new(0.125f, 0.625f),
        new(0.625f, 0.875f),
    ];

    /// <summary>Makes the pictures of a mesh.</summary>
    /// <param name="mesh">The mesh, with a UV layer; what of it lies outside 0 to 1 gets nothing.</param>
    /// <param name="source">The mesh to take colours and shape from. How metallic it is does not count.</param>
    /// <param name="step">The size, the margin and how far to look; its <see cref="BakeStep.From"/> is not looked at.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The pictures. The same meshes give the same bytes.</returns>
    /// <exception cref="ArgumentException">The mesh has no UV layer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is not 1 to 16,384 or the margin not 0 to 64.</exception>
    /// <exception cref="ModelLimitExceededException">
    /// The source's pictures have more pixels together than <see cref="PolygonLimits.MaxPicturePixels"/> allows by default.
    /// </exception>
    /// <exception cref="MalformedFileException">A picture of the source cannot be decoded, or it has no surface.</exception>
    public static BakedPictures Of(
        PolygonMesh mesh,
        PolygonMesh source,
        BakeStep step,
        CancellationToken cancellationToken = default
    ) => Of(mesh, source, step, Environment.ProcessorCount, cancellationToken);

    internal static BakedPictures Of(
        PolygonMesh mesh,
        PolygonMesh source,
        BakeStep step,
        int threads,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(step);
        CheckStep(step);
        mesh.Check();
        source.Check();
        source.CheckPictures(cancellationToken: cancellationToken);
        if (mesh.Uvs.Count == 0)
            throw new ArgumentException("The mesh has no UV layer to bake on.", nameof(mesh));
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken };
        return Of(mesh, new Source(source, cancellationToken), step, options);
    }

    /// <summary>
    /// Makes the pictures of a mesh. Without normals it first gets the source's: at each point the mean of what its faces see
    /// of the source beside their corners, so that irregular triangles do not bend them, and one for each side of an edge.
    /// </summary>
    internal static (PolygonMesh Mesh, BakedPictures Pictures) Dressed(
        PolygonMesh mesh,
        PolygonMesh source,
        BakeStep step,
        CancellationToken cancellationToken
    )
    {
        CheckStep(step);
        mesh.Check();
        source.Check();
        var from = new Source(source, cancellationToken);
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        if (mesh.Normals.Length == 0)
            mesh = mesh.With(normals: NormalsFrom(mesh, from, step, options));
        return (mesh, Of(mesh, from, step, options));
    }

    private static void CheckStep(BakeStep step)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Size, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Size, LargestSize, nameof(step));
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Margin, 0, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Margin, LargestMargin, nameof(step));
    }

    private static BakedPictures Of(PolygonMesh mesh, Source from, BakeStep step, ParallelOptions options)
    {
        CancellationToken cancellationToken = options.CancellationToken;
        var sheet = new Sheet(mesh, step.Size, cancellationToken);
        float largest = mesh.Largest();
        (float above, float below) = (step.Out * largest, step.In * largest);

        int size = step.Size;
        byte[] colours = new byte[size * size * 3];
        byte[] normals = new byte[size * size * 3];
        bool[] covered = new bool[size * size];
        List<int>[] bands = sheet.Bands(BandRows, cancellationToken);
        Parallel.For(
            0,
            bands.Length,
            options,
            band =>
            {
                int first = band * BandRows;
                int[] owners = sheet.Owners(bands[band], first, Math.Min(BandRows, size - first), cancellationToken);
                for (int texel = 0; texel < owners.Length / Spots.Length; texel++)
                {
                    if ((texel & 0xFF) == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    int at = (first * size) + texel;
                    Bake(owners.AsSpan(texel * Spots.Length, Spots.Length), at % size, at / size, at);
                }
            }
        );
        Grow(colours, normals, covered, size, step.Margin, options);

        byte[] mask = new byte[covered.Length];
        for (int at = 0; at < mask.Length; at++)
        {
            mask[at] = covered[at] ? (byte)255 : (byte)0;
            if (!covered[at])
                Put(normals, at, Vector3.UnitZ);
        }

        return new BakedPictures(
            size,
            Encode(colours, size, PixelFormat.Rgb8, cancellationToken),
            Encode(normals, size, PixelFormat.Rgb8, cancellationToken),
            Encode(mask, size, PixelFormat.Gray8, cancellationToken)
        );

        void Bake(ReadOnlySpan<int> owners, int x, int y, int at)
        {
            (Vector3 colour, Vector3 normal, int count) = (default, default, 0);
            for (int spot = 0; spot < owners.Length; spot++)
            {
                if (owners[spot] < 0)
                    continue;
                Place place = sheet.At(owners[spot], new Vector2(x, y) + Spots[spot]);
                (Vector3 its, Vector3 faces) = from.Look(place.Position, place.Normal, above, below);
                colour += its;
                normal += place.Seen(faces);
                count++;
            }

            if (count == 0)
                return;
            covered[at] = true;
            colour /= count;
            for (int channel = 0; channel < 3; channel++)
                colours[(at * 3) + channel] = SrgbEncoding.Encode(colour[channel]);
            Put(normals, at, EditTools.SafeNormalize(normal, Vector3.UnitZ));
        }
    }

    /// <summary>Widens what is covered by a texel to all eight sides, as often as asked, with the mean of what lies beside.</summary>
    private static void Grow(byte[] colours, byte[] normals, bool[] covered, int size, int margin, ParallelOptions options)
    {
        for (int pass = 0; pass < margin; pass++)
        {
            bool[] before = [.. covered];
            Parallel.For(
                0,
                size,
                options,
                y =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        int at = (y * size) + x;
                        if (before[at])
                            continue;
                        (Vector3 colour, Vector3 normal, int count) = (default, default, 0);
                        for (int v = Math.Max(0, y - 1); v <= Math.Min(size - 1, y + 1); v++)
                        for (int u = Math.Max(0, x - 1); u <= Math.Min(size - 1, x + 1); u++)
                        {
                            int beside = (v * size) + u;
                            if (!before[beside])
                                continue;
                            colour += new Vector3(
                                SrgbEncoding.Decode(colours[beside * 3]),
                                SrgbEncoding.Decode(colours[(beside * 3) + 1]),
                                SrgbEncoding.Decode(colours[(beside * 3) + 2])
                            );
                            normal +=
                                new Vector3(normals[beside * 3], normals[(beside * 3) + 1], normals[(beside * 3) + 2])
                                - new Vector3(127.5f);
                            count++;
                        }

                        if (count == 0)
                            continue;
                        covered[at] = true;
                        for (int channel = 0; channel < 3; channel++)
                            colours[(at * 3) + channel] = SrgbEncoding.Encode(colour[channel] / count);
                        Put(normals, at, EditTools.SafeNormalize(normal, Vector3.UnitZ));
                    }
                }
            );
        }
    }

    private static void Put(byte[] normals, int at, Vector3 normal)
    {
        for (int channel = 0; channel < 3; channel++)
            normals[(at * 3) + channel] = (byte)MathF.Round(Math.Clamp((normal[channel] + 1) / 2, 0, 1) * 255);
    }

    private static byte[] Encode(byte[] texels, int size, PixelFormat format, CancellationToken cancellationToken)
    {
        using PixelBuffer picture = PixelBuffer.Wrap(texels, size, size, format, texels.Length / size);
        using var png = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], png, new EncoderOptions(), cancellationToken);
        return png.ToArray();
    }

    /// <summary>A place on the mesh, and the three directions its normal map is read by, as they come between the corners.</summary>
    private readonly record struct Place(Vector3 Position, Vector3 Normal, Vector3 AlongU, Vector3 AlongV, Vector3 Out)
    {
        /// <summary>
        /// A direction as the normal map holds it: what an engine makes of it with these three directions is the direction
        /// again. One that points into the mesh lies flat on it.
        /// </summary>
        public Vector3 Seen(Vector3 direction)
        {
            Vector3 acrossU = Vector3.Cross(AlongV, Out);
            float size = Vector3.Dot(AlongU, acrossU);
            if (MathF.Abs(size) < 1e-12f)
                return Vector3.UnitZ;
            var seen = new Vector3(
                Vector3.Dot(direction, acrossU) / size,
                Vector3.Dot(direction, Vector3.Cross(Out, AlongU)) / size,
                MathF.Max(0, Vector3.Dot(direction, Vector3.Cross(AlongU, AlongV)) / size)
            );
            return EditTools.SafeNormalize(seen, Vector3.UnitZ);
        }
    }

    /// <summary>The corners of a mesh, three a triangle.</summary>
    private sealed class Triangles
    {
        private readonly PolygonMesh _mesh;
        private readonly CancellationToken _cancellation;
        private readonly Dictionary<int, Vector2[]> _uvs = [];
        private readonly Dictionary<int, Vector4[]> _tangents = [];

        public Triangles(PolygonMesh mesh, CancellationToken cancellationToken)
        {
            (_mesh, _cancellation) = (mesh, cancellationToken);
            (List<int> cut, List<int> faceOf) = PolygonMesh.Triangles(mesh, cancellationToken);
            Corners = [.. cut];
            Materials = [.. faceOf.Select(mesh.MaterialOf)];
            Positions = Array.ConvertAll(Corners, corner => mesh.Points.Span[mesh.Corners.Span[corner]]);
            ReadOnlyMemory<Vector3> normals = mesh.Normals.Length == 0 ? NormalsOf(mesh, cancellationToken) : mesh.Normals;
            Normals = Array.ConvertAll(Corners, corner => normals.Span[corner]);
        }

        public int[] Corners { get; }

        public int[] Materials { get; }

        public Vector3[] Positions { get; }

        public Vector3[] Normals { get; }

        /// <summary>The UVs of a layer; made once, however many materials ask.</summary>
        public Vector2[] UvsOf(int layer)
        {
            if (!_uvs.TryGetValue(layer, out Vector2[]? uvs))
                _uvs[layer] = uvs = Array.ConvertAll(Corners, corner => _mesh.Uvs[layer].Values.Span[corner]);
            return uvs;
        }

        /// <summary>The tangents for the UVs of a layer; made once too.</summary>
        public Vector4[] TangentsOf(int layer)
        {
            if (!_tangents.TryGetValue(layer, out Vector4[]? tangents))
                _tangents[layer] = tangents = MikkTangents.Of(Positions, Normals, UvsOf(layer), _cancellation);
            return tangents;
        }
    }

    /// <summary>The mesh that gets the pictures, as it lies on them.</summary>
    private sealed class Sheet
    {
        private const float FarthestWeight = 1e6f;

        private readonly int _size;
        private readonly Triangles _of;
        private readonly Vector2[] _texels;
        private readonly Vector4[] _tangents;

        public Sheet(PolygonMesh mesh, int size, CancellationToken cancellationToken)
        {
            _size = size;
            _of = new Triangles(mesh, cancellationToken);
            _tangents = _of.TangentsOf(0);
            _texels = Array.ConvertAll(_of.UvsOf(0), uv => new Vector2(uv.X, 1 - uv.Y) * size);
        }

        /// <summary>For each so many rows the triangles that may lie there.</summary>
        public List<int>[] Bands(int rows, CancellationToken cancellationToken)
        {
            var bands = new List<int>[(_size + rows - 1) / rows];
            for (int band = 0; band < bands.Length; band++)
                bands[band] = [];
            for (int triangle = 0; triangle < _texels.Length / 3; triangle++)
            {
                if ((triangle & 0xFFF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                (Vector2 low, Vector2 high) = Box(triangle);
                if (!(high.Y >= 0 && low.Y < _size && high.X >= 0 && low.X < _size))
                    continue;
                for (int band = (int)MathF.Max(low.Y, 0) / rows; band <= (int)MathF.Min(high.Y, _size - 1) / rows; band++)
                    bands[band].Add(triangle);
            }

            return bands;
        }

        /// <summary>For each sample of the texels of some rows the first triangle it lies in, or -1.</summary>
        public int[] Owners(List<int> triangles, int first, int rows, CancellationToken cancellationToken)
        {
            int[] owners = new int[rows * _size * Spots.Length];
            Array.Fill(owners, -1);
            foreach (int triangle in triangles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (Vector2 low, Vector2 high) = Box(triangle);
                (int left, int right) = ((int)MathF.Max(low.X, 0), (int)MathF.Min(high.X, _size - 1));
                (int top, int bottom) = ((int)MathF.Max(low.Y, first), (int)MathF.Min(high.Y, first + rows - 1));
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                for (int spot = 0; spot < Spots.Length; spot++)
                {
                    int at = ((((y - first) * _size) + x) * Spots.Length) + spot;
                    if (owners[at] < 0 && Weights(triangle, new Vector2(x, y) + Spots[spot]) is { X: >= 0, Y: >= 0, Z: >= 0 })
                        owners[at] = triangle;
                }
            }

            return owners;
        }

        public Place At(int triangle, Vector2 texel)
        {
            Vector3 weights = Weights(triangle, texel);
            Vector3 far = Vector3.Abs(weights);
            // A sliver has next to no area on the sheet, and its weights there may be no numbers.
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= FarthestWeight))
                weights = new Vector3(1 / 3f);
            int a = triangle * 3;
            Vector3 normal = Between(_of.Normals, a, weights);
            Vector4 tangent = (_tangents[a] * weights.X) + (_tangents[a + 1] * weights.Y) + (_tangents[a + 2] * weights.Z);
            var alongU = new Vector3(tangent.X, tangent.Y, tangent.Z);
            // All three corners of a triangle have one side.
            Vector3 alongV = Vector3.Cross(normal, alongU) * _tangents[a].W;
            Vector3 flat = Vector3.Cross(_of.Positions[a + 1] - _of.Positions[a], _of.Positions[a + 2] - _of.Positions[a]);
            Vector3 way = EditTools.SafeNormalize(normal, EditTools.SafeNormalize(flat, Vector3.UnitZ));
            return new Place(Between(_of.Positions, a, weights), way, alongU, alongV, normal);
        }

        private Vector3 Weights(int triangle, Vector2 at)
        {
            (Vector2 a, Vector2 b, Vector2 c) = (_texels[triangle * 3], _texels[(triangle * 3) + 1], _texels[(triangle * 3) + 2]);
            float area = Cross(b - a, c - a);
            return new Vector3(Cross(c - b, at - b), Cross(a - c, at - c), Cross(b - a, at - a)) / area;
        }

        private (Vector2 Low, Vector2 High) Box(int triangle)
        {
            (Vector2 a, Vector2 b, Vector2 c) = (_texels[triangle * 3], _texels[(triangle * 3) + 1], _texels[(triangle * 3) + 2]);
            return (Vector2.Min(a, Vector2.Min(b, c)), Vector2.Max(a, Vector2.Max(b, c)));
        }

        private static float Cross(Vector2 a, Vector2 b) => (a.X * b.Y) - (a.Y * b.X);
    }

    /// <summary>The mesh the pictures are taken from.</summary>
    private sealed class Source
    {
        private readonly Triangles _of;
        private readonly MeshSurfaceIndex _index;
        private readonly Skin[] _skins;

        // The colours of the first layer, which the renderer too lays over those of the materials; none when there is none.
        private readonly Vector3[] _colours;

        public Source(PolygonMesh mesh, CancellationToken cancellationToken)
        {
            _of = new Triangles(mesh, cancellationToken);
            _colours =
                mesh.Colours.Count == 0
                    ? []
                    : Array.ConvertAll(_of.Corners, corner => mesh.Colours[0].Values.Span[corner].AsVector3());
            uint[] points = Array.ConvertAll(_of.Corners, corner => (uint)mesh.Corners.Span[corner]);
            _index = MeshSurfaceIndex.Build(mesh.Points, points);
            if (_index.TriangleCount == 0)
                throw new MalformedFileException("the mesh to bake from has no surface");
            var used = new HashSet<int>(_of.Materials);
            var pictures = new Dictionary<(ReadOnlyMemory<byte> Data, bool Srgb), SoftwareTexture>();
            _skins =
            [
                .. mesh.Materials.Select(
                    (material, i) => used.Contains(i) ? new Skin(mesh, material, _of, pictures, cancellationToken) : default
                ),
            ];
        }

        /// <summary>
        /// The colour, linear, and the normal at the first face towards a place that a ray from outside meets, or else at the
        /// nearest one, which should face the same way.
        /// </summary>
        public (Vector3 Colour, Vector3 Normal) Look(Vector3 place, Vector3 normal, float above, float below)
        {
            SurfaceHit hit = Near(place, normal, above, below);
            int a = hit.Triangle * 3;
            Vector3 own = Facing(hit);
            Skin skin = _skins[_of.Materials[hit.Triangle]];
            Vector3 colour = skin.Colour(a, hit.Barycentric);
            if (_colours.Length > 0)
                colour *= Between(_colours, a, hit.Barycentric);
            return (colour, skin.Normal(a, hit.Barycentric, own));
        }

        /// <summary>The normal alone, as the corners have it, without the normal map.</summary>
        public Vector3 Facing(Vector3 place, Vector3 normal, float above, float below) =>
            Facing(Near(place, normal, above, below));

        private Vector3 Facing(SurfaceHit hit) =>
            EditTools.SafeNormalize(Between(_of.Normals, hit.Triangle * 3, hit.Barycentric), hit.Normal);

        private SurfaceHit Near(Vector3 place, Vector3 normal, float above, float below) =>
            Ray(place, normal, above, below)
            ?? _index.Closest(place, MathF.Max(above, below), triangle => Vector3.Dot(Flat(triangle), normal) > 0)
            ?? _index.Closest(place)!.Value;

        private SurfaceHit? Ray(Vector3 place, Vector3 normal, float above, float below)
        {
            Vector3 from = place + (normal * above);
            float left = above + below;
            float past = left * 1e-4f;
            for (int passed = 0; passed < MostPassed && left > 0; passed++)
            {
                if (_index.Raycast(from, -normal, left) is not SurfaceHit hit)
                    return null;
                if (Vector3.Dot(hit.Normal, normal) > 0)
                    return hit;
                from = hit.Position - (normal * past);
                left -= hit.Distance + past;
            }

            return null;
        }

        private Vector3 Flat(int triangle)
        {
            ReadOnlySpan<Vector3> corners = _of.Positions.AsSpan(triangle * 3, 3);
            return Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]);
        }
    }

    /// <summary>A material of the source, its pictures decoded.</summary>
    private readonly struct Skin
    {
        private readonly Vector3 _tint;
        private readonly Vector2[] _colourUvs = [];
        private readonly SoftwareTexture? _colour;
        private readonly TextureSampler _colourSampler = TextureSampler.Default;
        private readonly Vector2[] _normalUvs = [];
        private readonly Vector3[] _normals = [];
        private readonly Vector4[] _tangents = [];
        private readonly SoftwareTexture? _normal;
        private readonly TextureSampler _normalSampler = TextureSampler.Default;
        private readonly float _strength;

        public Skin(
            PolygonMesh mesh,
            PolygonMaterial material,
            Triangles of,
            Dictionary<(ReadOnlyMemory<byte> Data, bool Srgb), SoftwareTexture> pictures,
            CancellationToken cancellationToken
        )
        {
            _tint = material.Colour;
            if (material.ColourPicture is PolygonPicture colour && colour.Layer < mesh.Uvs.Count)
            {
                _colourUvs = of.UvsOf(colour.Layer);
                _colour = Decoded(colour, srgb: true);
                _colourSampler = colour.Sampler;
            }

            if (material.NormalPicture is PolygonPicture bumps && bumps.Layer < mesh.Uvs.Count)
            {
                _normalUvs = of.UvsOf(bumps.Layer);
                _normals = of.Normals;
                _tangents = of.TangentsOf(bumps.Layer);
                _normal = Decoded(bumps, srgb: false);
                _normalSampler = bumps.Sampler;
                _strength = bumps.Strength;
            }

            // Many materials share a picture, and it is large once it is open.
            SoftwareTexture Decoded(PolygonPicture picture, bool srgb)
            {
                if (!pictures.TryGetValue((picture.Data, srgb), out SoftwareTexture? texture))
                    pictures[(picture.Data, srgb)] = texture = Decode(picture, material.Name, srgb, cancellationToken);
                return texture;
            }
        }

        public Vector3 Colour(int a, Vector3 weights)
        {
            if (_colour is null)
                return _tint;
            Vector4 texel = Read(_colour, _colourUvs, a, weights, _colourSampler);
            return _tint * new Vector3(texel.X, texel.Y, texel.Z);
        }

        public Vector3 Normal(int a, Vector3 weights, Vector3 own)
        {
            if (_normal is null)
                return own;
            Vector4 texel = Read(_normal, _normalUvs, a, weights, _normalSampler);
            Vector4 tangent = (_tangents[a] * weights.X) + (_tangents[a + 1] * weights.Y) + (_tangents[a + 2] * weights.Z);
            Vector3 normal = Between(_normals, a, weights);
            var alongU = new Vector3(tangent.X, tangent.Y, tangent.Z);
            Vector3 alongV = Vector3.Cross(normal, alongU) * _tangents[a].W;
            Vector3 lean = (new Vector3(texel.X, texel.Y, texel.Z) * 2) - Vector3.One;
            return EditTools.SafeNormalize(
                (alongU * lean.X * _strength) + (alongV * lean.Y * _strength) + (normal * lean.Z),
                own
            );
        }

        private static Vector4 Read(SoftwareTexture texture, Vector2[] uvs, int a, Vector3 weights, TextureSampler sampler)
        {
            Vector2 uv = (uvs[a] * weights.X) + (uvs[a + 1] * weights.Y) + (uvs[a + 2] * weights.Z);
            return texture.Sample(new Vector2(uv.X, 1 - uv.Y), default, default, sampler);
        }

        private static SoftwareTexture Decode(
            PolygonPicture picture,
            string material,
            bool srgb,
            CancellationToken cancellationToken
        )
        {
            try
            {
                using PixelBuffer pixels = picture.Open(cancellationToken);
                return SoftwareTexture.Create(pixels, srgb, cancellationToken);
            }
            catch (Exception error) when (error is ImagingException or InvalidDataException or EndOfStreamException)
            {
                throw new MalformedFileException(
                    $"a picture of the material '{material}' cannot be read: {error.Message}",
                    error
                );
            }
        }
    }

    private static Vector3[] NormalsFrom(PolygonMesh mesh, Source from, BakeStep step, ParallelOptions options)
    {
        Vector3[] own = NormalsOf(mesh, options.CancellationToken);
        int[] corners = mesh.Corners.ToArray();
        int[] sizes = mesh.Sizes.ToArray();
        int[] firsts = new int[sizes.Length];
        for (int face = 1; face < sizes.Length; face++)
            firsts[face] = firsts[face - 1] + sizes[face - 1];
        float largest = mesh.Largest();
        (float above, float below) = (step.Out * largest, step.In * largest);
        var seen = new Vector3[corners.Length];
        Parallel.For(
            0,
            sizes.Length,
            options,
            face =>
            {
                ReadOnlySpan<Vector3> points = mesh.Points.Span;
                Vector3 middle = default;
                for (int corner = firsts[face]; corner < firsts[face] + sizes[face]; corner++)
                    middle += points[corners[corner]] / sizes[face];
                for (int corner = firsts[face]; corner < firsts[face] + sizes[face]; corner++)
                    seen[corner] = from.Facing(Vector3.Lerp(points[corners[corner]], middle, Beside), own[corner], above, below);
            }
        );
        for (int corner = 0; corner < seen.Length; corner++)
        {
            if (Vector3.Dot(seen[corner], own[corner]) < Alike)
                seen[corner] = own[corner];
        }

        return Evened(seen, corners, options.CancellationToken);
    }

    /// <summary>
    /// Gives the corners of a point one normal, or where the source has an edge there one for each side: corners belong to one
    /// side when their normals are near each other, or a third's lies between.
    /// </summary>
    private static Vector3[] Evened(Vector3[] seen, int[] corners, CancellationToken cancellationToken)
    {
        int[] order = [.. Enumerable.Range(0, corners.Length)];
        Array.Sort(Array.ConvertAll(order, corner => ((long)corners[corner] << 32) | (uint)corner), order);
        var made = new Vector3[seen.Length];
        var side = new List<int>();
        for (int first = 0, last; first < order.Length; first = last)
        {
            if ((first & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            for (last = first + 1; last < order.Length && corners[order[last]] == corners[order[first]]; )
                last++;
            Span<int> left = order.AsSpan(first, last - first);
            while (!left.IsEmpty)
            {
                side.Clear();
                side.Add(left[0]);
                left = left[1..];
                for (int at = 0; at < side.Count; at++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (int other = left.Length - 1; other >= 0; other--)
                    {
                        if (Vector3.Dot(seen[side[at]], seen[left[other]]) < SameSide)
                            continue;
                        side.Add(left[other]);
                        left[other] = left[0];
                        left = left[1..];
                    }
                }

                Vector3 sum = default;
                foreach (int corner in side)
                    sum += seen[corner];
                foreach (int corner in side)
                    made[corner] = EditTools.SafeNormalize(sum, seen[corner]);
            }
        }

        return made;
    }

    private static Vector3 Between(Vector3[] values, int a, Vector3 weights) =>
        (values[a] * weights.X) + (values[a + 1] * weights.Y) + (values[a + 2] * weights.Z);

    /// <summary>A normal for each corner of a mesh that has none: its point's, or its face's where those cancel out.</summary>
    internal static Vector3[] NormalsOf(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        Vector3[] points = NormalSmoothing.ByPoint(mesh, cancellationToken);
        Vector3[] normals = Array.ConvertAll(mesh.Corners.ToArray(), point => points[point]);
        NormalSmoothing.ForCornersWithout(
            mesh,
            corner => normals[corner] == default,
            (corner, normal) => normals[corner] = normal,
            cancellationToken
        );
        return normals;
    }
}
