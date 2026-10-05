using System.Runtime.InteropServices;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// FR-DEV-02 (doc 15 pipeline steps 5-6, "Stage + chain goldens"): self-basis chain goldens for the
// tone-range and presence stages, pinned over a synthetic 64x64 gradient-and-swatch fixture (a neutral
// luminance ramp over the top half, eight colour swatches spanning saturated-to-muted over the bottom
// half) at three parameter samples and both depths. Self basis, like paint/shapes/effects (doc 06
// issue-2 basis): the compiled plan is deterministic, so it pins its own render. A missing golden
// bootstraps (writes then compares).
public sealed class DevelopChainGoldenTests
{
    private const int Size = 64;

    private static readonly (byte R, byte G, byte B)[] Swatches =
    [
        (230, 30, 30), // saturated red
        (30, 200, 60), // saturated green
        (40, 80, 230), // saturated blue
        (230, 200, 30), // saturated yellow
        (150, 140, 160), // muted lavender-grey
        (200, 140, 90), // muted orange/tan
        (245, 225, 225), // pale near-white pink
        (60, 30, 35), // near-black maroon
    ];

    public static IEnumerable<object[]> Depths()
    {
        yield return [PixelDepth.Unorm8, 8];
        yield return [PixelDepth.Unorm16, 16];
    }

    private static DevelopParameters ToneOnly =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings
            {
                Contrast = 25,
                Shadows = 30,
                Highlights = -25,
                Whites = 10,
                Blacks = -10,
            },
        };

    private static DevelopParameters PresenceOnly =>
        DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Vibrance = 60, Saturation = -15 },
        };

    private static DevelopParameters Both =>
        DevelopParameters.Defaults with
        {
            Tone = ToneOnly.Tone,
            Presence = PresenceOnly.Presence,
        };

    [Theory]
    [MemberData(nameof(Depths))]
    public void ToneOnlyChain_MatchesSelfGolden(PixelDepth depth, int bits) =>
        RunGolden("tone", ToneOnly, depth, bits);

    [Theory]
    [MemberData(nameof(Depths))]
    public void PresenceOnlyChain_MatchesSelfGolden(PixelDepth depth, int bits) =>
        RunGolden("presence", PresenceOnly, depth, bits);

    [Theory]
    [MemberData(nameof(Depths))]
    public void BothChain_MatchesSelfGolden(PixelDepth depth, int bits) =>
        RunGolden("both", Both, depth, bits);

    private static void RunGolden(string name, DevelopParameters p, PixelDepth depth, int bits)
    {
        var plan = CompiledDevelopPlan.Compile(p, depth, Matrix3.SRgbToXyz);
        var actual = Render(plan, depth);

        var assets = VerificationAssets.Locate();
        var dir = Path.Combine(assets.Root, "develop");
        var path = Path.Combine(dir, $"{name}-{bits}.png");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, path);
            return; // bootstrap-on-absent: the first run records the golden and passes
        }

        var expected = Png.Decode(path);
        var tol = assets.Tolerances.For(
            "develop",
            name,
            bits == 16 ? BitDepth.Sixteen : BitDepth.Eight
        );
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"develop/{name}-{bits}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
    }

    private static PixelBuffer Render(CompiledDevelopPlan plan, PixelDepth depth)
    {
        byte[] src8 = BuildFixture8();
        if (depth == PixelDepth.Unorm8)
        {
            var dst = new byte[src8.Length];
            plan.ProcessRow(src8, dst);
            return ToPixelBuffer(dst, BitDepth.Eight);
        }

        var src16 = new ushort[src8.Length];
        for (int i = 0; i < src8.Length; i++)
            src16[i] = Depth16.From8(src8[i]);
        var dst16 = new ushort[src16.Length];
        plan.ProcessRow(
            MemoryMarshal.AsBytes(src16.AsSpan()),
            MemoryMarshal.AsBytes(dst16.AsSpan())
        );
        return ToPixelBuffer(MemoryMarshal.AsBytes(dst16.AsSpan()).ToArray(), BitDepth.Sixteen);
    }

    // Top half: a neutral luminance ramp 0..255 left to right, so the tone LUT is exercised across its
    // full domain and neutrality is easy to eyeball. Bottom half: eight swatches from saturated to
    // near-neutral, so vibrance's saturated-pixel protection has both ends of the range to move.
    private static byte[] BuildFixture8()
    {
        var data = new byte[Size * Size * 4];
        int swatchWidth = Size / Swatches.Length;

        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            byte r,
                g,
                b;
            if (y < Size / 2)
            {
                byte v = (byte)(x * 255 / (Size - 1));
                r = g = b = v;
            }
            else
            {
                var s = Swatches[Math.Min(x / swatchWidth, Swatches.Length - 1)];
                r = s.R;
                g = s.G;
                b = s.B;
            }
            int i = (y * Size + x) * 4;
            data[i] = b;
            data[i + 1] = g;
            data[i + 2] = r;
            data[i + 3] = 255;
        }
        return data;
    }

    private static PixelBuffer ToPixelBuffer(byte[] bgra, BitDepth depth)
    {
        var buf = PixelBuffer.Allocate(Size, Size, 4, depth);
        if (depth == BitDepth.Sixteen)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(bgra);
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = (y * Size + x) * 4;
                buf.SetSample(x, y, 0, s[i + 2]); // R
                buf.SetSample(x, y, 1, s[i + 1]); // G
                buf.SetSample(x, y, 2, s[i]); // B
                buf.SetSample(x, y, 3, s[i + 3]); // A
            }
        }
        else
        {
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = (y * Size + x) * 4;
                buf.SetSample(x, y, 0, bgra[i + 2]);
                buf.SetSample(x, y, 1, bgra[i + 1]);
                buf.SetSample(x, y, 2, bgra[i]);
                buf.SetSample(x, y, 3, bgra[i + 3]);
            }
        }
        return buf;
    }
}
