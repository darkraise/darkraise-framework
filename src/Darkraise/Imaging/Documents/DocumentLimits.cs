using Darkraise.Imaging;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public sealed class DocumentLimitException(string message) : Darkraise.Imaging.ImagingException(message);

public static partial class DocumentLimits // FR-DOC-16 (D20)
{
    public const int MaxAxisPixels = 32_768;
    public const long MaxTotalPixels = 200_000_000;
    public const int MaxLayers = 1_000;

    /// <summary>How many groups may lie in one another.</summary>
    public const int MaxGroupDepth = 30;

    // The ranges a caller is told of by an argument exception. CommandContext.With holds every change against all rules of a
    // saved document.
    internal static void ValidateLayer(LayerNode layer)
    {
        ValidateOpacity(layer.Common);
        layer.Effects.Validate();
        if (layer is not GroupLayer group)
            return;
        foreach (LayerNode child in group.Children)
            ValidateLayer(child);
    }

    internal static void ValidateOpacity(LayerCommon layer)
    {
        EffectValidation.Unit("Opacity", layer.Opacity);
        EffectValidation.Unit("FillOpacity", layer.FillOpacity);
    }

    public static void Validate(SizeI canvas)
    {
        if (canvas.Width <= 0 || canvas.Height <= 0)
            throw new DocumentLimitException($"Canvas must be positive (was {canvas.Width}×{canvas.Height})");
        if (canvas.Width > MaxAxisPixels || canvas.Height > MaxAxisPixels)
            throw new DocumentLimitException($"Canvas axis exceeds {MaxAxisPixels} px (was {canvas.Width}×{canvas.Height})");
        if ((long)canvas.Width * canvas.Height > MaxTotalPixels)
            throw new DocumentLimitException(
                $"Canvas exceeds {MaxTotalPixels} px total (was {(long)canvas.Width * canvas.Height})"
            );
    }

    public static void ValidateLayerCount(int count)
    {
        if (count > MaxLayers)
            throw new DocumentLimitException($"Layer count exceeds {MaxLayers} (was {count})");
    }
}
