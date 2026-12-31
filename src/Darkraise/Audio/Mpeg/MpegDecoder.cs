using Darkraise.IO;

namespace Darkraise.Audio.Mpeg;

/// <summary>
/// Decodes MP3 files, and those of layers I and II, as minimp3 does: MPEG-1, MPEG-2 and the lower rates that are called 2.5.
/// What the encoder added before and behind the sound is left out when the file tells of it.
/// </summary>
public sealed class MpegDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("mp3", "MP3", [".mp3", ".mp2", ".mp1", ".mpga"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension) =>
        MpegHeader.Read(header) is not null
        || (extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Length > options.Limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"The file has {source.Length} bytes, and the limit is {options.Limits.MaxInputBytes}."
            );
        return MpegStream.Open(source, options.Limits, cancellationToken);
    }
}
