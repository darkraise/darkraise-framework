using Darkraise.IO;

namespace Darkraise.Audio.Flac;

/// <summary>
/// Decodes FLAC files, written from RFC 9639: every block size, sample rate and depth of up to 32 bits.
/// </summary>
public sealed class FlacDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("flac", "FLAC", [".flac"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension) =>
        header.StartsWith("fLaC"u8)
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
        return FlacStream.Open(source, options.Limits, cancellationToken);
    }
}
