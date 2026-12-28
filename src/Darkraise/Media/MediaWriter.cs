using Darkraise.Media.Ivf;
using Darkraise.Media.Matroska;
using Darkraise.Media.Mp4;
using Darkraise.Media.MpegTs;
using Darkraise.Media.Ogg;

namespace Darkraise.Media;

/// <summary>How a file is written.</summary>
public sealed record MediaWriteOptions
{
    /// <summary>
    /// Whether an MP4 file is written in fragments. It then can be played while it is written, and the stream need not be able to
    /// seek. Files of the other formats are always so.
    /// </summary>
    public bool IsFragmented { get; init; }

    /// <summary>How long a fragment of an MP4 file is at least; it ends before the next picture that decoding can begin with.</summary>
    public TimeSpan FragmentDuration { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Writes the packets of tracks into a media file: first all tracks are added, then the packets are written, and last
/// <see cref="Finish"/> is called, without which the file is not whole. One caller at a time uses it.
/// </summary>
public abstract class MediaWriter : IDisposable
{
    private readonly List<MediaTrack> _tracks = [];
    private readonly List<ReadOnlyMemory<byte>> _codecData = [];
    private Stream? _owned;
    private bool _hasPackets;
    private bool _hasFailed;
    private bool _isFinished;
    private bool _isDisposed;

    private protected MediaWriter(MediaFormat format, Stream output) => (Format, Output) = (format, output);

    /// <summary>The container.</summary>
    public MediaFormat Format { get; }

    /// <summary>The tracks that were added.</summary>
    public IReadOnlyList<MediaTrack> Tracks => _tracks;

    private protected Stream Output { get; }

    /// <summary>Begins a file.</summary>
    /// <param name="output">Where it is written to. It is not closed.</param>
    /// <param name="format">The container.</param>
    /// <param name="options">How it is written; null for the defaults.</param>
    /// <exception cref="ArgumentException">
    /// The stream cannot be written to, or it cannot seek and the file is an MP4 file that is not in fragments.
    /// </exception>
    public static MediaWriter Create(Stream output, MediaFormat format, MediaWriteOptions? options = null) =>
        Create(output, format, options, false);

    private static MediaWriter Create(Stream output, MediaFormat format, MediaWriteOptions? options, bool isWeb)
    {
        ArgumentNullException.ThrowIfNull(output);
        options ??= new MediaWriteOptions();
        if (!output.CanWrite)
            throw new ArgumentException("The stream cannot be written to.", nameof(output));
        if (format == MediaFormat.Mp4 && !options.IsFragmented && !output.CanSeek)
            throw new ArgumentException("An MP4 file that is not in fragments needs a stream that can seek.", nameof(output));
        return format switch
        {
            MediaFormat.Mp4 => new Mp4Writer(output, options),
            MediaFormat.Matroska => new MatroskaWriter(output, isWeb),
            MediaFormat.MpegTs => new TsWriter(output),
            MediaFormat.Ogg => new OggWriter(output),
            MediaFormat.Ivf => new IvfWriter(output),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    /// <summary>
    /// Begins the file at a path, whose name tells the container: <c>.mp4</c>, <c>.m4a</c>, <c>.m4v</c>, <c>.mov</c>, <c>.mkv</c>,
    /// <c>.mka</c>, <c>.webm</c>, <c>.ts</c>, <c>.ogg</c>, <c>.oga</c>, <c>.opus</c> or <c>.ivf</c>. A file that is there is
    /// replaced. A <c>.webm</c> file holds only VP8, VP9, AV1, Opus, Vorbis and WebVTT.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How it is written; null for the defaults.</param>
    /// <exception cref="ArgumentException">The name tells no container.</exception>
    /// <exception cref="IOException">The file cannot be written, for one because a reader has it open.</exception>
    public static MediaWriter CreateFile(string path, MediaWriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        MediaFormat format =
            FormatOf(path) ?? throw new ArgumentException("The name of the file does not tell the container.", nameof(path));
        FileStream stream = OpenFile(path);
        try
        {
            MediaWriter writer = Create(stream, format, options, IsWeb(path));
            writer._owned = stream;
            return writer;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static bool IsWeb(string path) => Path.GetExtension(path).Equals(".webm", StringComparison.OrdinalIgnoreCase);

    // Whether the file at a path, by its name, can hold a track.
    internal static bool CanHold(string path, MediaTrack track) =>
        FormatOf(path) is { } format && CanHold(format, track) && (!IsWeb(path) || MatroskaWriter.IsOfWeb(track));

    // The container that a name tells; null when it tells none.
    private static MediaFormat? FormatOf(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp4" or ".m4a" or ".m4v" or ".mov" => MediaFormat.Mp4,
            ".mkv" or ".mka" or ".webm" => MediaFormat.Matroska,
            ".ts" => MediaFormat.MpegTs,
            ".ogg" or ".oga" or ".opus" => MediaFormat.Ogg,
            ".ivf" => MediaFormat.Ivf,
            _ => null,
        };

    // Makes a file, or empties the one that is there.
    internal static FileStream OpenFile(string path)
    {
        // Asking for the file alone fails before anything is cut off that is being read. Others may read what is written.
        using (new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { }
        return new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
    }

    /// <summary>Tells whether a container can hold a track.</summary>
    /// <param name="format">The container.</param>
    /// <param name="track">The track.</param>
    public static bool CanHold(MediaFormat format, MediaTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return !track.IsEncrypted
            && format switch
            {
                MediaFormat.Mp4 => Mp4Writer.CanHold(track),
                MediaFormat.Matroska => MatroskaWriter.CanHold(track),
                MediaFormat.MpegTs => TsWriter.CanHold(track),
                MediaFormat.Ogg => OggWriter.CanHold(track),
                MediaFormat.Ivf => IvfWriter.CanHold(track),
                _ => false,
            };
    }

    /// <summary>Adds a track, whose packets then have its index and its unit of time.</summary>
    /// <param name="track">The track.</param>
    /// <returns>Its index.</returns>
    /// <exception cref="ArgumentException">The container cannot hold it, or it lacks what a decoder needs.</exception>
    /// <exception cref="InvalidOperationException">Packets have been written.</exception>
    public int AddTrack(MediaTrack track)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentNullException.ThrowIfNull(track);
        if (_hasPackets || _isFinished)
            throw new InvalidOperationException("Tracks are added before the first packet is written.");
        if (track.TimeBase is not { Numerator: > 0, Denominator: > 0 })
            throw new ArgumentException("The track has no unit of time.", nameof(track));
        if (!CanHold(Format, track) || !CanAdd(track))
            throw new ArgumentException($"The container cannot hold a track of the codec '{track.Codec}'.", nameof(track));
        _tracks.Add(track with { Index = _tracks.Count, Id = _tracks.Count + 1 });
        _codecData.Add(track.CodecData);
        OnTrackAdded(_tracks[^1]);
        return _tracks.Count - 1;
    }

    /// <summary>
    /// Writes a packet. Those of a track are written in the order in which they are decoded, and those of all tracks best in the
    /// order of their times.
    /// </summary>
    /// <param name="packet">The packet, of which nothing is kept but its data, which must not be changed.</param>
    /// <exception cref="ArgumentException">
    /// Its track was not added, its data is not that of its codec, or its <see cref="MediaPacket.CodecData"/> changes what a decoder
    /// needs and the container cannot tell it (Matroska, MP4 in fragments, Ogg with several tracks). For MP4 files and transport
    /// streams, which tell when packets are decoded, also when it is decoded before the last one or after it is shown.
    /// </exception>
    public void Write(in MediaPacket packet)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        CheckWhole();
        if (_isFinished)
            throw new InvalidOperationException("The file is finished.");
        if ((uint)packet.Track >= (uint)_tracks.Count)
            throw new ArgumentException("The track of the packet was not added.", nameof(packet));
        if (packet.Duration < 0)
            throw new ArgumentException("The packet has a negative duration.", nameof(packet));
        if (!packet.CodecData.IsEmpty && !packet.CodecData.Span.SequenceEqual(_codecData[packet.Track].Span))
        {
            if (!TryChange(packet.Track, packet.CodecData))
                throw new ArgumentException("The container cannot tell that a decoder needs something else now.", nameof(packet));
            _codecData[packet.Track] = packet.CodecData;
        }

        _hasPackets = true;
        try
        {
            WriteNext(packet);
        }
        catch (Exception exception) when (exception is not ArgumentException)
        {
            _hasFailed = true;
            throw;
        }
    }

    /// <summary>Copies all that is left in a reader: adds its tracks, and writes their packets.</summary>
    /// <param name="reader">The reader. After it only those tracks are selected that were copied.</param>
    /// <param name="cancellationToken">Ends the copying.</param>
    /// <returns>The tracks that the container cannot hold, which were left out.</returns>
    /// <exception cref="ArgumentException">
    /// The container can hold none of the tracks, or not a packet of one: see <see cref="Write"/>.
    /// </exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The file that is read is damaged.</exception>
    public IReadOnlyList<MediaTrack> CopyFrom(MediaReader reader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var left = new List<MediaTrack>();
        var places = new Dictionary<int, int>();
        foreach (MediaTrack track in reader.Tracks)
        {
            if (CanHold(Format, track) && CanAdd(track))
                places[track.Index] = AddTrack(track);
            else
                left.Add(track);
        }

        if (places.Count == 0)
            throw new ArgumentException("The container can hold none of the tracks.", nameof(reader));
        reader.SelectTracks([.. places.Keys]);
        while (reader.TryRead(out MediaPacket packet, cancellationToken))
            Write(packet with { Track = places[packet.Track] });
        return left;
    }

    /// <summary>Writes what makes the file whole. Nothing can be written after it.</summary>
    /// <exception cref="InvalidOperationException">No track was added, or writing has failed before.</exception>
    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_isFinished)
            return;
        if (_tracks.Count == 0)
            throw new InvalidOperationException("The file has no track.");
        CheckWhole();
        _hasFailed = true;
        FinishAll();
        Output.Flush();
        (_hasFailed, _isFinished) = (false, true);
    }

    private void CheckWhole()
    {
        if (_hasFailed)
            throw new InvalidOperationException("The file could not be written before, and it is not whole.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _isDisposed = true;
        _owned?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Whether this file can have a track that the container can hold.</summary>
    private protected virtual bool CanAdd(MediaTrack track) => true;

    private protected virtual void OnTrackAdded(MediaTrack track) { }

    /// <summary>Takes what a decoder of a track needs from the next packet on; false when the file cannot tell it.</summary>
    private protected virtual bool TryChange(int track, ReadOnlyMemory<byte> codecData) => false;

    private protected abstract void WriteNext(in MediaPacket packet);

    private protected abstract void FinishAll();
}
