using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Audio;

/// <summary>Decodes one track of a media file and tells where on its timeline the samples belong.</summary>
internal sealed class MediaSound : IDisposable
{
    // Far behind any sound, and near enough that nothing overflows.
    private const long Farthest = 1L << 60;

    private readonly MediaReader _reader;
    private readonly MediaTrack _track;
    private readonly Func<MediaTrack, AudioDecodeOptions, AudioPacketDecoder?> _create;
    private readonly AudioDecodeOptions _options;
    private readonly MediaTimeBase _frames;
    private readonly int _tick;
    private readonly int _slack;
    private readonly int _late;
    private readonly long _begin;
    private readonly long _length;
    private AudioPacketDecoder _decoder;
    private float[] _held = [];
    private long? _origin;
    private long _shift;
    private long _changed;
    private int _packetFrames;
    private bool _isPlaced;

    // When the next packet begins if none is missing; null when that is not known.
    private long? _following;

    internal MediaSound(
        MediaReader reader,
        MediaTrack track,
        AudioPacketDecoder decoder,
        Func<MediaTrack, AudioDecodeOptions, AudioPacketDecoder?> create,
        AudioDecodeOptions options,
        long length,
        TimeSpan? begin = null
    )
    {
        // Players write times that are a little off; what follows a packet by less than this follows it at once.
        const int SlackPerSecond = 100,
            ExactSlack = 4;
        (_reader, _track, _decoder, _create, _options, _length) = (reader, track, decoder, create, options, length);
        _frames = MediaTimeBase.PerSecond(decoder.SampleRate);
        MediaTimeBase unit = track.TimeBase;
        IsExact = unit.Numerator == 1 && unit.Denominator % decoder.SampleRate == 0;
        _tick = IsExact ? 0 : (int)Math.Min((long)unit.Numerator * decoder.SampleRate / unit.Denominator + 1, decoder.SampleRate);
        _late = Math.Max(2 * _tick, decoder.SampleRate / SlackPerSecond);
        _slack = IsExact ? ExactSlack : _late;
        // What is cut out of something longer keeps its times. An MP4 file in one piece says itself where it begins.
        if (begin is { } known)
            _begin = Math.Min(_frames.FromTimeSpan(known), Farthest);
        else if (reader.Format != MediaFormat.Mp4 || track.Duration is null)
            _begin = FindBegin();
        reader.SelectTracks(track.Index);
        reader.Rewind(CancellationToken.None);
    }

    /// <summary>Opens a media file within the limits of sound.</summary>
    internal static MediaReader OpenReader(IByteSource source, AudioLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            return MediaReader.Open(source, new MediaReadOptions { Limits = LimitsOf(limits) }, cancellationToken);
        }
        catch (ImageLimitExceededException exceeded)
        {
            throw new AudioLimitExceededException(exceeded.Message);
        }
    }

    internal static MediaLimits LimitsOf(AudioLimits limits) =>
        new() { MaxPacketBytes = Math.Min(limits.MaxPacketBytes, MediaLimits.Default.MaxPacketBytes) };

    internal AudioPacketDecoder Decoder => _decoder;

    /// <summary>Whether the times of the file are those of samples, and not rounded.</summary>
    internal bool IsExact { get; }

    /// <summary>How many frames the track says there are.</summary>
    internal long? Told =>
        _track.Duration is { } duration ? EndOf(MediaTimeBase.Scale(duration, _track.TimeBase, _frames)) : null;

    /// <summary>The same, or else how many there are if the track is as long as the file.</summary>
    internal long? Nearly => Told ?? (_reader.Duration is { } time ? EndOf(_frames.FromTimeSpan(time)) : null);

    /// <summary>The place of the first of <see cref="Samples"/>, which is before 0 for what is not to be heard.</summary>
    internal long Position { get; private set; }

    /// <summary>The place behind the last of them.</summary>
    internal long End { get; private set; }

    internal ReadOnlyMemory<float> Samples { get; private set; }

    /// <summary>Decodes on until there are samples; false at the end of the track.</summary>
    internal bool TryNext(CancellationToken cancellationToken)
    {
        int channels = _decoder.Channels;
        while (TryRead(out MediaPacket packet, cancellationToken))
        {
            if (!packet.CodecData.IsEmpty)
                Change(packet.CodecData);
            long time = Math.Clamp(MediaTimeBase.Scale(packet.Time, _track.TimeBase, _frames), -Farthest, Farthest),
                told = MediaTimeBase.Scale(packet.Duration, _track.TimeBase, _frames);
            // Behind a gap it must sound as it does when the gap was sought.
            if (_decoder.BlendsPackets && _following is { } following && Math.Abs(time - following) > _slack)
                _decoder.Reset();
            // What cannot be decoded leaves a gap before the next packet.
            if (!_decoder.TryDecode(packet.Data.Span, out ReadOnlySpan<float> samples))
                continue;
            int count = samples.Length / channels;
            // Vorbis gives nothing for the first packet, whose time then says nothing.
            if (count == 0)
            {
                _following = _reader.Format == MediaFormat.Ogg ? time + told : null;
                continue;
            }

            long place = _isPlaced && Math.Abs(time - _shift - End) <= _slack ? End : Settle(time, count);
            _following = place + _shift + count;
            _isPlaced = true;
            // The end of a track may be told as a packet that is shorter than what it holds. That it is 0 can mean in others that
            // the file does not say.
            bool isKnown = packet.Duration > 0 || _reader.Format is MediaFormat.Ogg or MediaFormat.Matroska;
            if (packet.Cut > 0)
                count = (int)
                    Math.Max(count - MediaTimeBase.Scale(packet.Cut, MediaTimeBase.PerSecond(1_000_000_000), _frames), 0);
            else if (isKnown && told < count - _tick)
                count = (int)told;
            (Position, End) = (place, place + count);
            if (count == 0)
                continue;
            if (_held.Length < count * channels)
                _held = new float[count * channels];
            samples[..(count * channels)].CopyTo(_held);
            Samples = _held.AsMemory(0, count * channels);
            return true;
        }

        return false;
    }

    private bool TryRead(out MediaPacket packet, CancellationToken cancellationToken)
    {
        try
        {
            return _reader.TryRead(out packet, cancellationToken);
        }
        catch (ImageLimitExceededException exceeded)
        {
            throw new AudioLimitExceededException(exceeded.Message);
        }
    }

    /// <summary>Goes back to the first packet.</summary>
    internal void Rewind(CancellationToken cancellationToken)
    {
        _reader.Rewind(cancellationToken);
        Forget();
    }

    /// <summary>Goes to a packet so far before a place that the place is right once it is decoded.</summary>
    internal void Approach(long frame, CancellationToken cancellationToken)
    {
        long from = frame + _shift - _decoder.LeadFrames - _slack;
        if (from <= 0)
        {
            Rewind(cancellationToken);
            return;
        }

        _reader.Seek(_frames.ToTimeSpan(from), cancellationToken);
        Forget();
    }

    public void Dispose() => _reader.Dispose();

    // Where the file begins, as its first packet says; as late as can be when that is one of this track.
    private long FindBegin()
    {
        long begin = 0;
        try
        {
            if (_reader.TryRead(out MediaPacket first))
                begin =
                    first.Track == _track.Index
                        ? Farthest
                        : Math.Max(MediaTimeBase.Scale(first.Time, _reader.Tracks[first.Track].TimeBase, _frames), 0);
        }
        catch (FileFormatException)
        {
            // Another track may be damaged, and this one is still heard.
        }

        return begin;
    }

    private void Forget()
    {
        _decoder.Reset();
        (_isPlaced, _changed, _following) = (false, 0, null);
        (Position, End) = (0, 0);
    }

    private long EndOf(long time) => Math.Max(Math.Min(time, Farthest) - _shift, 0);

    // Finds the place that a rounded time stands for, knowing that most codecs have packets of one length.
    private long Settle(long place, int count)
    {
        if (_origin is null)
        {
            // Sound that should begin before the time 0, or at it, may be told to begin a little later.
            long late = place + _decoder.Delay;
            if (late > 0 && late <= _late + _decoder.Delay || late < 0 && -late <= _tick && _decoder.Delay > 0)
                _shift = late;
            else if (late > 0)
                _shift = Math.Min(late, _begin);
            (_origin, _packetFrames) = (place - _shift, _decoder.HasEqualPackets ? count : 0);
        }

        place -= _shift;
        if (_packetFrames == 0)
            return place;
        long whole = (long)Math.Round((double)(place - _origin.Value) / _packetFrames) * _packetFrames + _origin.Value;
        return Math.Abs(whole - place) <= _tick ? whole : place;
    }

    // Files that were put behind each other begin anew.
    private void Change(ReadOnlyMemory<byte> data)
    {
        const int ChannelBytes = 2048,
            FreeBytes = 1 << 20,
            ValuesPerByte = 256;
        // A small file must not make many decoders, or large ones.
        _changed += data.Length + (long)ChannelBytes * _decoder.Channels;
        if (_changed > _length + FreeBytes)
            throw new AudioLimitExceededException("The sound of the file begins anew more often than a file of its size should.");
        AudioLimits limits = _options.Limits with
        {
            MaxCodebookValues = Math.Min(_options.Limits.MaxCodebookValues, (long)ValuesPerByte * data.Length),
        };
        AudioPacketDecoder? next = _create(_track with { CodecData = data }, _options with { Limits = limits });
        if (next is null || next.Channels != _decoder.Channels || next.SampleRate != _decoder.SampleRate)
            throw new UnsupportedFormatException("The file changes its channels or its sample rate, which is not supported.");
        _decoder = next;
        (_isPlaced, _following) = (false, null);
        // Nothing is known of how long its packets are.
        _packetFrames = 0;
    }
}
