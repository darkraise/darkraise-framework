using Darkraise.Imaging;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Video;

/// <summary>Decodes the units of a stream of H.264 or HEVC to frames, in the order in which they are shown.</summary>
internal interface IUnitDecoder
{
    /// <summary>Whether the packet has a picture that is made from others before decoding has begun.</summary>
    bool NeedsOthers { get; }

    /// <summary>Whether a whole picture has been decoded.</summary>
    bool HasDecoded { get; }

    /// <summary>Tells when the pictures of the next units are shown.</summary>
    void BeginPacket(TimeSpan time, TimeSpan duration);

    /// <summary>Decodes one unit.</summary>
    void Decode(ReadOnlySpan<byte> unit);

    /// <summary>Ends the picture whose units came last.</summary>
    void EndPicture();

    /// <summary>Shows what still waits, at the end of the stream.</summary>
    void Finish();

    /// <summary>Shows what is whole, and leaves out all up to the next picture with which decoding can begin.</summary>
    void BeginAnew();

    /// <summary>Forgets everything but the sets.</summary>
    void Forget();
}

/// <summary>Decodes the packets of a track of H.264 or HEVC.</summary>
internal sealed class UnitPacketDecoder : VideoPacketDecoder
{
    // Sets of more bytes are read only once. Those of real tracks have some hundreds.
    private const int MostSetBytes = 16_384;

    private readonly IUnitDecoder _decoder;
    private readonly Predicate<byte> _isSet;

    // The sets of the track, and whether packets brought others since they were read last.
    private readonly List<byte[]> _sets = [];
    private bool _hasOtherSets;

    // How many bytes the length before a unit has; 0 when units stand behind start codes.
    private readonly int _lengthSize;

    /// <summary>Makes a decoder for a track, whose record of sets, if there is one, says how long the lengths are.</summary>
    internal UnitPacketDecoder(
        string codec,
        MediaTrack track,
        VideoDecodeOptions options,
        int lengthSize,
        Func<ReadOnlySpan<byte>, List<byte[]>> setsOf,
        Predicate<byte> isSet,
        Func<Action<VideoFrame>, IUnitDecoder> create
    )
        : base(codec, track, options)
    {
        (_decoder, _isSet) = (create(Show), isSet);
        ReadOnlySpan<byte> config = track.CodecData.Span;
        if (!HasRecord(config))
            return;
        _lengthSize = lengthSize;
        _sets = setsOf(config);
        foreach (byte[] set in _sets)
            _decoder.Decode(set);
        if (_sets.Sum(set => (long)set.Length) > MostSetBytes)
            _sets.Clear();
    }

    // Without one the track begins with a start code, or with nothing.
    private static bool HasRecord(ReadOnlySpan<byte> config) => config.Length > 0 && config[0] == 1;

    private protected override bool TryDecodeNext(in MediaPacket packet)
    {
        ReadOnlySpan<byte> data = packet.Data.Span;
        _decoder.BeginPacket(TimeOf(packet.Time), TimeOf(packet.Duration));
        try
        {
            List<Range> units =
                (_lengthSize == 0 ? NalUnits.Find(data) : NalUnits.Split(data, _lengthSize))
                ?? throw new MalformedFileException($"The units of a packet of {Codec} do not fit into it.");
            foreach (Range unit in units)
            {
                _hasOtherSets |= !data[unit].IsEmpty && _isSet(data[unit][0]);
                _decoder.Decode(data[unit]);
            }

            _decoder.EndPicture();
            return !_decoder.NeedsOthers;
        }
        catch (FileFormatException error)
            when (error is MalformedFileException || (error is UnsupportedFormatException && _decoder.HasDecoded))
        {
            // What was supported before and is not now is damaged.
            _decoder.BeginAnew();
            ReadSetsAgain();
            return false;
        }
    }

    private protected override void FinishLast()
    {
        try
        {
            _decoder.Finish();
        }
        catch (MalformedFileException)
        {
            _decoder.BeginAnew();
        }
    }

    private protected override void Forget()
    {
        _decoder.Forget();
        ReadSetsAgain();
    }

    // A key packet has all sets that differ from those of the track, so that others from elsewhere are not needed any more.
    private void ReadSetsAgain()
    {
        if (!_hasOtherSets)
            return;
        _hasOtherSets = false;
        foreach (byte[] set in _sets)
            _decoder.Decode(set);
    }
}
