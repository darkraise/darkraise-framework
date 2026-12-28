namespace Darkraise.Video.H264;

/// <summary>
/// Turns on the decoding of H.264. Nothing decodes it unless a host calls this, because H.264 is under patents in some countries, and
/// whoever distributes a decoder has to see to the licences.
/// </summary>
public static class H264Video
{
    private static readonly VideoDecoderFactory s_create = (track, options) => new H264PacketDecoder(track, options);

    /// <summary>The same options, with which H.264 is decoded too.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The new options.</returns>
    public static VideoDecodeOptions WithH264(this VideoDecodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with { CreateH264 = s_create };
    }
}
