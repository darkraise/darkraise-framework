using Darkraise.Imaging.Editor.Tools;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>Which of the three HSL quantities the HSL section's eight sliders edit.</summary>
public enum HslMode : byte
{
    Hue,
    Saturation,
    Luminance,
}

/// <summary>
/// Panel choices that are not document state: the HSL mode and the curve channel. Held by the session
/// coordinator per document and handed to each view-model it builds, so they survive a tab switch the
/// way Compare does. Never saved in the file.
/// </summary>
public sealed class DevelopPanelUiState
{
    public HslMode HslMode { get; set; }
    public CurveChannel CurveChannel { get; set; }
    public AspectPreset CropAspect { get; set; }
    public bool CropAspectLocked { get; set; }
    public bool CropPortrait { get; set; }

    /// <summary>The proportions Custom locks: the frame's own when Custom was chosen.</summary>
    public double CustomRatio { get; set; } = 1;
}
