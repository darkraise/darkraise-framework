using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Textures;

/// <summary>Which way the green channel of a tangent-space normal map points.</summary>
public enum NormalMapConvention
{
    /// <summary>Green points up the image (+Y): OpenGL, glTF, Unity, Blender.</summary>
    OpenGL,

    /// <summary>Green points down the image (−Y): DirectX, Unreal Engine.</summary>
    DirectX,
}

/// <summary>
/// Tangent-space normal map tools. A normal is stored as colour = vector × 0.5 + 0.5, red X, green Y and blue Z; alpha
/// passes through. Every method returns a new buffer that the caller disposes.
/// </summary>
public static class NormalMaps
{
    private const int C = TexturePixels.Channels;

    /// <summary>
    /// Makes a normal map from a height map with the Sobel operator. The height of a pixel is its luminance, 0 to 1
    /// (white is high); the slope is the raw Sobel response times <paramref name="strength"/>.
    /// </summary>
    /// <param name="height">The height map, in any interleaved gray or RGB format.</param>
    /// <param name="strength">The slope multiplier; larger is bumpier, negative inverts the relief.</param>
    /// <param name="wrap">Whether pixels past an edge are read from the opposite edge (a tiling texture) and not the edge.</param>
    /// <param name="convention">Which way green points.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>An opaque <see cref="PixelFormat.Rgba8"/> normal map of the same size.</returns>
    /// <exception cref="ArgumentException"><paramref name="strength"/> is not finite.</exception>
    public static PixelBuffer FromHeight(
        PixelBuffer height,
        float strength = 1f,
        bool wrap = true,
        NormalMapConvention convention = NormalMapConvention.OpenGL,
        CancellationToken cancellationToken = default
    )
    {
        TexturePixels.CheckReadable(height, nameof(height));
        if (!float.IsFinite(strength))
            throw new ArgumentException("The strength must be finite.", nameof(strength));
        int w = height.Width;
        int h = height.Height;
        float[] heights = new float[w * h];
        TexturePixels.Rows(
            w,
            h,
            y =>
            {
                float[] row = System.Buffers.ArrayPool<float>.Shared.Rent(w * C);
                try
                {
                    TexturePixels.ReadRow(height, y, row);
                    for (int x = 0; x < w; x++)
                        heights[(y * w) + x] = TexturePixels.Luminance(row[x * C], row[(x * C) + 1], row[(x * C) + 2]);
                }
                finally
                {
                    System.Buffers.ArrayPool<float>.Shared.Return(row);
                }
            },
            cancellationToken
        );

        float green = convention == NormalMapConvention.OpenGL ? 1f : -1f;
        PixelBuffer result = PixelBuffer.Allocate(w, h, PixelFormat.Rgba8);
        try
        {
            TexturePixels.Rows(
                w,
                h,
                y =>
                {
                    int up = Edge(y - 1, h, wrap) * w;
                    int mid = y * w;
                    int down = Edge(y + 1, h, wrap) * w;
                    Span<byte> row = result.GetRow(0, y);
                    for (int x = 0; x < w; x++)
                    {
                        int l = Edge(x - 1, w, wrap);
                        int r = Edge(x + 1, w, wrap);
                        // Differences first, so that a flat area gives exactly 0 and not a rounding residue.
                        float dx =
                            (heights[up + r] - heights[up + l])
                            + (2f * (heights[mid + r] - heights[mid + l]))
                            + (heights[down + r] - heights[down + l]);
                        float dy =
                            (heights[down + l] - heights[up + l])
                            + (2f * (heights[down + x] - heights[up + x]))
                            + (heights[down + r] - heights[up + r]);
                        // The surface rises along +dx and, down the image, along +dy; the normal leans away from the rise.
                        float nx = -dx * strength;
                        float ny = dy * strength * green;
                        float nz = 1f;
                        NormalizeVector(ref nx, ref ny, ref nz);
                        row[x * 4] = TexturePixels.ToByte((nx * 0.5f) + 0.5f);
                        row[(x * 4) + 1] = TexturePixels.ToByte((ny * 0.5f) + 0.5f);
                        row[(x * 4) + 2] = TexturePixels.ToByte((nz * 0.5f) + 0.5f);
                        row[(x * 4) + 3] = 255;
                    }
                },
                cancellationToken
            );
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>Scales every normal to unit length; a zero vector becomes straight up (0, 0, 1).</summary>
    /// <param name="normalMap">The normal map.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The renormalised map, in the source's format.</returns>
    public static PixelBuffer Renormalize(PixelBuffer normalMap, CancellationToken cancellationToken = default) =>
        TexturePixels.Map(
            normalMap,
            (row, _) =>
            {
                for (int i = 0; i < row.Length; i += C)
                {
                    float x = (row[i] * 2f) - 1f;
                    float y = (row[i + 1] * 2f) - 1f;
                    float z = (row[i + 2] * 2f) - 1f;
                    NormalizeVector(ref x, ref y, ref z);
                    Store(row, i, x, y, z);
                }
            },
            cancellationToken
        );

    /// <summary>Inverts the green channel, which converts between the OpenGL and DirectX conventions.</summary>
    /// <param name="normalMap">The normal map.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The flipped map, in the source's format.</returns>
    public static PixelBuffer FlipGreen(PixelBuffer normalMap, CancellationToken cancellationToken = default) =>
        TexturePixels.Map(
            normalMap,
            (row, _) =>
            {
                for (int i = 1; i < row.Length; i += C)
                    row[i] = 1f - row[i];
            },
            cancellationToken
        );

    /// <summary>
    /// Rebuilds the blue (Z) channel of a two-channel normal map, such as a decoded BC5 texture, from red and green:
    /// z = sqrt(1 − x² − y²), never negative.
    /// </summary>
    /// <param name="twoChannel">The map whose red and green hold X and Y.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The full normal map, in the source's format.</returns>
    public static PixelBuffer ReconstructZ(PixelBuffer twoChannel, CancellationToken cancellationToken = default) =>
        TexturePixels.Map(
            twoChannel,
            (row, _) =>
            {
                for (int i = 0; i < row.Length; i += C)
                {
                    float x = (row[i] * 2f) - 1f;
                    float y = (row[i + 1] * 2f) - 1f;
                    float z = MathF.Sqrt(MathF.Max(0f, 1f - (x * x) - (y * y)));
                    row[i + 2] = (z * 0.5f) + 0.5f;
                }
            },
            cancellationToken
        );

    /// <summary>
    /// Lays a detail normal map over a base one with reoriented normal mapping, which rotates the detail onto the base
    /// surface and so keeps the strength of both. A detail map smaller than the base tiles across it.
    /// </summary>
    /// <param name="baseMap">The base normal map; its size, format and alpha are the result's.</param>
    /// <param name="detail">The detail normal map, in the same green convention.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The combined map, in the base's format.</returns>
    public static PixelBuffer Blend(PixelBuffer baseMap, PixelBuffer detail, CancellationToken cancellationToken = default)
    {
        TexturePixels.CheckReadable(baseMap, nameof(baseMap));
        TexturePixels.CheckReadable(detail, nameof(detail));
        int detailWidth = detail.Width;
        int detailHeight = detail.Height;
        float[] over = TexturePixels.ReadAll(detail, cancellationToken);
        return TexturePixels.Map(
            baseMap,
            (row, y) =>
            {
                int detailRow = (y % detailHeight) * detailWidth;
                for (int i = 0, x = 0; i < row.Length; i += C, x++)
                {
                    int d = (detailRow + (x % detailWidth)) * C;
                    float tx = (row[i] * 2f) - 1f;
                    float ty = (row[i + 1] * 2f) - 1f;
                    float tz = row[i + 2] * 2f;
                    float ux = 1f - (over[d] * 2f);
                    float uy = 1f - (over[d + 1] * 2f);
                    float uz = (over[d + 2] * 2f) - 1f;
                    float scale = ((tx * ux) + (ty * uy) + (tz * uz)) / MathF.Max(tz, 1e-6f);
                    float nx = (tx * scale) - ux;
                    float ny = (ty * scale) - uy;
                    float nz = (tz * scale) - uz;
                    NormalizeVector(ref nx, ref ny, ref nz);
                    Store(row, i, nx, ny, nz);
                }
            },
            cancellationToken
        );
    }

    internal static void NormalizeVector(ref float x, ref float y, ref float z)
    {
        float length = MathF.Sqrt((x * x) + (y * y) + (z * z));
        if (!(length > 1e-12f))
        {
            x = 0f;
            y = 0f;
            z = 1f;
            return;
        }
        float inverse = 1f / length;
        x *= inverse;
        y *= inverse;
        z *= inverse;
    }

    private static void Store(Span<float> row, int i, float x, float y, float z)
    {
        row[i] = (x * 0.5f) + 0.5f;
        row[i + 1] = (y * 0.5f) + 0.5f;
        row[i + 2] = (z * 0.5f) + 0.5f;
    }

    private static int Edge(int value, int size, bool wrap) =>
        wrap ? TexturePixels.Wrap(value, size) : Math.Clamp(value, 0, size - 1);
}
