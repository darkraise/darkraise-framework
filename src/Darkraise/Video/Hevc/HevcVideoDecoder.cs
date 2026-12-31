using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Video.Hevc;

/// <summary>
/// Decodes the units of a stream of HEVC to pictures, in the order in which they are shown. The blocks are decoded by the decoder of
/// HEIC; here are the pictures that others are made from (ITU-T H.265, 8.1 and 8.3).
/// </summary>
internal sealed class HevcVideoDecoder : IUnitDecoder
{
    private const int EndOfSequence = 36,
        EndOfStream = 37;

    // The most pictures of a packet. It has one, and small ones that were put together do no harm.
    private const int MostPictures = 32,
        LeastPictures = 4;

    private readonly VideoLimits _limits;
    private readonly int _threads;
    private readonly HevcHeaderReader _headers = new(isVideo: true);
    private readonly HevcFrames _frames;
    private readonly List<HevcMotionField> _motions = [];
    private PicturePool<ushort>? _pictures;
    private HevcSps? _sequence;
    private HevcPictureMaps? _maps;
    private TimeSpan _time;
    private TimeSpan _duration;

    // How many pictures the packet has so far.
    private int _begun;

    // The picture that is decoded; null between pictures and while one is left out.
    private HevcFrame? _frame;
    private HevcPictureDecoder? _decoder;

    // Whether the next picture begins a sequence, and whether those are left out that need pictures from before it.
    private bool _isBegun;
    private bool _isEnded = true;
    private bool _leavesOutLeading;

    // Where decoding began at a picture that is no key: its place in the order, and that from which on all is right.
    private int? _firstOrder;
    private int _settlesAt;

    // How much later all is right when decoding begins at the next picture; null when the stream does not say that it can.
    private int? _recovery;

    // The slice whose lists were made last, and they.
    private HevcSliceHeader? _listed;
    private HevcSliceReferences? _lists;

    // PicOrderCntVal of the last picture with which counting goes on.
    private int _orderBefore;

    internal HevcVideoDecoder(VideoLimits limits, int threads, Action<HevcFrame> show)
    {
        (_limits, _threads) = (limits, threads);
        _frames = new HevcFrames(show, LetGo);
    }

    /// <inheritdoc />
    public bool NeedsOthers { get; private set; }

    /// <inheritdoc />
    public bool HasDecoded { get; private set; }

    /// <inheritdoc />
    public void BeginPacket(TimeSpan time, TimeSpan duration) =>
        (_time, _duration, _begun, _recovery, NeedsOthers) = (time, duration, 0, null, false);

    /// <inheritdoc />
    public void Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;
        HevcNalUnit unit = HevcNalUnit.Parse(data);
        if (unit.LayerId == 0 && unit.Type is EndOfSequence or EndOfStream)
        {
            EndPicture();
            _isEnded = true;
            return;
        }

        // Streams that are refreshed bit by bit have no key pictures, and say where decoding can begin.
        if (!_isBegun && unit.LayerId == 0 && unit.Type == HevcNalTypes.PrefixSei)
            _recovery = HevcSei.ReadRecovery(unit) ?? _recovery;
        if (_headers.Accept(unit, CancellationToken.None) is not { } segment)
            return;
        if (segment.FirstInPicture)
        {
            EndPicture();
            BeginPicture(segment, unit);
        }

        if (_frame is null)
            return;
        // The parts of a slice have the same lists.
        if (segment.Header != _listed)
        {
            _lists = segment.Header.Inter is { } inter ? _frames.MakeLists(inter, _frame.Order) : null;
            _listed = segment.Header;
        }

        _decoder!.Decode(segment, unit, _lists, CancellationToken.None);
    }

    private void BeginPicture(HevcSliceSegment segment, HevcNalUnit unit)
    {
        HevcSliceHeader header = segment.Header;
        bool isKey = unit.Type is >= HevcNalTypes.BlaWLp and <= HevcNalTypes.ReservedIrap23,
            // Where streams are joined, a CRA picture may have another SPS without an end before it.
            isJoined = !_isEnded && unit.Type == HevcNalTypes.CraNut && segment.Pps.Sps != _sequence,
            beginsSequence = isKey && (_isEnded || isJoined || unit.Type != HevcNalTypes.CraNut),
            isRefreshed = !_isBegun && !isKey;
        if (isRefreshed && _recovery is null)
        {
            NeedsOthers = true;
            return;
        }

        if (isKey)
            _leavesOutLeading = beginsSequence;
        else if (_leavesOutLeading && HevcNalTypes.IsSkippedLeading(unit.Type))
            return;

        HevcSps sequence = segment.Pps.Sps;
        long pixels = (long)sequence.Width * sequence.Height;
        if (++_begun > LeastPictures * Math.Clamp(_limits.MaxPixels / pixels, 1, MostPictures / LeastPictures))
            throw new MalformedFileException("A packet of HEVC has too many pictures.");
        if (beginsSequence)
        {
            // C.5.2.2 drops what waits before a CRA picture, whatever its flag says.
            if (segment.NoOutputOfPriorPics || (unit.Type == HevcNalTypes.CraNut && !isJoined))
                _frames.Clear();
            else
                _frames.ShowAll();
        }

        Use(sequence, beginsSequence || isRefreshed);
        int order = CountOrder(header, sequence, unit, beginsSequence || isRefreshed);
        if (isRefreshed)
            (_firstOrder, _settlesAt) = (order, unchecked(order + _recovery!.Value));
        else if (beginsSequence)
            _firstOrder = null;
        // Gray frames stand for those from before the place where decoding began.
        _frames.Mark(
            header,
            order,
            1 << sequence.Log2MaxPicOrderCntLsb,
            wanted => wanted < _firstOrder ? MakeGray(sequence, wanted) : null
        );
        _frames.MakeRoom(sequence);
        (_isBegun, _isEnded, _recovery) = (true, false, null);

        bool isWhole = _firstOrder is null || order >= _settlesAt;
        _frame = MakeFrame(sequence, order, header.PicOutput && isWhole, isKey);
        _listed = null;
        _maps!.Begin(segment.Pps, _frame.Picture);
        if (_decoder is null)
            _decoder = new HevcPictureDecoder(_maps, null, _threads);
        else
            _decoder.Begin();
    }

    private void Use(HevcSps sequence, bool mayChange)
    {
        if (sequence == _sequence)
            return;
        if (!mayChange)
            throw new MalformedFileException("The kind of HEVC changes in the middle of a sequence.");
        (_sequence, _maps, _pictures) = (null, null, null);
        _motions.Clear();
        // What is shown, or more where more is cut off than fills the last blocks.
        int filling = (1 << sequence.Log2MinCbSize) - 1;
        _limits.Check(
            Math.Max(sequence.Width - sequence.CropLeft - sequence.CropRight, sequence.Width - filling),
            Math.Max(sequence.Height - sequence.CropTop - sequence.CropBottom, sequence.Height - filling)
        );
        if (sequence.ChromaFormatIdc != 0 && sequence.BitDepthLuma != sequence.BitDepthChroma)
            throw new UnsupportedFormatException("HEVC whose brightness and colours have different depths is not supported.");
        (int, int) size = (sequence.Width, sequence.Height),
            color = (sequence.Width / 2, sequence.Height / 2);
        _pictures = new PicturePool<ushort>(sequence.ChromaFormatIdc == 0 ? [size] : [size, color, color]);
        _maps = new HevcPictureMaps(sequence);
        _decoder = null;
        _sequence = sequence;
    }

    // PicOrderCntVal, 8.3.1.
    private int CountOrder(HevcSliceHeader header, HevcSps sequence, HevcNalUnit unit, bool beginsSequence)
    {
        int most = 1 << sequence.Log2MaxPicOrderCntLsb,
            low = header.PicOrderCntLsb,
            high = 0;
        if (!beginsSequence)
        {
            int lowBefore = _orderBefore & most - 1;
            high = _orderBefore - lowBefore;
            if (low < lowBefore && lowBefore - low >= most / 2)
                high = unchecked(high + most);
            else if (low > lowBefore && low - lowBefore > most / 2)
                high = unchecked(high - most);
        }

        int order = unchecked(high + low);
        if (unit.TemporalId == 0 && !HevcNalTypes.IsLeadingOrUnused(unit.Type))
            _orderBefore = order;
        return order;
    }

    private HevcFrame MakeGray(HevcSps sequence, int order)
    {
        HevcFrame frame = MakeFrame(sequence, order, false, false);
        foreach (ushort[] plane in frame.Samples.Planes)
            plane.AsSpan().Fill((ushort)(1 << (sequence.BitDepthLuma - 1)));
        return frame;
    }

    private HevcFrame MakeFrame(HevcSps sequence, int order, bool isShown, bool isKey)
    {
        Picture<ushort> samples = _pictures!.Take();
        HevcMotionField motion;
        if (_motions.Count > 0)
        {
            motion = _motions[^1];
            _motions.RemoveAt(_motions.Count - 1);
        }
        else
        {
            int unitsWide = sequence.Width >> 2;
            motion = new HevcMotionField(
                unitsWide,
                unitsWide * (sequence.Height >> 2),
                sequence.Log2CtbSize,
                sequence.PicWidthInCtbs,
                sequence.PicSizeInCtbs
            );
        }

        motion.Clear();
        bool hasColors = samples.Planes.Length > 1;
        var picture = new HevcPicture(
            sequence,
            samples.Planes[0],
            hasColors ? samples.Planes[1] : null,
            hasColors ? samples.Planes[2] : null
        )
        {
            Motion = motion,
            Order = order,
        };
        return new HevcFrame(samples, picture)
        {
            IsWaiting = isShown,
            IsKey = isKey,
            Time = _time,
            Duration = _duration,
        };
    }

    private void LetGo(HevcFrame frame)
    {
        frame.Samples.Release();
        if (frame.Picture.Sps == _sequence)
            _motions.Add(frame.Picture.Motion!);
    }

    /// <inheritdoc />
    public void EndPicture()
    {
        if (_frame is not { } frame)
            return;
        _maps!.CheckComplete();
        HevcDeblocking.Deblock(frame.Picture, _maps, _threads, CancellationToken.None);
        HevcSaoFilter.Apply(frame.Picture, _maps, _threads, CancellationToken.None);
        (_frame, HasDecoded) = (null, true);
        _frames.Add(frame, _sequence!);
    }

    /// <inheritdoc />
    public void Finish()
    {
        EndPicture();
        _frames.ShowAll();
    }

    /// <inheritdoc />
    public void BeginAnew()
    {
        LeavePicture();
        _frames.ShowAll();
        Forget();
    }

    /// <inheritdoc />
    public void Forget()
    {
        LeavePicture();
        _frames.Clear();
        _headers.Forget();
        (_isBegun, _isEnded, _firstOrder, _recovery) = (false, true, null, null);
    }

    private void LeavePicture()
    {
        if (_frame is { } frame)
            LetGo(frame);
        _frame = null;
    }
}
