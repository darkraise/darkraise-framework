// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/blending.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// PatchBlendMode.
internal enum JxlPatchBlendMode : uint
{
    None = 0,
    Replace = 1,
    Add = 2,
    Mul = 3,
    BlendAbove = 4,
    BlendBelow = 5,
    AlphaWeightedAddAbove = 6,
    AlphaWeightedAddBelow = 7,
}

// PatchBlending: a channel's mode, the extra channel its alpha comes from and whether that alpha is clamped.
internal readonly record struct JxlPatchBlending(JxlPatchBlendMode Mode, int AlphaChannel, bool Clamp)
{
    public static bool UsesAlpha(JxlPatchBlendMode mode) =>
        mode
            is JxlPatchBlendMode.BlendAbove
                or JxlPatchBlendMode.BlendBelow
                or JxlPatchBlendMode.AlphaWeightedAddAbove
                or JxlPatchBlendMode.AlphaWeightedAddBelow;

    public static bool UsesClamp(JxlPatchBlendMode mode) => UsesAlpha(mode) || mode == JxlPatchBlendMode.Mul;
}

// A row of one channel: its sample x is Plane[Offset + x].
internal readonly record struct JxlRow(float[] Plane, int Offset)
{
    public float this[int x] => Plane[Offset + x];
}

// PerformBlending, with PerformAlphaBlending, PerformAlphaWeightedAdd and PerformMulBlending of alpha.cc.
internal static class JxlBlending
{
    // PerformBlending: samples [x0, x0 + xsize) of the colour channels (the first `colors` rows, 1 or 3) and the extra
    // channels after them, the extra channels first so that their blends read the alpha before blending; out may be bg.
    // scratch holds at least rows.Length x xsize floats.
    public static void Perform(
        JxlRow[] bg,
        JxlRow[] fg,
        JxlRow[] output,
        int colors,
        int x0,
        int xsize,
        JxlPatchBlending colorBlending,
        ReadOnlySpan<JxlPatchBlending> ecBlending,
        IReadOnlyList<JxlExtraChannelInfo> extraChannels,
        float[] scratch
    )
    {
        int numEc = extraChannels.Count;
        bool hasAlpha = extraChannels.Any(info => info.Type == JxlExtraChannelType.Alpha);
        JxlRow Tmp(int row) => new(scratch, row * xsize);

        for (int i = 0; i < numEc; i++)
        {
            int e = colors + i;
            int alpha = ecBlending[i].AlphaChannel;
            bool clamp = ecBlending[i].Clamp;
            switch (ecBlending[i].Mode)
            {
                case JxlPatchBlendMode.Add:
                    for (int x = 0; x < xsize; x++)
                    {
                        scratch[(e * xsize) + x] = bg[e][x + x0] + fg[e][x + x0];
                    }

                    break;
                case JxlPatchBlendMode.BlendAbove:
                    AlphaBlend(
                        Shift(bg[e], x0),
                        Shift(bg[colors + alpha], x0),
                        Shift(fg[e], x0),
                        Shift(fg[colors + alpha], x0),
                        i == alpha,
                        Tmp(e),
                        xsize,
                        extraChannels[alpha].AlphaAssociated,
                        clamp
                    );
                    break;
                case JxlPatchBlendMode.BlendBelow:
                    AlphaBlend(
                        Shift(fg[e], x0),
                        Shift(fg[colors + alpha], x0),
                        Shift(bg[e], x0),
                        Shift(bg[colors + alpha], x0),
                        i == alpha,
                        Tmp(e),
                        xsize,
                        extraChannels[alpha].AlphaAssociated,
                        clamp
                    );
                    break;
                case JxlPatchBlendMode.AlphaWeightedAddAbove:
                    AlphaWeightedAdd(
                        Shift(bg[e], x0),
                        Shift(fg[e], x0),
                        Shift(fg[colors + alpha], x0),
                        i == alpha,
                        Tmp(e),
                        xsize,
                        clamp
                    );
                    break;
                case JxlPatchBlendMode.AlphaWeightedAddBelow:
                    AlphaWeightedAdd(
                        Shift(fg[e], x0),
                        Shift(bg[e], x0),
                        Shift(bg[colors + alpha], x0),
                        i == alpha,
                        Tmp(e),
                        xsize,
                        clamp
                    );
                    break;
                case JxlPatchBlendMode.Mul:
                    MulBlend(Shift(bg[e], x0), Shift(fg[e], x0), Tmp(e), xsize, clamp);
                    break;
                case JxlPatchBlendMode.Replace:
                    Copy(Shift(fg[e], x0), Tmp(e), xsize);
                    break;
                default:
                    Copy(Shift(bg[e], x0), Tmp(e), xsize);
                    break;
            }
        }

        int a = colorBlending.AlphaChannel;
        switch (colorBlending.Mode)
        {
            case JxlPatchBlendMode.Add:
                Add();
                break;
            case JxlPatchBlendMode.AlphaWeightedAddAbove:
                if (hasAlpha)
                {
                    AddWeighted(bg, fg);
                }
                else
                {
                    Add();
                }

                break;
            case JxlPatchBlendMode.AlphaWeightedAddBelow:
                if (hasAlpha)
                {
                    AddWeighted(fg, bg);
                }
                else
                {
                    Add();
                }

                break;
            case JxlPatchBlendMode.BlendAbove:
                if (hasAlpha)
                {
                    BlendWeighted(bg, fg);
                }
                else
                {
                    CopyColors(fg);
                }

                break;
            case JxlPatchBlendMode.BlendBelow:
                if (hasAlpha)
                {
                    BlendWeighted(fg, bg);
                }
                else
                {
                    CopyColors(fg);
                }

                break;
            case JxlPatchBlendMode.Mul:
                for (int p = 0; p < colors; p++)
                {
                    MulBlend(Shift(bg[p], x0), Shift(fg[p], x0), Tmp(p), xsize, colorBlending.Clamp);
                }

                break;
            case JxlPatchBlendMode.Replace:
                CopyColors(fg);
                break;
            default:
                CopyColors(bg);
                break;
        }

        for (int c = 0; c < colors + numEc; c++)
        {
            scratch.AsSpan(c * xsize, xsize).CopyTo(output[c].Plane.AsSpan(output[c].Offset + x0, xsize));
        }

        void Add()
        {
            for (int p = 0; p < colors; p++)
            {
                for (int x = 0; x < xsize; x++)
                {
                    scratch[(p * xsize) + x] = bg[p][x + x0] + fg[p][x + x0];
                }
            }
        }

        void AddWeighted(JxlRow[] bottom, JxlRow[] top)
        {
            for (int c = 0; c < colors; c++)
            {
                AlphaWeightedAdd(
                    Shift(bottom[c], x0),
                    Shift(top[c], x0),
                    Shift(top[colors + a], x0),
                    false,
                    Tmp(c),
                    xsize,
                    colorBlending.Clamp
                );
            }
        }

        void BlendWeighted(JxlRow[] bottom, JxlRow[] top)
        {
            bool premultiplied = extraChannels[a].AlphaAssociated;
            var bottomAlpha = Shift(bottom[colors + a], x0);
            var topAlpha = Shift(top[colors + a], x0);
            for (int x = 0; x < xsize; x++)
            {
                float fga = colorBlending.Clamp ? Clamp(topAlpha[x]) : topAlpha[x];
                float newA = 1.0f - ((1.0f - fga) * (1.0f - bottomAlpha[x]));
                float rnewA = newA > 0 ? 1.0f / newA : 0.0f;
                for (int c = 0; c < colors; c++)
                {
                    float fgc = top[c][x + x0];
                    float bgc = bottom[c][x + x0];
                    scratch[(c * xsize) + x] = premultiplied
                        ? fgc + (bgc * (1.0f - fga))
                        : ((fgc * fga) + (bgc * bottomAlpha[x] * (1.0f - fga))) * rnewA;
                }

                scratch[((colors + a) * xsize) + x] = premultiplied ? 1.0f - ((1.0f - fga) * (1.0f - bottomAlpha[x])) : newA;
            }
        }

        void CopyColors(JxlRow[] source)
        {
            for (int p = 0; p < colors; p++)
            {
                Copy(Shift(source[p], x0), Tmp(p), xsize);
            }
        }
    }

    private static JxlRow Shift(JxlRow row, int x0) => row with { Offset = row.Offset + x0 };

    private static float Clamp(float x) => MathF.Max(MathF.Min(1.0f, x), 0.0f);

    private static void Copy(JxlRow source, JxlRow target, int count) =>
        source.Plane.AsSpan(source.Offset, count).CopyTo(target.Plane.AsSpan(target.Offset, count));

    // The one-channel PerformAlphaBlending; sameAsAlpha stands for its bg == bga && fg == fga. Its clamp choice is
    // inverted (the alpha is clamped when clamp is false), as libjxl 0.11.2 writes it.
    private static void AlphaBlend(
        JxlRow bg,
        JxlRow bga,
        JxlRow fg,
        JxlRow fga,
        bool sameAsAlpha,
        JxlRow output,
        int count,
        bool premultiplied,
        bool clamp
    )
    {
        for (int x = 0; x < count; x++)
        {
            float fa = clamp ? fga[x] : Clamp(fga[x]);
            float value;
            if (sameAsAlpha)
            {
                value = 1.0f - ((1.0f - fa) * (1.0f - bga[x]));
            }
            else if (premultiplied)
            {
                value = fg[x] + (bg[x] * (1.0f - fa));
            }
            else
            {
                float newA = 1.0f - ((1.0f - fa) * (1.0f - bga[x]));
                float rnewA = newA > 0 ? 1.0f / newA : 0.0f;
                value = ((fg[x] * fa) + (bg[x] * bga[x] * (1.0f - fa))) * rnewA;
            }

            output.Plane[output.Offset + x] = value;
        }
    }

    // PerformAlphaWeightedAdd; sameAsAlpha stands for its fg == fga.
    private static void AlphaWeightedAdd(JxlRow bg, JxlRow fg, JxlRow fga, bool sameAsAlpha, JxlRow output, int count, bool clamp)
    {
        for (int x = 0; x < count; x++)
        {
            output.Plane[output.Offset + x] =
                sameAsAlpha ? bg[x]
                : clamp ? bg[x] + (fg[x] * Clamp(fga[x]))
                : bg[x] + (fg[x] * fga[x]);
        }
    }

    private static void MulBlend(JxlRow bg, JxlRow fg, JxlRow output, int count, bool clamp)
    {
        for (int x = 0; x < count; x++)
        {
            output.Plane[output.Offset + x] = clamp ? bg[x] * Clamp(fg[x]) : bg[x] * fg[x];
        }
    }
}
