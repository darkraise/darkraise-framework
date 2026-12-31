namespace Darkraise.Audio;

internal static class Frequencies
{
    /// <summary>
    /// Keeps the frequencies within what can be reckoned with, which only damaged packets leave: their factors can grow without end.
    /// </summary>
    internal static void Bound(Span<float> values)
    {
        const float Most = 1L << 40;
        if (!values.ContainsAnyExceptInRange(-Most, Most))
            return;
        for (int i = 0; i < values.Length; i++)
            values[i] = float.IsNaN(values[i]) ? 0 : Math.Clamp(values[i], -Most, Most);
    }
}
