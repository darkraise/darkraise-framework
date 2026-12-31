namespace Darkraise.Transcoding;

/// <summary>Mixes the channels of sound to one or two.</summary>
internal static class ChannelMix
{
    // What goes to both sides, and what is behind, is 3 dB softer (ITU-R BS.775).
    private const float Half = 0.70710677f;

    /// <summary>For each channel how much of it goes to the left and to the right.</summary>
    /// <param name="channels">How many there are, in the order of WAVE files.</param>
    /// <param name="isCross">Whether four of them are left, right, the centre and behind, and not two in front and two behind.</param>
    internal static (float Left, float Right)[] SidesOf(int channels, bool isCross = false)
    {
        (float, float) left = (1, 0),
            right = (0, 1),
            centre = (Half, Half),
            behindLeft = (Half, 0),
            behindRight = (0, Half),
            behind = (0.5f, 0.5f),
            low = (0, 0);
        return channels switch
        {
            1 => [(1, 1)],
            2 => [left, right],
            3 => [left, right, centre],
            4 when isCross => [left, right, centre, behind],
            4 => [left, right, behindLeft, behindRight],
            5 => [left, right, centre, behindLeft, behindRight],
            6 => [left, right, centre, low, behindLeft, behindRight],
            7 => [left, right, centre, low, behind, behindLeft, behindRight],
            8 => [left, right, centre, low, behindLeft, behindRight, behindLeft, behindRight],
            // Nobody knows where they are.
            _ => [.. Enumerable.Range(0, channels).Select(c => c % 2 == 0 ? left : right)],
        };
    }

    /// <summary>Mixes frames. Nothing becomes louder than it can be, so that all is a little softer.</summary>
    /// <param name="samples">Interleaved.</param>
    /// <param name="sides">How much of each channel goes to the left and to the right.</param>
    /// <param name="target">Gets the frames.</param>
    /// <param name="wanted">Samples per frame there: 1 or 2.</param>
    internal static void Mix(
        ReadOnlySpan<float> samples,
        ReadOnlySpan<(float Left, float Right)> sides,
        Span<float> target,
        int wanted
    )
    {
        int channels = sides.Length;
        (float mostLeft, float mostRight) = (0, 0);
        foreach ((float left, float right) in sides)
            (mostLeft, mostRight) = (mostLeft + left, mostRight + right);
        float most = Math.Max(mostLeft, mostRight);
        for (int from = 0, to = 0; from < samples.Length; from += channels, to += wanted)
        {
            float left = 0,
                right = 0;
            for (int c = 0; c < channels; c++)
            {
                left += samples[from + c] * sides[c].Left;
                right += samples[from + c] * sides[c].Right;
            }

            if (wanted == 1)
                target[to] = (left + right) / (2 * most);
            else
                (target[to], target[to + 1]) = (left / most, right / most);
        }
    }
}
