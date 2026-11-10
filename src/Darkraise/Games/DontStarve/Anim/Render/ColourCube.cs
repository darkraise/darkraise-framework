namespace Darkraise.Games.DontStarve.Anim.Render;

using Darkraise.Games.DontStarve.Formats;

/// <summary>A 32³ colour lookup stored as a 1024×32 texture (x = r + 32·b, y = g), applied trilinearly to straight
/// colour as the reference shader's apply_colour_cube does.</summary>
public sealed class ColourCube
{
    private const int N = 32;
    private readonly float[] table;

    private ColourCube(float[] table) => this.table = table;

    public static ColourCube FromKtex(KtexFile file)
    {
        if (file.Mips.Count == 0 || file.Mips[0].Width != N * N || file.Mips[0].Height != N)
            throw new ArgumentException("A colour cube is a 1024×32 texture.", nameof(file));
        var px = file.Decode(0, KtexAlpha.Straight);
        var table = new float[N * N * N * 3];
        for (int g = 0; g < N; g++)
        for (int b = 0; b < N; b++)
        for (int r = 0; r < N; r++)
        {
            int src = (g * N * N + b * N + r) * 4,
                dst = ((b * N + g) * N + r) * 3;
            table[dst] = px[src] / 255f;
            table[dst + 1] = px[src + 1] / 255f;
            table[dst + 2] = px[src + 2] / 255f;
        }
        return new ColourCube(table);
    }

    public void Apply(byte[] bgraPremultiplied)
    {
        for (int i = 0; i + 3 < bgraPremultiplied.Length; i += 4)
        {
            int a = bgraPremultiplied[i + 3];
            if (a == 0)
                continue;
            float fa = a / 255f;
            float r = Math.Clamp(bgraPremultiplied[i + 2] / 255f / fa, 0, 1);
            float g = Math.Clamp(bgraPremultiplied[i + 1] / 255f / fa, 0, 1);
            float b = Math.Clamp(bgraPremultiplied[i] / 255f / fa, 0, 1);
            Lookup(r, g, b, out float mr, out float mg, out float mb);
            bgraPremultiplied[i + 2] = (byte)Math.Clamp((int)MathF.Round(mr * fa * 255f), 0, a);
            bgraPremultiplied[i + 1] = (byte)Math.Clamp((int)MathF.Round(mg * fa * 255f), 0, a);
            bgraPremultiplied[i] = (byte)Math.Clamp((int)MathF.Round(mb * fa * 255f), 0, a);
        }
    }

    private void Lookup(float r, float g, float b, out float or, out float og, out float ob)
    {
        float x = r * (N - 1),
            y = g * (N - 1),
            z = b * (N - 1);
        int x0 = (int)x,
            y0 = (int)y,
            z0 = (int)z;
        int x1 = Math.Min(x0 + 1, N - 1),
            y1 = Math.Min(y0 + 1, N - 1),
            z1 = Math.Min(z0 + 1, N - 1);
        float fx = x - x0,
            fy = y - y0,
            fz = z - z0;
        or = og = ob = 0;
        foreach (var (xi, wx) in new[] { (x0, 1 - fx), (x1, fx) })
        foreach (var (yi, wy) in new[] { (y0, 1 - fy), (y1, fy) })
        foreach (var (zi, wz) in new[] { (z0, 1 - fz), (z1, fz) })
        {
            float w = wx * wy * wz;
            int t = ((zi * N + yi) * N + xi) * 3;
            or += table[t] * w;
            og += table[t + 1] * w;
            ob += table[t + 2] * w;
        }
    }
}
