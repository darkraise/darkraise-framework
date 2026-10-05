namespace Darkraise.Imaging.Adjustments;

public enum AdjustmentKind : byte
{
    Curves,
    Levels,
    HueSaturation,
    BrightnessContrast,
    Exposure,
    Vibrance, // tier 1 (FR-DOC-06, Stage 3)
    ColorBalance,
    BlackAndWhite,
    Invert,
    PhotoFilter,
    GradientMap,
    ChannelMixer,
    SelectiveColor,
    Posterize,
    Threshold, // tier 2 (Stage 9)
    ColorLookup, // FR-DEV-07 (Stage 9)
}
