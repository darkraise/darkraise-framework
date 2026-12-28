using Darkraise.Imaging;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.H264;

/// <summary>Decodes the units of a stream of H.264 to pictures, in the order in which they are shown.</summary>
internal sealed class H264Decoder
{
    private const int Slice = 1;
    private const int FirstPartition = 2;
    private const int LastPartition = 4;
    private const int Remark = 6;

    // The most pictures of a packet. It has one, or two fields, and small ones that were put together do no harm.
    private const int MostPictures = 32;
    private const int LeastPictures = 4;

    // The most bytes of sets of a packet that are read again because their sequence changed.
    private const int MostReread = 1 << 22;

    private readonly VideoLimits _limits;
    private readonly int _threads;
    private readonly Action<H264Frame, H264Sequence> _show;
    private readonly H264Bits _bits = new();
    private readonly H264SliceDecoder _slices;
    private readonly H264References _references;

    // The sets as they were told, and what they say.
    private readonly byte[]?[] _toldSequences = new byte[]?[H264Sequence.MostSets];
    private readonly byte[]?[] _toldSets = new byte[]?[H264PictureSet.MostSets];
    private readonly H264Sequence?[] _sequences = new H264Sequence?[H264Sequence.MostSets];
    private readonly H264PictureSet?[] _sets = new H264PictureSet?[H264PictureSet.MostSets];

    // The sets whose sequence changed since they were read.
    private readonly HashSet<int> _oldSets = [];
    private int _reread;

    private readonly H264Reference?[][] _lists = [new H264Reference?[33], new H264Reference?[33]];
    private readonly List<H264Motion> _motions = [];
    private PicturePool<ushort>? _pictures;
    private H264Sequence? _sequence;
    private H264Picture? _picture;
    private H264PictureSmoother? _smoother;
    private int _nextId;
    private TimeSpan _time;
    private TimeSpan _duration;

    // How many pictures the packet has so far.
    private int _begun;

    // The last slice of the picture that is decoded; null between pictures.
    private H264Slice? _slice;
    private bool _isSecond;

    // The last slice of a picture that is left out.
    private H264Slice? _leftOut;

    // The frame whose other field is still to come.
    private H264Frame? _half;
    private H264Slice? _halfSlice;

    // Whether decoding has begun, and before which place in the order pictures need others from before.
    private bool _isBegun;
    private int? _firstOrder;

    // In how many frames all is right when decoding begins at the next picture; null when it does not say so. And after begun so, at
    // which number, and how many are left to it.
    private int? _recovery;
    private int? _settlesAt;
    private int _leftToSettle;

    internal H264Decoder(VideoLimits limits, int threads, Action<H264Frame, H264Sequence> show)
    {
        (_limits, _threads, _show, _slices) = (limits, threads, show, new H264SliceDecoder(_bits));
        _references = new H264References(Show, LetGo);
    }

    /// <summary>Tells when the pictures of the next units are shown.</summary>
    internal void BeginPacket(TimeSpan time, TimeSpan duration) =>
        (_time, _duration, _begun, _reread, _leftOut, NeedsOthers) = (time, duration, 0, 0, null, false);

    /// <summary>Whether the packet has a picture that is made from others before decoding has begun.</summary>
    internal bool NeedsOthers { get; private set; }

    /// <summary>Decodes one unit.</summary>
    internal void Decode(ReadOnlySpan<byte> unit)
    {
        if (unit.IsEmpty)
            return;
        int kind = H264Config.KindOf(unit[0]);
        switch (kind)
        {
            case Slice or H264Config.KeySlice:
                DecodeSlice(unit, kind);
                break;
            case >= FirstPartition and <= LastPartition:
                throw new UnsupportedFormatException("H.264 whose slices are divided is not supported.");
            case Remark:
                ReadRemark(unit);
                break;
            case H264Config.SequenceSet:
                ReadSequence(unit);
                break;
            case H264Config.PictureSet:
                ReadPictureSet(unit);
                break;
        }
    }

    // Streams without key pictures say where decoding can begin (D.2.8).
    private void ReadRemark(ReadOnlySpan<byte> unit)
    {
        const int Recovery = 6,
            MostFrames = 1 << 16;
        if (_isBegun)
            return;
        _bits.Load(unit[1..]);
        while (_bits.HasMore)
        {
            int kind = ReadLong(),
                length = ReadLong();
            if (kind == Recovery)
            {
                _recovery = _bits.ReadUnsigned(MostFrames);
                return;
            }

            if (length > _bits.Length)
                return;
            _bits.Skip(length * 8);
        }

        int ReadLong()
        {
            int sum = 0,
                next;
            do
            {
                next = _bits.HasMore ? (int)_bits.Read(8) : 0;
                sum += next;
            } while (next == byte.MaxValue && sum <= _bits.Length);
            return sum;
        }
    }

    private void ReadSequence(ReadOnlySpan<byte> unit)
    {
        _bits.Load(unit[1..]);
        H264Sequence sequence = H264Sequence.Read(_bits);
        // Most streams repeat them before every key picture.
        if (_toldSequences[sequence.Id] is { } told && unit.SequenceEqual(told))
            return;
        EndPicture();
        (_toldSequences[sequence.Id], _sequences[sequence.Id]) = (unit.ToArray(), sequence);
        for (int i = 0; i < _sets.Length; i++)
        {
            if (_sets[i]?.SequenceId == sequence.Id)
                _oldSets.Add(i);
        }
    }

    // What a set says depends on its sequence.
    private void RenewSetOf(ReadOnlySpan<byte> slice)
    {
        const int MostBytes = 40;
        if (_oldSets.Count == 0)
            return;
        _bits.Load(slice[1..Math.Min(slice.Length, MostBytes)]);
        _bits.ReadUnsigned();
        _bits.ReadUnsigned();
        int id = _bits.ReadUnsigned(H264PictureSet.MostSets - 1);
        if (!_oldSets.Contains(id))
            return;
        byte[] told = _toldSets[id]!;
        _reread += told.Length;
        if (_reread > MostReread)
            throw new MalformedFileException("The sets of H.264 change too often within a packet.");
        _bits.Load(told.AsSpan(1));
        _sets[id] = H264PictureSet.Read(_bits, _sequences, out _);
        _oldSets.Remove(id);
    }

    private void ReadPictureSet(ReadOnlySpan<byte> unit)
    {
        _bits.Load(unit[1..]);
        H264PictureSet set = H264PictureSet.Read(_bits, _sequences, out int id);
        if (_toldSets[id] is { } told && unit.SequenceEqual(told))
            return;
        EndPicture();
        (_toldSets[id], _sets[id]) = (unit.ToArray(), set);
        _oldSets.Remove(id);
    }

    private void DecodeSlice(ReadOnlySpan<byte> unit, int kind)
    {
        const int MostSlices = 65536;
        RenewSetOf(unit);
        _bits.Load(unit[1..]);
        H264Slice slice = H264Slice.Read(_bits, kind, unit[0] >> 5 & 3, _sequences, _sets);
        // What is sent twice is decoded once.
        if (slice.IsSpare)
            return;
        if (_slice is { } last && BeginsPicture(last, slice))
            EndPicture();
        if (_slice is null)
        {
            if (_leftOut is { } left && !BeginsPicture(left, slice))
                return;
            _leftOut = null;
            if (!BeginPicture(slice))
            {
                _leftOut = slice;
                return;
            }
        }

        if (_picture!.Slices.Count >= MostSlices)
            throw new MalformedFileException("A picture of H.264 has too many slices.");
        if (_slice is { Set.Groups: not null } && slice.Set.Groups is not null && _slice.GroupCycle != slice.GroupCycle)
            throw new MalformedFileException("The groups of slices of H.264 change within a picture.");
        _slice = slice;
        _references.MakeLists(slice, _picture.Frame, _picture.Fields, _lists);
        int units = slice.Sequence.HasOnlyFrames ? _picture.Rows : _picture.Rows / 2;
        _slices.Decode(slice, _picture, _lists, slice.Set.Groups?.Share(_picture.Columns, units, slice.GroupCycle));
    }

    // Whether a slice belongs to another picture than the one before (7.4.1.2.4).
    private static bool BeginsPicture(H264Slice last, H264Slice next) =>
        last.FrameNumber != next.FrameNumber
        || last.SetId != next.SetId && last.Sequence != next.Sequence
        || last.IsField != next.IsField
        || last.IsBottom != next.IsBottom
        || last.IsReference != next.IsReference
        || last.IsKey != next.IsKey
        || last.KeyId != next.KeyId
        || last.Order != next.Order
        || last.OrderFromTopToBottom != next.OrderFromTopToBottom
        || last.OrderDelta != next.OrderDelta;

    // Gives false for a picture that is left out.
    private bool BeginPicture(H264Slice slice)
    {
        int fields =
            !slice.IsField ? H264Frame.Both
            : slice.IsBottom ? H264Frame.Bottom
            : H264Frame.Top;
        bool isSecond =
            _half is not null
            && slice.IsField
            && _half.Coded == H264Frame.Both - fields
            // The number of a field with which counting began anew is 0.
            && _half.Number == slice.FrameNumber
            && _sequence == slice.Sequence
            && !slice.IsKey;
        if (!isSecond)
            EndHalf();
        if (!_isBegun)
        {
            if (slice.Kind != H264SliceKind.I && !slice.IsKey && _recovery is null)
            {
                NeedsOthers = true;
                return false;
            }

            _references.Clear();
        }

        long pixels = slice.Sequence.Columns * slice.Sequence.Rows * 256L;
        if (++_begun > LeastPictures * Math.Clamp(_limits.MaxPixels / pixels, 1, MostPictures / LeastPictures))
            throw new MalformedFileException("A packet of H.264 has too many pictures.");
        if (slice.IsKey)
            _references.ShowAll();
        Use(slice.Sequence, slice.IsKey || !_isBegun);
        if (!isSecond)
            _references.FillGap(slice, MakeMissing);
        (int top, int bottom) = _references.CountOrder(slice);
        int order = fields switch
        {
            H264Frame.Both => Math.Min(top, bottom),
            H264Frame.Top => top,
            _ => bottom,
        };
        if (!_isBegun)
        {
            (_isBegun, _firstOrder) = (true, slice.IsKey ? null : order);
            if (!slice.IsKey && _recovery is { } left && (left > 0 || slice.Kind != H264SliceKind.I))
                BeginWithout(slice, order, left);
        }
        else if (slice.IsKey)
            (_firstOrder, _settlesAt) = (null, null);
        else if (_firstOrder is { } first && order < first && !isSecond)
            return false;
        _recovery = null;
        if (!isSecond && _settlesAt is { } end)
            Settle(slice, order, end);

        H264Frame frame = isSecond ? _half! : MakeFrame();
        _references.Current = frame;
        frame.Coded |= fields;
        frame.SetOrders(fields, top, bottom);
        frame.Number = slice.FrameNumber;
        if (!isSecond)
        {
            (frame.IsKey, frame.IsOfFields, frame.Time, frame.Duration) = (slice.IsKey, slice.IsField, _time, _duration);
            frame.IsHidden = _settlesAt is not null;
        }

        _picture!.Begin(frame, fields);
        (_isSecond, _half, _halfSlice) = (isSecond, null, null);
        return true;
    }

    // Gray frames stand for those from before.
    private void BeginWithout(H264Slice slice, int order, int left)
    {
        int most = 1 << slice.Sequence.FrameNumberBits;
        (_settlesAt, _leftToSettle) = ((slice.FrameNumber + left) % most, left);
        for (int i = 1; i <= slice.Sequence.References; i++)
        {
            H264Frame frame = MakeFrame();
            foreach (ushort[] plane in frame.Samples!.Planes)
                plane.AsSpan().Fill((ushort)(1 << slice.Sequence.Depth - 1));
            frame.Motion.Clear();
            frame.Coded = H264Frame.Both;
            frame.Number = (slice.FrameNumber - i + most) % most;
            frame.SetOrders(H264Frame.Both, order - 2 * i, order - 2 * i);
            _references.Add(frame);
        }
    }

    // From the picture on that has the number, all that is shown behind it is right.
    private void Settle(H264Slice slice, int order, int end)
    {
        int most = 1 << slice.Sequence.FrameNumberBits,
            left = (end - slice.FrameNumber + most) % most;
        if (left == 0 || left > _leftToSettle)
        {
            (_settlesAt, _firstOrder) = (null, order);
            _references.Reveal(order);
        }
        else
            _leftToSettle = left;
    }

    private void Use(H264Sequence sequence, bool mayChange)
    {
        if (sequence == _sequence)
            return;
        if (_sequence is { } last && !sequence.IsPictureLike(last))
        {
            if (!mayChange)
                throw new MalformedFileException("The size of H.264 changes in the middle of a sequence.");
            _references.ShowAll();
            _references.Clear();
            (_sequence, _picture, _pictures) = (null, null, null);
            _motions.Clear();
        }

        _limits.Check(sequence.Width, sequence.Height);
        // Without what fills the last macroblocks.
        _limits.Check(sequence.Columns * 16 - 15, sequence.Rows * 16 - (sequence.HasOnlyFrames ? 15 : 31));
        _sequence = sequence;
        (int Width, int Height) size = (sequence.Columns * 16, sequence.Rows * 16),
            color = (sequence.Chroma == 3 ? size.Width : size.Width / 2, sequence.Chroma == 1 ? size.Height / 2 : size.Height);
        _pictures ??= new PicturePool<ushort>(sequence.Chroma == 0 ? [size] : [size, color, color]);
        _picture = new H264Picture(sequence);
        _smoother = new H264PictureSmoother(_picture, _threads);
    }

    private H264Frame MakeFrame() => new(_nextId = _nextId + 1 & 0xFFFFFF, _pictures!.Take(), TakeMotion());

    private H264Frame MakeMissing() => new(_nextId = _nextId + 1 & 0xFFFFFF, null, TakeMotion());

    private H264Motion TakeMotion()
    {
        if (_motions.Count == 0)
            return new H264Motion(_sequence!.Columns * _sequence.Rows);
        H264Motion motion = _motions[^1];
        _motions.RemoveAt(_motions.Count - 1);
        return motion;
    }

    private void LetGo(H264Frame frame)
    {
        frame.Samples?.Release();
        _motions.Add(frame.Motion);
    }

    private void Show(H264Frame frame)
    {
        if (!frame.IsHidden)
            _show(frame, _sequence!);
    }

    /// <summary>Ends the picture whose units came last.</summary>
    internal void EndPicture()
    {
        if (_slice is not { } slice)
            return;
        H264Picture picture = _picture!;
        if (picture.Decoded != picture.Wanted)
            throw new MalformedFileException("A part of a picture of H.264 is missing.");
        _slice = null;
        // Counting begins anew, so that later pictures may stand before the first one.
        if (slice.Marks?.Exists(mark => mark.Kind == H264References.RestartKind) == true)
            _firstOrder = null;
        _smoother!.Smooth();
        H264Frame frame = picture.Frame;
        _references.Mark(slice, frame, picture.Fields, _isSecond);
        if (frame.Coded == H264Frame.Both)
        {
            _references.Current = null;
            _references.Finish(frame, slice.Sequence);
        }
        else
            (_half, _halfSlice) = (frame, slice);
    }

    // A field without its other one is shown with each of its rows twice.
    private void EndHalf()
    {
        if (_half is not { } frame)
            return;
        Picture<ushort> samples = frame.Samples!;
        int from = frame.Coded == H264Frame.Top ? 0 : 1;
        for (int plane = 0; plane < samples.Planes.Length; plane++)
        {
            (int width, int height) = samples.Sizes[plane];
            for (int y = 0; y < height; y += 2)
                samples
                    .Planes[plane]
                    .AsSpan((y + from) * width, width)
                    .CopyTo(samples.Planes[plane].AsSpan((y + 1 - from) * width));
        }

        _references.Current = null;
        _references.Finish(frame, _halfSlice!.Sequence);
        (_half, _halfSlice) = (null, null);
    }

    /// <summary>Shows what still waits, at the end of the stream.</summary>
    internal void Finish()
    {
        EndPicture();
        EndHalf();
        _references.ShowAll();
    }

    /// <summary>Shows what is whole, and leaves out all up to the next picture with which decoding can begin.</summary>
    internal void BeginAnew()
    {
        LeavePicture();
        EndHalf();
        _references.ShowAll();
        Forget();
    }

    /// <summary>Forgets everything but the sets.</summary>
    internal void Forget()
    {
        LeavePicture();
        (_slice, _half, _halfSlice, _leftOut, _isBegun, _firstOrder) = (null, null, null, null, false, null);
        (_recovery, _settlesAt) = (null, null);
        _references.Current = null;
        _references.Clear();
    }

    private void LeavePicture()
    {
        if (_slice is null)
            return;
        _slice = null;
        _references.Current = null;
        if (!_isSecond)
            LetGo(_picture!.Frame);
    }
}
