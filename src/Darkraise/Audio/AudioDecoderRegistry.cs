using Darkraise.Audio.Flac;
using Darkraise.Audio.Mpeg;
using Darkraise.Audio.Vorbis;
using Darkraise.Audio.Wav;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Audio;

/// <summary>The audio decoders, in order; an open uses the first that recognises the file.</summary>
public sealed class AudioDecoderRegistry
{
    /// <summary>Creates a registry of <paramref name="decoders"/>.</summary>
    /// <param name="decoders">The decoders, first asked first.</param>
    public AudioDecoderRegistry(IEnumerable<IAudioDecoder> decoders)
    {
        ArgumentNullException.ThrowIfNull(decoders);
        Decoders = [.. decoders];
    }

    /// <summary>The decoders, first asked first.</summary>
    public IReadOnlyList<IAudioDecoder> Decoders { get; }

    /// <summary>
    /// A registry of every decoder in core: WAV, Ogg Vorbis, FLAC, MP3 with layers I and II, and the sound of media files, Opus among
    /// it.
    /// </summary>
    /// <returns>The registry.</returns>
    public static AudioDecoderRegistry CreateDefault() =>
        new([new WavDecoder(), new VorbisDecoder(), new FlacDecoder(), new MpegDecoder(), new MediaAudioDecoder()]);

    /// <summary>A registry of these decoders followed by <paramref name="more"/>.</summary>
    /// <param name="more">The decoders asked after these.</param>
    /// <returns>The new registry.</returns>
    public AudioDecoderRegistry With(params IEnumerable<IAudioDecoder> more)
    {
        ArgumentNullException.ThrowIfNull(more);
        return new([.. Decoders, .. more]);
    }

    /// <summary>The first decoder that recognises the file by its signature, else the first that takes its extension, or null.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="extensionHint">The file's extension with its dot, or null.</param>
    /// <returns>The decoder, or null when none recognises the file.</returns>
    public IAudioDecoder? Find(IByteSource source, string? extensionHint)
    {
        ArgumentNullException.ThrowIfNull(source);
        const int HeaderLength = 64;
        Span<byte> header = stackalloc byte[HeaderLength];
        // What the sound is stands behind an ID3 tag, and the tag may stand before any of them.
        for (long at = Id3v2.LengthOf(source); ; at = 0)
        {
            int count = source.ReadAt(at, header);
            foreach (IAudioDecoder decoder in Decoders)
            {
                if (decoder.CanDecode(header[..count], null))
                    return decoder;
            }

            if (at == 0)
                break;
        }

        int read = source.ReadAt(0, header);
        foreach (IAudioDecoder decoder in Decoders)
        {
            if (decoder.CanDecode(header[..read], extensionHint))
                return decoder;
        }

        return null;
    }

    /// <summary>Opens a stream with the first decoder that recognises the file.</summary>
    /// <param name="source">The file's bytes; the stream reads it until disposed and does not dispose it.</param>
    /// <param name="extensionHint">The file's extension with its dot, or null.</param>
    /// <param name="options">The limits; <see cref="AudioDecodeOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the open.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="UnsupportedFormatException">No decoder recognises the file.</exception>
    /// <exception cref="FileFormatException">The decoder refused the file.</exception>
    public AudioStream Open(
        IByteSource source,
        string? extensionHint = null,
        AudioDecodeOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        IAudioDecoder decoder =
            Find(source, extensionHint) ?? throw new UnsupportedFormatException("No audio decoder recognises the file.");
        return decoder.Open(source, options ?? AudioDecodeOptions.Default, cancellationToken);
    }

    /// <summary>Opens the audio file at <paramref name="path"/>; disposing the stream closes the file.</summary>
    /// <param name="path">The audio file.</param>
    /// <param name="options">The limits; <see cref="AudioDecodeOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the open.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="UnsupportedFormatException">No decoder recognises the file.</exception>
    /// <exception cref="FileFormatException">The decoder refused the file.</exception>
    public AudioStream OpenFile(string path, AudioDecodeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        IByteSource source = ByteSource.FromFile(path);
        try
        {
            AudioStream stream = Open(source, Path.GetExtension(path), options, cancellationToken);
            stream.OwnedSource = source;
            return stream;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }
}
