using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Adjustments;

public sealed class LutAdjustment : CompiledAdjustment
{
    private readonly bool _is16;
    public ushort[] LutB { get; }
    public ushort[] LutG { get; }
    public ushort[] LutR { get; }

    private LutAdjustment(
        AdjustmentParameters p,
        PixelDepth depth,
        ushort[] b,
        ushort[] g,
        ushort[] r
    )
        : base(p, depth)
    {
        _is16 = depth == PixelDepth.Unorm16;
        LutB = b;
        LutG = g;
        LutR = r;
    }

    public override void ProcessRow(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (!_is16)
            for (int i = 0; i < source.Length; i += 4)
            {
                destination[i] = (byte)LutB[source[i]];
                destination[i + 1] = (byte)LutG[source[i + 1]];
                destination[i + 2] = (byte)LutR[source[i + 2]];
                destination[i + 3] = source[i + 3];
            }
        else
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(source);
            var d = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(destination);
            for (int i = 0; i < s.Length; i += 4)
            {
                d[i] = LutB[s[i]];
                d[i + 1] = LutG[s[i + 1]];
                d[i + 2] = LutR[s[i + 2]];
                d[i + 3] = s[i + 3];
            }
        }
    }

    internal static LutAdjustment Build(AdjustmentParameters p, PixelDepth depth)
    {
        int size = depth == PixelDepth.Unorm16 ? 65_536 : 256; // doc 03 LUT sizing rule
        float[] Unit(int size)
        {
            var a = new float[size];
            for (int i = 0; i < size; i++)
                a[i] = (float)i / (size - 1);
            return a;
        }
        float[] composite = Unit(size),
            rC = Unit(size),
            gC = Unit(size),
            bC = Unit(size);

        switch (p)
        {
            case InvertParameters:
                for (int i = 0; i < size; i++)
                    composite[i] = 1f - composite[i];
                break;
            case LevelsParameters lv:
                composite = LevelsLut(lv.Composite, size);
                if (lv.Red is { } lr)
                    rC = LevelsLut(lr, size);
                if (lv.Green is { } lg)
                    gC = LevelsLut(lg, size);
                if (lv.Blue is { } lb)
                    bC = LevelsLut(lb, size);
                break;
            case CurvesParameters cv:
                if (cv.Composite is { } cc)
                    composite = CubicSpline.BuildLut(cc.Points, size);
                if (cv.Red is { } cr)
                    rC = CubicSpline.BuildLut(cr.Points, size);
                if (cv.Green is { } cg)
                    gC = CubicSpline.BuildLut(cg.Points, size);
                if (cv.Blue is { } cb)
                    bC = CubicSpline.BuildLut(cb.Points, size);
                break;
            case BrightnessContrastParameters bc:
                for (int i = 0; i < size; i++)
                    composite[i] = BrightnessContrast(composite[i], bc);
                break;
            case ExposureParameters ex:
                for (int i = 0; i < size; i++)
                    composite[i] = Exposure(composite[i], ex);
                break;
        }
        // Fuse per-channel then composite (doc 06: per-channel first, composite second).
        ushort[] Fuse(float[] ch)
        {
            var o = new ushort[size];
            for (int i = 0; i < size; i++)
                o[i] = Q(composite[(int)((size - 1) * ch[i] + 0.5f)], size);
            return o;
        }
        return new LutAdjustment(p, depth, Fuse(bC), Fuse(gC), Fuse(rC));
    }

    private static ushort Q(float unit, int size) =>
        (ushort)System.Math.Clamp((int)(unit * (size - 1) + 0.5f), 0, size - 1);

    private static float[] LevelsLut(LevelsChannel c, int size)
    {
        var lut = new float[size];
        for (int i = 0; i < size; i++)
        {
            float v = (float)i / (size - 1);
            float t = (v - (float)c.InputBlack) / (float)(c.InputWhite - c.InputBlack);
            t = System.Math.Clamp(t, 0f, 1f);
            t = System.MathF.Pow(t, 1f / (float)c.Gamma);
            lut[i] = (float)(c.OutputBlack + t * (c.OutputWhite - c.OutputBlack));
        }
        return lut;
    }

    private static float BrightnessContrast(float v, BrightnessContrastParameters bc)
    {
        float b = (float)bc.Brightness / 150f,
            c = (float)bc.Contrast / 100f;
        float w = 1f - System.Math.Abs(2f * v - 1f); // tent, peaks at midtones, 0 at ends
        v = System.Math.Clamp(v + b * w, 0f, 1f);
        float s = v * v * (3f - 2f * v); // smoothstep S-curve around 0.5
        return System.Math.Clamp(v + (s - v) * c, 0f, 1f);
    }

    private static float Exposure(float v, ExposureParameters ex)
    {
        float lin = Srgb.Decode(v) * System.MathF.Pow(2f, (float)ex.Exposure) + (float)ex.Offset;
        lin = System.Math.Max(0f, lin);
        return System.Math.Clamp(
            Srgb.Encode(System.MathF.Pow(lin, 1f / (float)ex.GammaCorrection)),
            0f,
            1f
        );
    }
}
