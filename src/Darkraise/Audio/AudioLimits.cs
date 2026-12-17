using Darkraise.Imaging;

namespace Darkraise.Audio;

/// <summary>The sizes an audio decoder refuses with <see cref="AudioLimitExceededException"/> before allocating for them.</summary>
public sealed record AudioLimits
{
    /// <summary>The limits a decode uses when given none.</summary>
    public static AudioLimits Default { get; } = new();

    /// <summary>The largest input file, in bytes.</summary>
    public long MaxInputBytes { get; init; } = 2_147_483_647;

    /// <summary>The most channels.</summary>
    public int MaxChannels { get; init; } = 32;

    /// <summary>The highest sample rate, in frames per second.</summary>
    public int MaxSampleRate { get; init; } = 768_000;

    /// <summary>The most frames a stream declares.</summary>
    public long MaxFrames { get; init; } = 17_179_869_184;

    /// <summary>The largest compressed packet, in bytes, a header packet included.</summary>
    public int MaxPacketBytes { get; init; } = 16_777_216;

    /// <summary>The most container pages a stream indexes.</summary>
    public int MaxPages { get; init; } = 4_194_304;

    /// <summary>The most values, over every codebook, a decoder's setup tables hold.</summary>
    public long MaxCodebookValues { get; init; } = 16_777_216;
}

/// <summary>How an audio file is decoded.</summary>
public sealed record AudioDecodeOptions
{
    /// <summary>Default limits.</summary>
    public static AudioDecodeOptions Default { get; } = new();

    /// <summary>The limits the decode enforces.</summary>
    public AudioLimits Limits { get; init; } = AudioLimits.Default;
}

/// <summary>A declared count or size passed an <see cref="AudioLimits"/> value: the file may be well formed.</summary>
/// <param name="message">Which limit, and by how much.</param>
public sealed class AudioLimitExceededException(string message) : FileFormatException(message);
