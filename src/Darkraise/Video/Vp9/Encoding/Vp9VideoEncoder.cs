using Darkraise.Imaging.Codecs;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>How a video is encoded.</summary>
internal sealed record Vp9VideoSettings
{
    /// <summary>How coarse the values of the last layer are, from 0 to 255.</summary>
    internal int Step { get; init; } = 100;

    /// <summary>How many bits a second has on average; 0 when all are encoded with <see cref="Step"/>.</summary>
    internal double BitsPerSecond { get; init; }

    /// <summary>How many units of time a second has.</summary>
    internal double Second { get; init; } = 1;

    /// <summary>How many pictures a group has at most.</summary>
    internal int Group { get; init; } = 16;

    /// <summary>How much time there is at most until a picture needs no other.</summary>
    internal long KeyInterval { get; init; } = long.MaxValue;

    internal Vp9SearchDepth Depth { get; init; } = new();

    internal int Threads { get; init; } = 1;

    /// <summary>How much finer the values are of what others are made from.</summary>
    internal double Strength { get; init; } = 0.5;

    /// <summary>For how many groups more than its own the last picture of a group is taken to be used.</summary>
    internal double Horizon { get; init; } = 2;

    /// <summary>The finest they become, beside those of pictures from which no other is made.</summary>
    internal double LeastShare { get; init; } = 0.2;
}

/// <summary>A part of a video that shows one picture.</summary>
internal readonly record struct Vp9Packet(byte[] Data, long Time, long Duration, bool IsKey);

/// <summary>Encodes a video: puts its pictures into groups, whose pictures are made from those before and behind them.</summary>
/// <remarks>
/// The last picture of a group comes first and is hidden, then the one in the middle, and so on in both halves. A hidden picture is shown
/// when its turn comes, by a frame of one byte, or two. Hidden pictures stand in one packet with the next that is shown.
/// </remarks>
internal sealed class Vp9VideoEncoder(int width, int height, Vp9Format format, CicpColour? color, Vp9VideoSettings settings)
{
    private const int Nothing = -1,
        // After a cut that follows another more closely than this, pictures are still made from others.
        LeastKeyDistance = 8,
        // How many pixels a picture has at most in the levels 3.1 and 4.1 of VP9.
        MostOfLevel3 = 983_040,
        MostOfLevel4 = 2_228_224;

    private readonly Vp9FrameEncoder _encoder = new(width, height, format, color, settings.Depth, settings.Threads);
    private readonly Queue<Waiting> _waiting = new();

    // Players for pictures of up to 2048 x 1088 pixels need to keep no more than six, and those for larger ones four.
    private readonly int _places =
        (long)width * height > MostOfLevel4 ? 4
        : (long)width * height > MostOfLevel3 ? 6
        : 8;
    private readonly int _group = (long)width * height > MostOfLevel4 ? Math.Min(settings.Group, 8) : settings.Group;
    private readonly List<byte[]> _hidden = [];
    private readonly Queue<Vp9Packet> _packets = new();
    private readonly Queue<(long Time, long Duration)> _times = new();

    // Which picture is in each place, and in which layer it was.
    private readonly long[] _kept = [.. Enumerable.Repeat((long)Nothing, 8)];
    private readonly int[] _layers = new int[8];
    private PaddedPlane? _lastHalf;
    private readonly CutFinder _cuts = new(format.Depth);
    private Waiting? _newest;
    private readonly RateControl? _rate =
        settings.BitsPerSecond > 0
            ? new RateControl(settings.BitsPerSecond, width * height, settings.KeyInterval / settings.Second)
            : null;
    private long _count;
    private long _last = Nothing;
    private long _shown = Nothing;
    private long _lastKey = Nothing;
    private long _lastKeyTime;

    /// <summary>Takes the next picture, which stays unchanged until it is released.</summary>
    internal void Add(Picture<ushort> picture, long time, long duration)
    {
        picture.Keep();
        PaddedPlane half = GroupAnalysis.Halve(picture.Planes[0], picture.Sizes[0].Width, width, height);
        bool isCut = _cuts.Add(half, out bool wasFlash);
        if (wasFlash)
            _newest!.IsCut = false;
        _newest = new Waiting(picture, half, _count++, time, duration) { IsCut = isCut };
        _waiting.Enqueue(_newest);
        if (_waiting.Count > _group)
            EncodeGroup();
    }

    /// <summary>Encodes what is left.</summary>
    internal void Finish()
    {
        while (_waiting.Count > 0)
            EncodeGroup();
    }

    internal bool TryTake(out Vp9Packet packet) => _packets.TryDequeue(out packet);

    /// <summary>A picture that was not encoded yet.</summary>
    /// <param name="Picture">Its samples.</param>
    /// <param name="Half">Its brightness at half the size.</param>
    /// <param name="Number">Its place in the video.</param>
    /// <param name="Time">When it is shown.</param>
    /// <param name="Duration">For how long.</param>
    private sealed record Waiting(Picture<ushort> Picture, PaddedPlane Half, long Number, long Time, long Duration)
    {
        /// <summary>Whether another scene begins with it.</summary>
        internal bool IsCut { get; set; }
    }

    // Whether it would be too late for a picture that needs no other after this one.
    private bool IsLastChance(Waiting picture) => picture.Time + picture.Duration - _lastKeyTime > settings.KeyInterval;

    private void EncodeGroup()
    {
        long first = _last + 1;
        bool isKey =
            _lastKey == Nothing || IsLastChance(_waiting.Peek()) || _waiting.Peek().IsCut && first - _lastKey >= LeastKeyDistance;
        if (isKey)
            (_lastKey, _lastKeyTime) = (first, _waiting.Peek().Time);
        // A picture that needs no other stands before a group.
        int keys = isKey ? 1 : 0,
            most = Math.Min(_group + keys, _waiting.Count),
            count = 1;
        while (count < most && _waiting.ElementAt(count) is { IsCut: false } next && !IsLastChance(next))
            count++;
        var pictures = new Picture<ushort>[count];
        var halves = new PaddedPlane[count];
        double time = 0;
        for (int i = 0; i < count; i++)
        {
            Waiting next = _waiting.Dequeue();
            (pictures[i], halves[i]) = (next.Picture, next.Half);
            _times.Enqueue((next.Time, next.Duration));
            time += next.Duration / settings.Second;
        }

        long last = first + count - 1;
        var group = new List<GroupPicture>();
        if (isKey)
            group.Add(new GroupPicture(first, 0, Nothing, Nothing, true));
        if (count > keys)
        {
            group.Add(new GroupPicture(last, 0, first + keys - 1, Nothing, count - keys == 1));
            Halve(group, first + keys - 1, last, 1);
        }

        Dictionary<long, PictureAnalysis> analyses = Analyse(halves, group, first);
        double need = 0,
            aloneNeed = 0,
            alone = 0,
            made = 0;
        int others = count - keys;
        foreach (GroupPicture one in group)
        {
            double own = analyses[one.Number].Need;
            if (one.Before == Nothing)
                aloneNeed = own;
            else
                need += own / others;
        }

        int step = settings.Step;
        if (_rate is not null)
            step = Vp9FrameEncoder.StepOf(
                8 * _rate.StepFor(aloneNeed, others > 0 ? need : aloneNeed / 4, time / count),
                format.Depth
            );
        foreach (GroupPicture one in group)
        {
            while (_shown + 1 < one.Number && Array.IndexOf(_kept, _shown + 1) >= 0)
                Show(_shown + 1);
            int length = Encode(pictures[one.Number - first], one, analyses[one.Number], step);
            if (one.Before == Nothing)
                alone += 8.0 * length;
            else
                made += 8.0 * length;
        }

        _rate?.Learn(Vp9FrameEncoder.StepsOf(format.Depth)[step] / 8.0, alone, aloneNeed, made, need, others, time);
        while (_shown < last)
            Show(_shown + 1);
        _last = last;
        foreach (Picture<ushort> picture in pictures)
            picture.Release();
    }

    // Orders the pictures between two others.
    private static void Halve(List<GroupPicture> group, long before, long behind, int layer)
    {
        long count = behind - before - 1;
        if (count <= 0)
            return;
        long middle = before + (count + 1) / 2;
        group.Add(new GroupPicture(middle, layer, before, behind, middle == before + 1));
        Halve(group, before, middle, layer + 1);
        Halve(group, middle, behind, layer + 1);
    }

    private Dictionary<long, PictureAnalysis> Analyse(PaddedPlane[] halves, List<GroupPicture> group, long first)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = settings.Threads };
        var found = new PictureAnalysis[group.Count];
        Parallel.For(
            0,
            group.Count,
            options,
            i =>
            {
                GroupPicture one = group[i];
                found[i] = GroupAnalysis.Compare(halves[one.Number - first], PlaneOf(one.Before), PlaneOf(one.Behind));
            }
        );
        var analyses = new Dictionary<long, PictureAnalysis>();
        for (int i = 0; i < group.Count; i++)
            analyses.Add(group[i].Number, found[i]);
        GroupAnalysis.Trace(group, analyses, settings.Horizon);
        _lastHalf = halves[^1];
        return analyses;

        PaddedPlane? PlaneOf(long number) =>
            number == Nothing ? null
            : number < first ? _lastHalf
            : halves[number - first];
    }

    private int Encode(Picture<ushort> picture, GroupPicture place, PictureAnalysis analysis, int step)
    {
        bool isKey = place.Before == Nothing;
        (long number, int layer, bool isShown) = (place.Number, place.Layer, place.IsShown);
        bool isLeaf = !isKey && layer > 0 && place.Behind - place.Before == 2;
        double share = Math.Max(Math.Pow(2, -settings.Strength * analysis.Weight), settings.LeastShare);
        int kept =
            isKey ? 0xFF
            : isLeaf ? 0
            : PlacesOf(PlaceFor(number));
        var plan = new Vp9FramePlan
        {
            IsKey = isKey,
            IsShown = isShown,
            Kept = kept,
            Odds = Math.Min(layer, 3),
            Step = Vp9FrameEncoder.StepOf(Vp9FrameEncoder.StepsOf(format.Depth)[step] * share, format.Depth),
        };
        if (!isKey)
        {
            int past = Nearest(number, false),
                future = Nearest(number, true),
                other = Best(number, past, future);
            // The three have fixed roles: just before, another one, and behind.
            int third = future < 0 ? other : future;
            plan = plan with
            {
                References = (past, other, third),
                IsLater = (false, _kept[other] > number, _kept[third] > number),
                Guesses = (GuessesFor(past), GuessesFor(other), GuessesFor(third)),
            };
        }

        byte[] data = _encoder.Encode(picture, plan);
        for (int i = 0; i < 8; i++)
        {
            if ((kept >> i & 1) != 0)
                (_kept[i], _layers[i]) = (number, layer);
        }

        if (isShown)
            Send(data, number, isKey);
        else
            _hidden.Add(data);
        return data.Length;

        Vector[]? GuessesFor(int kept) =>
            _kept[kept] == place.Before ? analysis.Vectors[0]
            : _kept[kept] == place.Behind ? analysis.Vectors[1]
            : null;
    }

    private void Show(long number)
    {
        int place = Array.IndexOf(_kept, number);
        Send(Vp9HeaderWriter.WriteShown(place, format.Depth), number, false);
    }

    private int Nearest(long number, bool isLater)
    {
        int best = -1;
        for (int i = 0; i < 8; i++)
        {
            if (_kept[i] == Nothing || _kept[i] > number != isLater)
                continue;
            if (best < 0 || Math.Abs(_kept[i] - number) < Math.Abs(_kept[best] - number))
                best = i;
        }

        return best;
    }

    // The nearest of the finest pictures that is none of the other two.
    private int Best(long number, int past, int future)
    {
        int best = -1;
        for (int i = 0; i < 8; i++)
        {
            if (_kept[i] == Nothing || _kept[i] == _kept[past] || future >= 0 && _kept[i] == _kept[future])
                continue;
            if (best < 0 || Weight(i) < Weight(best))
                best = i;
        }

        return best < 0 ? past : best;

        long Weight(int place) => Math.Abs(_kept[place] - number) * (1 + _layers[place]);
    }

    // The places that are not used have the same picture as the first.
    private int PlacesOf(int place) => place == 0 ? 1 | 0xFF << _places & 0xFF : 1 << place;

    // The place of a picture that is needed least: one that was shown, of the coarsest and the oldest.
    private int PlaceFor(long number)
    {
        int best = -1;
        double most = double.MinValue;
        for (int i = 0; i < _places; i++)
        {
            double weight =
                _kept[i] == Nothing || Array.IndexOf(_kept, _kept[i]) < i ? double.MaxValue
                : _kept[i] > _shown ? double.MinValue
                : (number - _kept[i]) * (1 + _layers[i]);
            if (weight > most)
                (most, best) = (weight, i);
        }

        return best;
    }

    private void Send(byte[] data, long number, bool isKey)
    {
        _shown = number;
        (long time, long duration) = _times.Dequeue();
        if (_hidden.Count == 0)
        {
            _packets.Enqueue(new Vp9Packet(data, time, duration, isKey));
            return;
        }

        _hidden.Add(data);
        _packets.Enqueue(new Vp9Packet(Pack(_hidden), time, duration, isKey));
        _hidden.Clear();
    }

    // Puts frames into one packet, at whose end their lengths stand.
    private static byte[] Pack(List<byte[]> frames)
    {
        int length = frames.Sum(frame => frame.Length),
            most = frames.Max(frame => frame.Length),
            bytes = most < 1 << 8 ? 1
            : most < 1 << 16 ? 2
            : most < 1 << 24 ? 3
            : 4;
        var packet = new byte[length + frames.Count * bytes + 2];
        int at = 0;
        foreach (byte[] frame in frames)
        {
            frame.CopyTo(packet, at);
            at += frame.Length;
        }

        var marker = (byte)(0xC0 | bytes - 1 << 3 | frames.Count - 1);
        packet[at++] = marker;
        foreach (byte[] frame in frames)
        {
            for (int i = 0; i < bytes; i++)
                packet[at++] = (byte)(frame.Length >> 8 * i);
        }

        packet[at] = marker;
        return packet;
    }
}
