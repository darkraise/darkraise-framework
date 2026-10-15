namespace Darkraise.Imaging.Adjustments;

/// <summary>
/// The 8-bit levels at which a channel counts as clipped: at or below <see cref="Shadow"/>, at or above
/// <see cref="Highlight"/>. Use <see cref="Default"/> for the strict ends; <c>default(ClippingLimits)</c> is (0, 0).
/// </summary>
public readonly record struct ClippingLimits(byte Shadow, byte Highlight)
{
    public static ClippingLimits Default => new(0, 255);
}
