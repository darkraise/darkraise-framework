using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media.Adts;
using Darkraise.Media.Ivf;
using Darkraise.Media.Matroska;
using Darkraise.Media.Mp4;
using Darkraise.Media.MpegTs;
using Darkraise.Media.Ogg;

namespace Darkraise.Media;

/// <summary>The containers.</summary>
public enum MediaFormat
{
    /// <summary>MP4, QuickTime and 3GP files, in one piece or in fragments.</summary>
    Mp4,

    /// <summary>Matroska and WebM.</summary>
    Matroska,

    /// <summary>MPEG transport streams.</summary>
    MpegTs,

    /// <summary>Ogg.</summary>
    Ogg,

    /// <summary>IVF, in which codecs keep single tracks of video.</summary>
    Ivf,

    /// <summary>Files of nothing but AAC behind ADTS headers, which are only read.</summary>
    Adts,
}

/// <summary>Reads the tracks of a media file and their packets, without decoding them. One caller at a time uses it.</summary>
public abstract class MediaReader : IDisposable
{
    private readonly bool[] _isSelected;
    private IByteSource? _owned;
    private bool _isDisposed;

    private protected MediaReader(
        MediaFormat format,
        IReadOnlyList<MediaTrack> tracks,
        TimeSpan? duration,
        TimeSpan startTime = default
    )
    {
        (Format, Tracks, Duration, StartTime) = (format, tracks, duration, startTime);
        _isSelected = new bool[tracks.Count];
        _isSelected.AsSpan().Fill(true);
    }

    /// <summary>The container.</summary>
    public MediaFormat Format { get; }

    /// <summary>The tracks, in the order of the file.</summary>
    public IReadOnlyList<MediaTrack> Tracks { get; }

    /// <summary>How long the file plays; null when it does not say.</summary>
    public TimeSpan? Duration { get; }

    /// <summary>
    /// What the file calls its start, which is the time 0 of all packets. Only transport streams and Ogg files, which can be cut out
    /// of longer ones, call it anything but 0. Of several Ogg files behind each other it is that of the first.
    /// </summary>
    public TimeSpan StartTime { get; }

    /// <summary>Opens a media file of any format that is known.</summary>
    /// <param name="source">The bytes of the file, which are read until the reader is disposed, and not disposed with it.</param>
    /// <param name="options">How it is read; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="UnsupportedFormatException">The file is of no format that is known.</exception>
    /// <exception cref="FileFormatException">The file is damaged, or asks for more than the limits allow.</exception>
    public static MediaReader Open(
        IByteSource source,
        MediaReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        MediaLimits limits = (options ?? new MediaReadOptions()).Limits;
        return FindFormat(source) switch
        {
            MediaFormat.Mp4 => Mp4Reader.Open(source, limits, cancellationToken),
            MediaFormat.Matroska => MatroskaReader.Open(source, limits, cancellationToken),
            MediaFormat.Ogg => OggReader.Open(source, limits, cancellationToken),
            MediaFormat.Ivf => IvfReader.Open(source, limits),
            MediaFormat.MpegTs => TsReader.Open(source, limits, cancellationToken),
            MediaFormat.Adts => AdtsReader.Open(source, limits, cancellationToken),
            _ => throw new UnsupportedFormatException("The file is no MP4, Matroska, MPEG-TS, Ogg, IVF or AAC file."),
        };
    }

    /// <summary>Opens the media file at a path, which is closed when the reader is disposed.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How it is read; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is damaged, of no format that is known, or over a limit.</exception>
    public static MediaReader OpenFile(
        string path,
        MediaReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        IByteSource source = ByteSource.FromFile(path);
        try
        {
            MediaReader reader = Open(source, options, cancellationToken);
            reader._owned = source;
            return reader;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>Tells the container of a file by its first bytes; null when it is none that is known.</summary>
    public static MediaFormat? FindFormat(IByteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] start = new byte[TsReader.ProbeBytes];
        ReadOnlySpan<byte> bytes = start.AsSpan(0, source.ReadAt(0, start));
        if (Mp4Reader.Is(bytes))
            return MediaFormat.Mp4;
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
            return MediaFormat.Matroska;
        if (bytes.StartsWith("OggS"u8))
            return MediaFormat.Ogg;
        if (bytes.StartsWith("DKIF"u8))
            return MediaFormat.Ivf;
        return TsReader.FindPacketSize(bytes, out _) > 0 ? MediaFormat.MpegTs
            : AdtsReader.Is(source) ? MediaFormat.Adts
            : null;
    }

    /// <summary>Leaves out the packets of all tracks but some. It should be called before the first packet is read.</summary>
    /// <param name="tracks">The indexes of the tracks that are read.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such track.</exception>
    public void SelectTracks(params IReadOnlyList<int> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        foreach (int track in tracks)
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)track, (uint)Tracks.Count, nameof(tracks));
        for (int i = 0; i < _isSelected.Length; i++)
            _isSelected[i] = tracks.Contains(i);
        OnSelected();
    }

    /// <summary>Reads the next packet. Those of one track come in the order in which they are decoded.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>Whether there was one.</returns>
    /// <exception cref="FileFormatException">The file is damaged, or the packet is over a limit.</exception>
    public bool TryRead(out MediaPacket packet, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryReadNext(out packet, cancellationToken))
            return false;
        // So that whoever adds times need not think of overflows.
        const long Most = 1L << 56;
        if (Math.Abs(packet.Time / 2) > Most || Math.Abs(packet.DecodeTime / 2) > Most || packet.Duration is < 0 or > Most)
            throw new MalformedFileException("The media file is damaged: a packet has a time that cannot be.");
        return true;
    }

    /// <summary>
    /// Moves to a time: the next packets begin with the last picture at or before it with which decoding can begin, and what
    /// belongs to it in the other tracks. A time behind the end moves to the last such picture.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    /// <exception cref="FileFormatException">The file is damaged.</exception>
    public void Seek(TimeSpan time, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int lead = FindLead();
        if (lead >= 0)
            SeekTo(lead, Tracks[lead].TimeBase.LastUntil(time < TimeSpan.Zero ? TimeSpan.Zero : time), cancellationToken);
    }

    /// <summary>Moves to the very first packets, also those before the time 0.</summary>
    internal void Rewind(CancellationToken cancellationToken)
    {
        // Far before any time a packet may have, and near enough not to overflow.
        const long Earliest = -(1L << 58);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int lead = FindLead();
        if (lead >= 0)
            SeekTo(lead, Earliest, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _isDisposed = true;
        _owned?.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected bool IsSelected(int track) => _isSelected[track];

    private protected virtual void OnSelected() { }

    private protected abstract bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken);

    // Moves all tracks by one of them, which is a selected one.
    private protected abstract void SeekTo(int lead, long time, CancellationToken cancellationToken);

    private int FindLead()
    {
        int first = -1;
        for (int i = 0; i < Tracks.Count; i++)
        {
            if (!_isSelected[i])
                continue;
            if (Tracks[i].Kind == MediaKind.Video)
                return i;
            if (first < 0 || (Tracks[first].Kind != MediaKind.Audio && Tracks[i].Kind == MediaKind.Audio))
                first = i;
        }

        return first;
    }
}
