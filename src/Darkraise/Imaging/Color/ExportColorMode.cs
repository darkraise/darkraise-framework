namespace Darkraise.Imaging.Color;

/// <summary>What an export does with a document whose working profile is not sRGB.</summary>
public enum ExportColorMode
{
    /// <summary>Converts the pixels to sRGB and writes them as sRGB.</summary>
    ConvertToSRgb,

    /// <summary>Writes the pixels in the working profile and embeds that profile where the format can carry it.</summary>
    KeepWorkingProfile,
}
