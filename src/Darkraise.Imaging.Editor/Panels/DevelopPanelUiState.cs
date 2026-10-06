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
/// <summary>The crop's aspect choice (spec §3.5), as width over height in landscape.</summary>
public enum CropAspect : byte
{
    Original,
    Square,
    FourByFive,
    ThreeByTwo,
    SixteenByNine,
    Custom,
}

public sealed class DevelopPanelUiState
{
    public HslMode HslMode { get; set; }
    public CurveChannel CurveChannel { get; set; }
    public CropAspect CropAspect { get; set; }
    public bool CropAspectLocked { get; set; }
    public bool CropPortrait { get; set; }

    /// <summary>The proportions Custom locks: the frame's own when Custom was chosen.</summary>
    public double CustomRatio { get; set; } = 1;
}
