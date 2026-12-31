using Darkraise.Media;

namespace Darkraise.Audio.Encoders;

/// <summary>
/// Encodes sound into a file: samples are given to <see cref="Write"/>, and <see cref="Finish"/> is called last, without which the file
/// is not whole. One caller at a time uses it.
/// </summary>
public sealed class AudioFileWriter : IDisposable
{
    private const string FlacExtension = ".flac";

    private readonly AudioPacketEncoder _encoder;
    private readonly Stream? _owned;

    // The container; null where the packets stand one after the other behind what is told of the stream.
    private readonly MediaWriter? _media;
    private readonly Stream _output;
    private readonly long _start;
    private bool _hasFailed;
    private bool _isFinished;
    private bool _isDisposed;

    private AudioFileWriter(Stream output, Stream? owned, MediaWriter? media, AudioPacketEncoder encoder)
    {
        (_output, _owned, _media, _encoder) = (output, owned, media, encoder);
        if (media is not null)
        {
            media.AddTrack(encoder.Track);
            return;
        }

        _start = output.CanSeek ? output.Position : 0;
        output.Write(encoder.Track.CodecData.Span);
    }

    /// <summary>Begins a file.</summary>
    /// <param name="output">Where it is written to. It is not closed.</param>
    /// <param name="format">
    /// The container; null for the codec's own: FLAC files have none, and the others are in Ogg. A FLAC file tells its length only where
    /// <paramref name="output"/> can seek.
    /// </param>
    /// <param name="options">The codec and how it encodes.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="channels">Samples per frame, in the order of WAVE files.</param>
    /// <exception cref="ArgumentException">
    /// The codec does not have such a rate or so many channels, the container cannot hold it, or the stream cannot be written to.
    /// </exception>
    public static AudioFileWriter Create(
        Stream output,
        MediaFormat? format,
        AudioEncoderOptions options,
        int sampleRate,
        int channels
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
            throw new ArgumentException("The stream cannot be written to.", nameof(output));
        var encoder = AudioPacketEncoder.Create(options, sampleRate, channels);
        if (format is null && encoder.Track.Codec != MediaCodecs.Flac)
            format = MediaFormat.Ogg;
        return new AudioFileWriter(output, null, format is { } own ? MediaWriter.Create(output, own) : null, encoder);
    }

    /// <summary>
    /// Begins the file at a path, whose name tells the container: <c>.flac</c> for FLAC alone, or a name that
    /// <see cref="MediaWriter.CreateFile"/> takes. A file that is there is replaced.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The codec and how it encodes.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="channels">Samples per frame, in the order of WAVE files.</param>
    /// <exception cref="ArgumentException">
    /// The name tells no container, the container cannot hold the codec, or the codec does not have such a rate or so many channels.
    /// </exception>
    /// <exception cref="IOException">The file cannot be written, for one because a reader has it open.</exception>
    public static AudioFileWriter Create(string path, AudioEncoderOptions options, int sampleRate, int channels)
    {
        ArgumentNullException.ThrowIfNull(path);
        // What is wrong is told before a file that is there is lost.
        var encoder = AudioPacketEncoder.Create(options, sampleRate, channels);
        if (Path.GetExtension(path).Equals(FlacExtension, StringComparison.OrdinalIgnoreCase))
        {
            if (encoder.Track.Codec != MediaCodecs.Flac)
                throw new ArgumentException($"A {FlacExtension} file holds only FLAC.", nameof(path));
            Stream stream = MediaWriter.OpenFile(path);
            return new AudioFileWriter(stream, stream, null, encoder);
        }

        if (!MediaWriter.CanHold(path, encoder.Track))
            throw new ArgumentException($"A file of such a name does not hold {encoder.Track.Codec}.", nameof(path));
        var media = MediaWriter.CreateFile(path);
        try
        {
            return new AudioFileWriter(Stream.Null, null, media, encoder);
        }
        catch
        {
            media.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Encodes a whole stream from where it is to its end into the file at a path. Whatever stops it, a file that was there is lost, and
    /// what is left is not whole.
    /// </summary>
    /// <param name="path">The file, as in <see cref="Create(string, AudioEncoderOptions, int, int)"/>.</param>
    /// <param name="sound">The stream.</param>
    /// <param name="options">The codec and how it encodes.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    /// <exception cref="ArgumentException">The file cannot be made so, as in <see cref="Create(string, AudioEncoderOptions, int, int)"/>.</exception>
    /// <exception cref="Imaging.FileFormatException">The stream is damaged.</exception>
    public static void Encode(
        string path,
        AudioStream sound,
        AudioEncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sound);
        const int FramesAtOnce = 4096;
        using AudioFileWriter writer = Create(path, options, sound.Info.SampleRate, sound.Info.Channels);
        float[] samples = new float[FramesAtOnce * sound.Info.Channels];
        int frames;
        while ((frames = sound.Read(samples, cancellationToken)) > 0)
            writer.Write(samples.AsSpan(0, frames * sound.Info.Channels));
        writer.Finish();
    }

    /// <summary>Encodes the next frames.</summary>
    /// <param name="samples">Their samples, interleaved, nominally from -1 to 1. What is no number is taken as silence.</param>
    /// <exception cref="ArgumentException">The last frame lacks samples.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Finish"/> has been called, or writing has failed before.</exception>
    public void Write(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        CheckWhole();
        _encoder.Write(samples);
        _hasFailed = true;
        WritePackets();
        _hasFailed = false;
    }

    /// <summary>Encodes what is left and ends the file. Calling it again does nothing.</summary>
    /// <exception cref="InvalidOperationException">Writing has failed before.</exception>
    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_isFinished)
            return;
        CheckWhole();
        _hasFailed = true;
        _encoder.Finish();
        WritePackets();
        if (_media is not null)
            _media.Finish();
        else if (_output.CanSeek)
        {
            // How long the sound is, and its sum, are only known now.
            long end = _output.Position;
            _output.Position = _start;
            _output.Write(_encoder.Track.CodecData.Span);
            _output.Position = end;
        }

        (_hasFailed, _isFinished) = (false, true);
    }

    private void CheckWhole()
    {
        if (_hasFailed)
            throw new InvalidOperationException("The file could not be written before, and it is not whole.");
    }

    private void WritePackets()
    {
        while (_encoder.TryTake(out MediaPacket packet))
        {
            if (_media is not null)
                _media.Write(packet);
            else
                _output.Write(packet.Data.Span);
        }
    }

    /// <summary>Closes the file, if this made it. Without <see cref="Finish"/> it is not whole.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        _media?.Dispose();
        _owned?.Dispose();
    }
}
