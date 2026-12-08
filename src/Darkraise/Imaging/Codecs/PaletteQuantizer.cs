namespace Darkraise.Imaging.Codecs;

/// <summary>How a palette encoder reduces an image's colours to its palette.</summary>
public enum PaletteQuantizer
{
    /// <summary>Median cut: splits the box of colours with the widest channel at its median.</summary>
    MedianCut = 0,

    /// <summary>Wu's quantizer: splits boxes to minimise the variance of the colours they hold.</summary>
    Wu = 1,
}
