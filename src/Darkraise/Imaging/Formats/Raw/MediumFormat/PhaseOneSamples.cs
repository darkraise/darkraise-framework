namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>Numbers back to samples.</summary>
internal static class PhaseOneSamples
{
    /// <summary>The number without its fraction, clipped at both ends; what is not a number becomes 0.</summary>
    public static ushort Clip(float value) => (ushort)Math.Clamp((int)value, 0, ushort.MaxValue);
}
