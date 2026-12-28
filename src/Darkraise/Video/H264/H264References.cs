using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Holds the frames that others are made from, and those that wait to be shown (ITU-T H.264, 8.2.1, 8.2.4, 8.2.5 and C.4).</summary>
internal sealed class H264References(Action<H264Frame> show, Action<H264Frame> letGo)
{
    /// <summary>The command with which counting begins anew.</summary>
    internal const int RestartKind = 5;

    private readonly List<H264Frame> _frames = [];

    // The last picture of any kind.
    private int _numberBefore;
    private int _numberOffset;

    // The last one that others may be made from.
    private int _referenceNumber;
    private int _orderHigh;
    private int _orderLow;
    private bool _isBegun;

    // Which numbers frames of the long term may have.
    private int _mostLong = -1;

    /// <summary>Forgets all frames, without showing those that wait.</summary>
    internal void Clear()
    {
        foreach (H264Frame frame in _frames)
            letGo(frame);
        _frames.Clear();
        _isBegun = false;
        _mostLong = -1;
    }

    /// <summary>Holds a frame that stands for one from before decoding began.</summary>
    internal void Add(H264Frame frame)
    {
        frame.ShortTerm = H264Frame.Both;
        _frames.Add(frame);
    }

    /// <summary>Lets the hidden frames that still wait be shown, if they come behind a place in the order.</summary>
    internal void Reveal(int order)
    {
        foreach (H264Frame frame in _frames.Where(frame => frame.IsWaiting && frame.OrderOf(H264Frame.Both) >= order))
            frame.IsHidden = false;
    }

    /// <summary>Shows all frames that wait.</summary>
    internal void ShowAll()
    {
        while (TryShow(0)) { }
        Clean();
    }

    /// <summary>Tells which frames are missing before a picture, and puts empty ones in their places.</summary>
    internal void FillGap(H264Slice slice, Func<H264Frame> makeMissing)
    {
        int most = 1 << slice.Sequence.FrameNumberBits;
        if (!_isBegun)
        {
            (_isBegun, _referenceNumber, _numberBefore, _numberOffset) = (true, slice.FrameNumber, slice.FrameNumber, 0);
            (_orderHigh, _orderLow) = (0, slice.Order);
            return;
        }

        if (slice.IsKey || slice.FrameNumber == _referenceNumber)
            return;
        int next = (_referenceNumber + 1) % most,
            left = (slice.FrameNumber - next + most) % most;
        for (; left > 0; left--, next = (next + 1) % most)
        {
            _referenceNumber = next;
            // No more than these are held in the end.
            if (left > slice.Sequence.Held)
            {
                Follow(next, most);
                continue;
            }

            (int top, int bottom) = CountOrder(slice, next, isReference: true, 0, 0);
            H264Frame frame = makeMissing();
            frame.Coded = H264Frame.Both;
            frame.Number = next;
            frame.SetOrders(H264Frame.Both, top, bottom);
            Number(next, most);
            Slide(slice.Sequence, null);
            frame.ShortTerm = H264Frame.Both;
            _frames.Add(frame);
        }
    }

    /// <summary>Tells when a picture is shown among the others.</summary>
    internal (int Top, int Bottom) CountOrder(H264Slice slice)
    {
        if (slice.Sequence.OrderKind != 0)
        {
            if (slice.IsKey)
                (_numberOffset, _numberBefore) = (0, slice.FrameNumber);
            return CountOrder(slice, slice.FrameNumber, slice.IsReference, slice.OrderDelta, slice.OrderFromTopToBottom);
        }

        if (slice.IsKey)
            (_orderHigh, _orderLow) = (0, 0);
        int most = 1 << slice.Sequence.OrderBits,
            low = slice.Order,
            high = low < _orderLow && _orderLow - low >= most / 2 ? _orderHigh + most
            : low > _orderLow && low - _orderLow > most / 2 ? _orderHigh - most
            : _orderHigh;
        if (slice.IsReference)
            (_orderHigh, _orderLow) = (high, low);
        return (high + low, high + low + slice.OrderFromTopToBottom);
    }

    // Numbers begin again behind the greatest.
    private void Follow(int number, int most)
    {
        if (_numberBefore > number)
            _numberOffset += most;
        _numberBefore = number;
    }

    // The second and the third way to count (8.2.1.2 and 8.2.1.3).
    private (int Top, int Bottom) CountOrder(H264Slice slice, int number, bool isReference, int delta, int second)
    {
        H264Sequence sequence = slice.Sequence;
        if (sequence.OrderKind == 0)
            return (0, 0);
        Follow(number, 1 << sequence.FrameNumberBits);
        int count = _numberOffset + number;
        if (sequence.OrderKind == 2)
        {
            int order = 2 * count - (isReference ? 0 : 1);
            return (order, order);
        }

        int cycle = sequence.OrderOfReferences.Length,
            expected = 0;
        if (cycle == 0)
            count = 0;
        if (!isReference && count > 0)
            count--;
        if (count > 0)
        {
            int full = (count - 1) / cycle,
                rest = (count - 1) % cycle;
            foreach (int step in sequence.OrderOfReferences)
                expected += full * step;
            foreach (int step in sequence.OrderOfReferences.AsSpan(0, rest + 1))
                expected += step;
        }

        if (!isReference)
            expected += sequence.OrderOfOthers;
        int top = expected + delta;
        return (top, (slice.IsBottom ? expected + delta : top) + sequence.OrderFromTopToBottom + second);
    }

    /// <summary>Makes the lists of what the macroblocks of a slice may be made from.</summary>
    internal void MakeLists(H264Slice slice, H264Frame current, int fields, H264Reference?[][] lists)
    {
        if (slice.Kind == H264SliceKind.I)
            return;
        Number(slice.FrameNumber, 1 << slice.Sequence.FrameNumberBits);
        List<H264Reference> first,
            second = [];
        int order = current.OrderOf(fields);
        if (slice.Kind == H264SliceKind.P)
        {
            first = Collect(
                _frames.Where(frame => IsUsed(frame.ShortTerm, fields)).OrderByDescending(frame => frame.NumberWrapped),
                fields
            );
        }
        else
        {
            // Frames that were left out have no times when those are told.
            H264Frame[] near =
            [
                .. _frames.Where(frame =>
                    IsUsed(frame.ShortTerm, fields) && (frame.Samples is not null || slice.Sequence.OrderKind != 0)
                ),
            ];
            bool isField = fields != H264Frame.Both;
            IEnumerable<H264Frame> before = near.Where(frame => IsBefore(frame)).OrderByDescending(OrderOf),
                after = near.Where(frame => !IsBefore(frame)).OrderBy(OrderOf);
            first = Collect(before.Concat(after), fields);
            second = Collect(after.Concat(before), fields);

            bool IsBefore(H264Frame frame) => isField ? OrderOf(frame) <= order : OrderOf(frame) < order;
        }

        List<H264Reference> far = CollectLongTerm(fields);
        first.AddRange(far);
        second.AddRange(far);
        if (second.Count > 1 && second.SequenceEqual(first))
            (second[0], second[1]) = (second[1], second[0]);
        Order(slice, 0, first, fields, lists[0]);
        if (slice.Kind == H264SliceKind.B)
            Order(slice, 1, second, fields, lists[1]);

        // Of a frame the fields count that others may be made from.
        static int OrderOf(H264Frame frame) => frame.OrderOf(frame.ShortTerm);
    }

    private static bool IsUsed(int marks, int fields) => fields == H264Frame.Both ? marks == H264Frame.Both : marks != 0;

    private List<H264Reference> CollectLongTerm(int fields)
    {
        IOrderedEnumerable<H264Frame> frames = _frames
            .Where(frame => IsUsed(frame.LongTerm, fields))
            .OrderBy(frame => frame.LongIndex);
        return Collect(frames, fields, isLongTerm: true);
    }

    // For a field the fields of both parities take turns, beginning with its own (8.2.4.2.5).
    private static List<H264Reference> Collect(IEnumerable<H264Frame> ordered, int fields, bool isLongTerm = false)
    {
        if (fields == H264Frame.Both)
            return [.. ordered.Select(frame => new H264Reference(frame, fields))];
        H264Frame[] frames = [.. ordered];
        var list = new List<H264Reference>();
        int[] next = [0, 0];
        for (int side = 0; ; side ^= 1)
        {
            int wanted = side == 0 ? fields : H264Frame.Both - fields;
            if (Take(side, wanted))
                continue;
            while (Take(side ^ 1, H264Frame.Both - wanted)) { }
            return list;
        }

        bool Take(int side, int wanted)
        {
            while (next[side] < frames.Length)
            {
                H264Frame frame = frames[next[side]++];
                if (((isLongTerm ? frame.LongTerm : frame.ShortTerm) & wanted) == 0)
                    continue;
                list.Add(new H264Reference(frame, wanted));
                return true;
            }

            return false;
        }
    }

    // Puts what the slice names in front (8.2.4.3).
    private void Order(H264Slice slice, int list, List<H264Reference> begun, int fields, H264Reference?[] target)
    {
        int count = slice.References[list],
            at = 0;
        var made = new H264Reference?[count + 1];
        for (int i = 0; i < Math.Min(count, begun.Count); i++)
            made[i] = begun[i];
        bool isField = fields != H264Frame.Both;
        int most = 1 << slice.Sequence.FrameNumberBits + (isField ? 1 : 0),
            current = isField ? 2 * slice.FrameNumber + 1 : slice.FrameNumber,
            number = current;
        foreach (H264Slice.Command command in slice.Orders[list])
        {
            if (at >= count)
                throw new MalformedFileException("A slice of H.264 orders more references than it has.");
            H264Reference? found;
            if (command.Kind == 2)
                found = Find(command.First, fields, isLongTerm: true);
            else
            {
                long step = command.First + 1L;
                if (step > most)
                    throw new MalformedFileException("A slice of H.264 orders a reference that cannot be.");
                number = (int)((number + (command.Kind == 0 ? -step : step) + most) % most);
                found = Find(number > current ? number - most : number, fields, isLongTerm: false);
            }

            if (found is null)
                throw new MalformedFileException("A slice of H.264 orders a reference that is not there.");
            for (int i = count; i > at; i--)
                made[i] = made[i - 1];
            made[at++] = found;
            for (int from = at, to = at; from <= count; from++)
            {
                if (made[from] != found)
                    made[to++] = made[from];
            }
        }

        made.AsSpan(0, count).CopyTo(target);
        target.AsSpan(count).Clear();
    }

    // Numbers of fields are twice those of their frame, and one more for those of the same parity.
    private H264Reference? Find(int number, int fields, bool isLongTerm)
    {
        bool isField = fields != H264Frame.Both;
        int wanted = !isField || (number & 1) != 0 ? fields : H264Frame.Both - fields,
            ofFrame = isField ? number >> 1 : number;
        foreach (H264Frame frame in _frames)
        {
            int marks = isLongTerm ? frame.LongTerm : frame.ShortTerm;
            if ((marks & wanted) == wanted && (isLongTerm ? frame.LongIndex : frame.NumberWrapped) == ofFrame)
                return new H264Reference(frame, wanted);
        }

        return null;
    }

    private void Number(int current, int most)
    {
        foreach (H264Frame frame in _frames)
            frame.NumberWrapped = frame.Number > current ? frame.Number - most : frame.Number;
    }

    /// <summary>Marks what is held for others after a picture, that picture included (8.2.5).</summary>
    /// <param name="slice">One of its slices.</param>
    /// <param name="current">Its frame.</param>
    /// <param name="fields">Which part of the frame it is.</param>
    /// <param name="isSecond">Whether it is the second field of the frame.</param>
    internal void Mark(H264Slice slice, H264Frame current, int fields, bool isSecond)
    {
        if (!isSecond)
            _frames.Add(current);
        if (!slice.IsReference)
            return;
        _referenceNumber = slice.FrameNumber;
        Number(slice.FrameNumber, 1 << slice.Sequence.FrameNumberBits);
        if (slice.IsKey && !isSecond)
        {
            Forget(current);
            _mostLong = slice.IsKeyLongTerm ? 0 : -1;
        }

        if (slice.IsKey && slice.IsKeyLongTerm)
            (current.LongTerm, current.LongIndex) = (current.LongTerm | fields, 0);
        else if (slice.Marks is null)
        {
            if (!isSecond || current.ShortTerm == 0)
                Slide(slice.Sequence, current);
            current.ShortTerm |= fields;
        }
        else
            Mark(slice, slice.Marks, current, fields);

        // A damaged stream may ask for more.
        while (_frames.Count(frame => frame.ShortTerm != 0 || frame.LongTerm != 0) > Math.Max(slice.Sequence.References, 1))
        {
            H264Frame oldest = _frames
                .Where(frame => frame != current && (frame.ShortTerm != 0 || frame.LongTerm != 0))
                .OrderBy(frame => frame.ShortTerm == 0)
                .ThenBy(frame => frame.NumberWrapped)
                .First();
            (oldest.ShortTerm, oldest.LongTerm) = (0, 0);
        }

        Clean();
    }

    private void Mark(H264Slice slice, List<H264Slice.Command> commands, H264Frame current, int fields)
    {
        int number = fields == H264Frame.Both ? slice.FrameNumber : 2 * slice.FrameNumber + 1;
        bool isLongTerm = false;
        foreach (H264Slice.Command command in commands)
        {
            switch (command.Kind)
            {
                case 1:
                    if (Find(number - (command.First + 1), fields, isLongTerm: false) is { } near)
                        near.Frame.ShortTerm &= ~near.Fields;
                    break;
                case 2:
                    if (Find(command.First, fields, isLongTerm: true) is { } far)
                        far.Frame.LongTerm &= ~far.Fields;
                    break;
                case 3:
                    if (Find(number - (command.First + 1), fields, isLongTerm: false) is not { } moved)
                        break;
                    FreeLong(command.Second, moved.Frame);
                    moved.Frame.ShortTerm &= ~moved.Fields;
                    moved.Frame.LongTerm |= moved.Fields;
                    moved.Frame.LongIndex = command.Second;
                    break;
                case 4:
                    _mostLong = command.First - 1;
                    foreach (H264Frame frame in _frames.Where(frame => frame.LongIndex > _mostLong))
                        frame.LongTerm = 0;
                    break;
                case RestartKind:
                    Restart(current);
                    break;
                case 6:
                    FreeLong(command.First, current);
                    current.LongTerm |= fields;
                    current.LongIndex = command.First;
                    isLongTerm = true;
                    break;
            }
        }

        if (!isLongTerm)
            current.ShortTerm |= fields;
    }

    // Counting begins anew with the picture, as after a key picture.
    private void Restart(H264Frame current)
    {
        Forget(current);
        (_mostLong, _referenceNumber, _numberBefore, _numberOffset) = (-1, 0, 0, 0);
        current.RestartOrders();
        current.Number = 0;
        (_orderHigh, _orderLow) = (0, current.Coded == H264Frame.Bottom ? 0 : current.OrderOf(H264Frame.Top));
        while (TryShow(0)) { }
    }

    private void FreeLong(int index, H264Frame except)
    {
        foreach (H264Frame frame in _frames)
        {
            if (frame.LongTerm != 0 && frame.LongIndex == index && frame != except)
                frame.LongTerm = 0;
        }

        if (except.LongTerm != 0 && except.LongIndex != index)
            except.LongTerm = 0;
    }

    private void Forget(H264Frame except)
    {
        foreach (H264Frame frame in _frames)
        {
            if (frame != except)
                (frame.ShortTerm, frame.LongTerm) = (0, 0);
        }
    }

    // The oldest frame makes room.
    private void Slide(H264Sequence sequence, H264Frame? current)
    {
        H264Frame[] used = [.. _frames.Where(frame => frame != current && (frame.ShortTerm != 0 || frame.LongTerm != 0))];
        if (used.Length < Math.Max(sequence.References, 1))
            return;
        if (used.Where(frame => frame.ShortTerm != 0).MinBy(frame => frame.NumberWrapped) is { } oldest)
            oldest.ShortTerm = 0;
        Clean();
    }

    /// <summary>Lets a frame that is whole wait to be shown, and shows those whose turn it is.</summary>
    internal void Finish(H264Frame frame, H264Sequence sequence)
    {
        frame.IsWaiting = true;
        while (TryShow(sequence.Reordered)) { }
        Clean();
    }

    private bool TryShow(int mayWait)
    {
        H264Frame? first = null;
        int waiting = 0;
        foreach (H264Frame frame in _frames)
        {
            if (!frame.IsWaiting)
                continue;
            waiting++;
            if (first is null || frame.OrderOf(H264Frame.Both) < first.OrderOf(H264Frame.Both))
                first = frame;
        }

        if (first is null || waiting <= mayWait)
            return false;
        first.IsWaiting = false;
        show(first);
        return true;
    }

    private void Clean()
    {
        for (int i = _frames.Count - 1; i >= 0; i--)
        {
            H264Frame frame = _frames[i];
            if (frame.IsWaiting || frame.ShortTerm != 0 || frame.LongTerm != 0 || frame == Current)
                continue;
            _frames.RemoveAt(i);
            letGo(frame);
        }
    }

    /// <summary>The frame that is being decoded, which is held in any case.</summary>
    internal H264Frame? Current { get; set; }
}
