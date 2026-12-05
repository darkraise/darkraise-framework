namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>How the GIF encoder reduces a frame's colours to its palette.</summary>
public enum GifQuantizerKind
{
    /// <summary>Median cut: splits the box of colours with the widest channel at its median.</summary>
    MedianCut = 0,

    /// <summary>Wu's quantizer: splits boxes to minimise the variance of the colours they hold.</summary>
    Wu = 1,
}
