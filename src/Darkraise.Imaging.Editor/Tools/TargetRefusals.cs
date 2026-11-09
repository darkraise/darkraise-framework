using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>D138's press refusals: a hidden layer takes no paint, fill or move, and a focused mask takes no clone or heal.</summary>
public static class TargetRefusals
{
    public const string LayerHidden = "The layer is hidden. Show it to paint on it, fill it or move it.";

    public const string MaskNotCloned =
        "Clone Stamp and Healing Brush paint a layer's pixels, not its mask. Click the layer thumbnail to clone.";

    public const string MaskNotHealed = "Spot Heal works on a layer's pixels, not its mask. Click the layer thumbnail to heal.";

    /// <summary>Why <paramref name="tool"/> may not press on the selected layer now, or null when it may.</summary>
    public static string? For(ToolId tool, PaintTargetKind target, bool layerHidden)
    {
        if (target == PaintTargetKind.LayerMask)
        {
            if (tool is ToolId.Clone or ToolId.HealingBrush)
                return MaskNotCloned;
            if (tool is ToolId.SpotHeal)
                return MaskNotHealed;
        }
        return layerHidden && WritesTheLayer(tool) ? LayerHidden : null;
    }

    private static bool WritesTheLayer(ToolId tool) =>
        tool
            is ToolId.Brush
                or ToolId.Pencil
                or ToolId.Eraser
                or ToolId.Clone
                or ToolId.HealingBrush
                or ToolId.SpotHeal
                or ToolId.Gradient
                or ToolId.PaintBucket
                or ToolId.Move;
}
