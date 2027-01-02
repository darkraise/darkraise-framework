using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

namespace Darkraise.Video.Hevc;

/// <summary>Holds the frames that others are made from, and those that wait to be shown (ITU-T H.265, 8.3.2, 8.3.4 and C.5.2).</summary>
internal sealed class HevcFrames(Action<HevcFrame> show, Action<HevcFrame> letGo)
{
    private readonly List<HevcFrame> _frames = [];

    // Those that the current picture may be made from: shown before it, shown behind it, and of the long term. Null for a frame that
    // is missing.
    private readonly List<HevcFrame?> _before = [];
    private readonly List<HevcFrame?> _behind = [];
    private readonly List<HevcFrame?> _long = [];

    // The orders of the last lists. Many slices of a picture have the same ones, which are kept as long as it is.
    private HevcReferenceOrders? _orders;

    /// <summary>Forgets all frames, without showing those that wait.</summary>
    internal void Clear()
    {
        foreach (HevcFrame frame in _frames)
            letGo(frame);
        _frames.Clear();
    }

    /// <summary>Shows all frames that wait, and holds none any more.</summary>
    internal void ShowAll()
    {
        while (_frames.Exists(frame => frame.IsWaiting))
            ShowNext();
        Clear();
    }

    /// <summary>
    /// Marks the frames that the pictures from the next one on may be made from (8.3.2), and makes room for that one by showing those
    /// that wait too long.
    /// </summary>
    /// <param name="header">The first slice of the next picture.</param>
    /// <param name="order">Its place in the order.</param>
    /// <param name="sps">What holds for its sequence.</param>
    /// <param name="begin">The place at which decoding began, when that was at no key: older frames may be missing.</param>
    /// <param name="make">Makes a frame to stand for a missing one at a place.</param>
    internal void Mark(HevcSliceHeader header, int order, HevcSps sps, int? begin, Func<int, HevcFrame> make)
    {
        // How many places can be told apart without counting.
        int orders = 1 << sps.Log2MaxPicOrderCntLsb;
        var missing = new List<(List<HevcFrame?> List, int At, int Order, HevcMark Mark)>();
        _before.Clear();
        _behind.Clear();
        _long.Clear();
        // Those of the long term are found among all, before the others are told apart.
        var kept = new HashSet<HevcFrame>();
        foreach (HevcLongTermEntry entry in header.LongTerm)
        {
            HevcFrame? frame;
            int wanted;
            if (entry.MsbCycle is { } cycle)
            {
                wanted = unchecked(order - (int)cycle * orders - (order & orders - 1) + entry.OrderLsb);
                frame = _frames.Find(frame => frame.Mark != HevcMark.None && frame.Order == wanted);
            }
            else
            {
                wanted = unchecked(order - (order - entry.OrderLsb & orders - 1));
                frame = _frames.Find(frame => frame.Mark != HevcMark.None && (frame.Order & orders - 1) == entry.OrderLsb);
            }

            if (entry.IsUsed)
                Use(_long, frame, wanted, HevcMark.LongTerm);
            if (frame is not null)
                kept.Add(frame);
        }

        foreach (HevcFrame frame in kept)
            frame.Mark = HevcMark.LongTerm;
        if (header.ShortTerm is { } set)
        {
            Find(set.DeltaPocS0, set.UsedByCurrPicS0, _before);
            Find(set.DeltaPocS1, set.UsedByCurrPicS1, _behind);
        }

        foreach (HevcFrame frame in _frames.Where(frame => !kept.Contains(frame)))
            frame.Mark = HevcMark.None;
        Clean();
        // A few bytes can name many pictures, so they are counted before any is made.
        MakeRoom(sps, missing.Count);
        foreach ((List<HevcFrame?> list, int at, int wanted, HevcMark mark) in missing)
        {
            HevcFrame made = make(wanted);
            made.Mark = mark;
            _frames.Add(made);
            list[at] = made;
        }

        void Use(List<HevcFrame?> current, HevcFrame? frame, int wanted, HevcMark mark)
        {
            if (frame is null && wanted < begin)
                missing.Add((current, current.Count, wanted, mark));
            current.Add(frame);
        }

        void Find(int[] deltas, bool[] used, List<HevcFrame?> current)
        {
            for (int i = 0; i < deltas.Length; i++)
            {
                int wanted = unchecked(order + deltas[i]);
                HevcFrame? frame = _frames.Find(frame => frame.Mark == HevcMark.ShortTerm && frame.Order == wanted);
                if (used[i])
                    Use(current, frame, wanted, HevcMark.ShortTerm);
                if (frame is not null)
                    kept.Add(frame);
            }
        }
    }

    /// <summary>Makes the lists of a slice (8.3.4).</summary>
    internal HevcSliceReferences MakeLists(HevcInterHeader inter, int order)
    {
        HevcFrame[][] lists = [Make(0, _before, _behind), Make(1, _behind, _before)];
        var orders = new HevcReferenceOrders(
            [.. lists.Select(list => list.Select(frame => frame.Order).ToArray())],
            [.. lists.Select(list => list.Select(frame => frame.Mark == HevcMark.LongTerm).ToArray())]
        );
        if (_orders is { } last && AreSame(last, orders))
            orders = last;
        _orders = orders;
        return new HevcSliceReferences
        {
            Pictures = [.. lists.Select(list => list.Select(frame => frame.Picture).ToArray())],
            Orders = orders,
            Order = order,
            Collocated = inter.TemporalMvpEnabled ? lists[inter.CollocatedFromL0 ? 0 : 1][inter.CollocatedRefIdx].Picture : null,
            IsCollocatedFromList0 = inter.CollocatedFromL0,
            HasNoBackward = !lists.Any(list => list.Any(frame => frame.Order > order)),
        };

        static bool AreSame(HevcReferenceOrders one, HevcReferenceOrders other) =>
            Enumerable
                .Range(0, one.Orders.Length)
                .All(list =>
                    one.Orders[list].AsSpan().SequenceEqual(other.Orders[list])
                    && one.IsLongTerm[list].AsSpan().SequenceEqual(other.IsLongTerm[list])
                );

        HevcFrame[] Make(int list, List<HevcFrame?> first, List<HevcFrame?> second)
        {
            List<HevcFrame?> all = [.. first, .. second, .. _long];
            var made = new HevcFrame[inter.ActiveReferences[list]];
            for (int i = 0; i < made.Length; i++)
            {
                int entry = inter.ListEntries[list]?[i] ?? (all.Count == 0 ? 0 : i % all.Count);
                made[i] =
                    (entry < all.Count ? all[entry] : null)
                    ?? throw new MalformedFileException("A picture of HEVC is made from one that is missing.");
            }

            return made;
        }
    }

    // Makes room for a picture and some that are missing, by showing those that wait too long (C.5.2.2).
    private void MakeRoom(HevcSps sps, int missing)
    {
        int most = MostHeld((long)sps.Width * sps.Height);
        while (
            _frames.Exists(frame => frame.IsWaiting)
            && (MustShow(sps) || _frames.Count + missing > sps.MaxDecPicBufferingMinus1 || _frames.Count + missing >= most)
        )
            ShowNext();
        if (_frames.Count + missing >= most)
            throw new MalformedFileException("HEVC holds more pictures than any level allows.");
    }

    // How many pictures are held at most, with the one that is decoded (A.4.2), at the highest level.
    private static int MostHeld(long pixels)
    {
        const long MostPixels = 35_651_584;
        const int Least = 6;
        return pixels <= MostPixels >> 2 ? 16
            : pixels <= MostPixels >> 1 ? 2 * Least
            : pixels <= 3 * MostPixels >> 2 ? 4 * Least / 3
            : Least;
    }

    /// <summary>Holds the picture that is decoded, and shows those whose turn has come (C.5.2.3).</summary>
    internal void Add(HevcFrame frame, HevcSps sps)
    {
        if (frame.IsWaiting)
        {
            foreach (HevcFrame other in _frames.Where(other => other.IsWaiting && other.Order > frame.Order))
                other.Waited++;
        }

        frame.Mark = HevcMark.ShortTerm;
        _frames.Add(frame);
        while (MustShow(sps))
            ShowNext();
    }

    private bool MustShow(HevcSps sps)
    {
        int waiting = _frames.Count(frame => frame.IsWaiting);
        if (waiting > sps.MaxNumReorderPics)
            return true;
        if (waiting == 0 || sps.MaxLatencyIncreasePlus1 == 0)
            return false;
        long most = sps.MaxNumReorderPics + (long)sps.MaxLatencyIncreasePlus1 - 1;
        return _frames.Exists(frame => frame.IsWaiting && frame.Waited >= most);
    }

    private void ShowNext()
    {
        HevcFrame next = _frames.Where(frame => frame.IsWaiting).MinBy(frame => frame.Order)!;
        next.IsWaiting = false;
        show(next);
        Clean();
    }

    private void Clean() =>
        _frames.RemoveAll(frame =>
        {
            if (frame.IsWaiting || frame.Mark != HevcMark.None)
                return false;
            letGo(frame);
            return true;
        });
}
