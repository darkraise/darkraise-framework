namespace Darkraise.Imaging.Color;

/// <summary>What a colour conversion did with the profile of the pixels it was given.</summary>
public enum ColorConversionOutcome
{
    /// <summary>The pixels carried a usable profile other than the target and were converted from it.</summary>
    Converted,

    /// <summary>
    /// The pixels' profile is the target, by <see cref="ColorProfile.Id"/>: the colours were not changed, and with the
    /// same pixel format the rows were passed on untouched.
    /// </summary>
    AlreadyInTarget,

    /// <summary>
    /// The pixels carried no profile and were taken to be in their default: sRGB for RGB and gray pixels, D50 Lab for
    /// Lab pixels, and <see cref="ColorConversionOptions.DefaultCmykProfile"/> for CMYK pixels.
    /// </summary>
    AssumedDefault,

    /// <summary>
    /// The pixels carried a profile that could not be used (malformed, over a limit, of an unsupported kind, or for
    /// another colour model than the pixels'), so it was set aside and the default was assumed.
    /// </summary>
    ProfileIgnored,

    /// <summary>
    /// CMYK pixels without a usable profile, and without a <see cref="ColorConversionOptions.DefaultCmykProfile"/>,
    /// were converted with the ink formula of <see cref="Darkraise.Imaging.Pixels.PixelConverter"/>, whose result is
    /// taken as sRGB.
    /// </summary>
    FormulaCmyk,
}
