namespace Darkraise.Audio;

/// <summary>Turns the order of channels that Vorbis and Opus have into that of WAVE files, in which all sound is told.</summary>
internal static class ChannelOrder
{
    /// <summary>For each channel in the order of WAVE files its place in that of Vorbis (Vorbis I, 4.3.9).</summary>
    /// <param name="channels">How many there are; more than 8, or up to 2, stay as they are.</param>
    internal static int[] FromVorbis(int channels) =>
        channels switch
        {
            3 => [0, 2, 1],
            5 => [0, 2, 1, 3, 4],
            6 => [0, 2, 1, 5, 3, 4],
            7 => [0, 2, 1, 6, 5, 3, 4],
            8 => [0, 2, 1, 7, 5, 6, 3, 4],
            _ => [.. Enumerable.Range(0, channels)],
        };

    /// <summary>Puts the channels of samples into another order.</summary>
    /// <param name="samples">Interleaved.</param>
    /// <param name="order">For each channel the place it has now.</param>
    internal static void Turn(Span<float> samples, ReadOnlySpan<int> order)
    {
        const int Most = 8;
        if (order.Length is <= 2 or 4 or > Most)
            return;
        Span<float> frame = stackalloc float[Most];
        for (int i = 0; i + order.Length <= samples.Length; i += order.Length)
        {
            Span<float> own = samples.Slice(i, order.Length);
            own.CopyTo(frame);
            for (int c = 0; c < order.Length; c++)
                own[c] = frame[order[c]];
        }
    }
}
