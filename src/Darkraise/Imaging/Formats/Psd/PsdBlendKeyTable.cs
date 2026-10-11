using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats.Psd;

// PSD blend keys are four ASCII characters, several of which are padded with a trailing space
// ('lite', 'idiv'). The mapping follows doc 10 §PSD import; keys with no engine equivalent are
// reported rather than silently coerced to Normal, because a wrong blend is a visible wrong answer.
internal static class PsdBlendKeyTable
{
    public static bool TryMap(ReadOnlySpan<byte> key, out BlendMode mode)
    {
        mode = System.Text.Encoding.ASCII.GetString(key) switch
        {
            "norm" => BlendMode.Normal,
            "diss" => BlendMode.Dissolve,
            "dark" => BlendMode.Darken,
            "mul " => BlendMode.Multiply,
            "idiv" => BlendMode.ColorBurn,
            "lbrn" => BlendMode.LinearBurn,
            "dkCl" => BlendMode.DarkerColor,
            "lite" => BlendMode.Lighten,
            "scrn" => BlendMode.Screen,
            "div " => BlendMode.ColorDodge,
            "lddg" => BlendMode.LinearDodge,
            "lgCl" => BlendMode.LighterColor,
            "over" => BlendMode.Overlay,
            "sLit" => BlendMode.SoftLight,
            "hLit" => BlendMode.HardLight,
            "vLit" => BlendMode.VividLight,
            "lLit" => BlendMode.LinearLight,
            "pLit" => BlendMode.PinLight,
            "hMix" => BlendMode.HardMix,
            "diff" => BlendMode.Difference,
            "smud" => BlendMode.Exclusion,
            "fsub" => BlendMode.Subtract,
            "fdiv" => BlendMode.Divide,
            "hue " => BlendMode.Hue,
            "sat " => BlendMode.Saturation,
            "colr" => BlendMode.Color,
            "lum " => BlendMode.Luminosity,
            "pass" => BlendMode.PassThrough,
            _ => (BlendMode)byte.MaxValue,
        };
        return mode != (BlendMode)byte.MaxValue;
    }
}
