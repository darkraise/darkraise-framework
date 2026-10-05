using Darkraise.Imaging;

namespace Darkraise.Imaging.Adjustments;

public sealed class AdjustmentParameterException(string message)
    : Darkraise.Imaging.ImagingException(message);
