namespace Darkraise.Video.Encoders;

/// <summary>How a video is encoded.</summary>
internal sealed record GroupSettings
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

    /// <summary>At the multiples of which time there is a picture that needs no other; 0 for none.</summary>
    internal long KeyEvery { get; init; }

    /// <summary>Ends the work between two pictures, after which the encoder is of no use.</summary>
    internal CancellationToken Stopping { get; init; }

    internal int Threads { get; init; } = 1;

    /// <summary>How much finer the values are of what others are made from.</summary>
    internal double Strength { get; init; } = 0.5;

    /// <summary>For how many groups more than its own the last picture of a group is taken to be used.</summary>
    internal double Horizon { get; init; } = 2;

    /// <summary>The finest they become, beside those of pictures from which no other is made.</summary>
    internal double LeastShare { get; init; } = 0.2;
}

/// <summary>A part of a video that shows one picture.</summary>
internal readonly record struct EncodedPacket(byte[] Data, long Time, long DecodeTime, long Duration, bool IsKey);

/// <summary>Encodes a video: puts its pictures into groups, whose pictures are made from those before and behind them.</summary>
/// <remarks>
/// The last picture of a group comes first and is hidden, then the one in the middle, and so on in both halves. A hidden picture is shown
/// when its turn comes, by a frame of a few bytes. Hidden pictures stand in one packet with the next that is shown. Codecs that do not
/// hide pictures have a packet for each, and players put these into order.
/// What each picture is made from is settled before the first of a group is encoded, so that those of which none needs another are
/// encoded at once. The bytes do not depend on how many threads there are.
/// </remarks>
/// <param name="width">How wide the pictures are.</param>
/// <param name="height">How high they are.</param>
/// <param name="depth">How many bits a sample has.</param>
/// <param name="settings">How they are encoded.</param>
/// <param name="places">How many pictures players keep, up to eight.</param>
/// <param name="most">How many pictures a group has at most.</param>
/// <param name="reordered">How many packets can come before one that is shown before them; 0 for codecs that hide pictures.</param>
internal abstract class GroupEncoder(
    int width,
    int height,
    int depth,
    GroupSettings settings,
    int places,
    int most,
    int reordered = 0
)
{
    /// <summary>Stands for a picture that there is not.</summary>
    protected const int Nothing = -1;

    /// <summary>How many places for pictures there are. Those that are not used have the same picture as the first.</summary>
    protected const int Places = 8;

    // After a cut that follows another more closely than this, pictures are still made from others.
    private const int LeastKeyDistance = 8;

    // Files that tell times in thousandths put pictures a little before a multiple.
    private const double NearSeconds = 0.002;

    private readonly Queue<Waiting> _waiting = new();
    private readonly int _group = Math.Min(settings.Group, most);
    private readonly List<byte[]> _hidden = [];
    private readonly Queue<EncodedPacket> _packets = new();
    private readonly Queue<(long Time, long Duration)> _times = new();
    private readonly List<Work> _work = [];

    // Which picture is in each place, and in which layer it was.
    private readonly long[] _kept = [.. Enumerable.Repeat((long)Nothing, Places)];
    private readonly int[] _layers = new int[Places];

    // How many pictures of its group have to be encoded one after the other before the picture in each place is there.
    private readonly int[] _ranks = new int[Places];
    private PaddedPlane? _lastHalf;
    private readonly CutFinder _cuts = new(depth);
    private Waiting? _newest;
    private readonly RateControl? _rate =
        settings.BitsPerSecond > 0
            ? new RateControl(
                settings.BitsPerSecond,
                width * height,
                (settings.KeyEvery > 0 ? Math.Min(settings.KeyInterval, settings.KeyEvery) : settings.KeyInterval)
                    / settings.Second
            )
            : null;
    private readonly Queue<long> _decodeTimes = new();
    private long _count;
    private long _last = Nothing;
    private long _shown = Nothing;
    private long _lastKey = Nothing;
    private long _lastKeyTime;
    private long _place;

    /// <summary>Takes the next picture, which stays unchanged until it is released.</summary>
    internal void Add(Picture<ushort> picture, long time, long duration)
    {
        picture.Keep();
        PaddedPlane half = GroupAnalysis.Halve(picture.Planes[0], picture.Sizes[0].Width, picture.Sizes[0].Height, width, height);
        bool isCut = _cuts.Add(half, out bool wasFlash);
        if (wasFlash)
            _newest!.IsCut = false;
        long place = settings.KeyEvery > 0 ? (long)((time + settings.Second * NearSeconds) / settings.KeyEvery) : 0;
        _newest = new Waiting(picture, half, _count++, time, duration) { IsCut = isCut, IsAsked = place > _place };
        _place = place;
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

    internal bool TryTake(out EncodedPacket packet) => _packets.TryDequeue(out packet);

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

        /// <summary>Whether decoding has to be able to begin with it.</summary>
        internal bool IsAsked { get; init; }
    }

    /// <summary>What becomes of a picture when it is planned.</summary>
    /// <param name="Encode">Encodes it with so many threads, when those it is made from are there.</param>
    /// <param name="From">The places of these; null when every picture needs the one that is planned before it.</param>
    protected readonly record struct PlannedPicture(Func<int, byte[]> Encode, IEnumerable<int>? From);

    // A picture that is to be encoded, or what shows a hidden one.
    private sealed class Work(long number, GroupPicture? picture)
    {
        internal long Number => number;

        internal GroupPicture? Picture => picture;

        internal int Rank { get; init; }

        internal Func<int, byte[]>? Encode { get; init; }

        internal byte[] Data { get; set; } = [];
    }

    // Whether it would be too late for a picture that needs no other after this one. Those that are asked for come soon enough by
    // themselves, and not always after equal times.
    private bool IsLastChance(Waiting picture) =>
        (settings.KeyEvery <= 0 || settings.KeyInterval < settings.KeyEvery)
        && picture.Time + picture.Duration - _lastKeyTime > settings.KeyInterval;

    private void EncodeGroup()
    {
        long first = _last + 1;
        bool isKey =
            _lastKey == Nothing
            || _waiting.Peek().IsAsked
            || IsLastChance(_waiting.Peek())
            || _waiting.Peek().IsCut && first - _lastKey >= LeastKeyDistance;
        if (isKey)
            (_lastKey, _lastKeyTime) = (first, _waiting.Peek().Time);
        // A picture that needs no other stands before a group.
        int keys = isKey ? 1 : 0,
            limit = Math.Min(_group + keys, _waiting.Count),
            count = 1;
        while (count < limit && _waiting.ElementAt(count) is { IsCut: false, IsAsked: false } next && !IsLastChance(next))
            count++;
        var pictures = new Picture<ushort>[count];
        var times = new (long Time, long Duration)[count];
        var halves = new PaddedPlane[count];
        double time = 0;
        for (int i = 0; i < count; i++)
        {
            Waiting next = _waiting.Dequeue();
            (pictures[i], halves[i]) = (next.Picture, next.Half);
            times[i] = (next.Time, next.Duration);
            if (reordered == 0)
                _times.Enqueue(times[i]);
            else
                PlanDecoding(next);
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
            step = StepOf(8 * _rate.StepFor(aloneNeed, others > 0 ? need : aloneNeed / 4, time / count));
        Array.Clear(_ranks);
        foreach (GroupPicture one in group)
        {
            while (_shown + 1 < one.Number && Array.IndexOf(_kept, _shown + 1) >= 0)
                Show(_shown + 1);
            Plan(pictures[one.Number - first], one, analyses[one.Number], step);
        }

        while (_shown < last)
            Show(_shown + 1);
        EncodeWork();
        foreach (Work one in _work)
        {
            if (reordered == 0)
                Send(one);
            if (one.Picture is not { } picture)
                continue;
            if (reordered > 0)
                SendAlone(one.Data, times[one.Number - first], picture);
            if (picture.Before == Nothing)
                alone += 8.0 * one.Data.Length;
            else
                made += 8.0 * one.Data.Length;
        }

        _work.Clear();
        EndGroup();
        _rate?.Learn(Steps[step] / 8.0, alone, aloneNeed, made, need, others, time);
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

    // Finds the first step that is as large. The one before the first is for pictures that are kept exactly.
    private int StepOf(double size)
    {
        int step = 1;
        ReadOnlySpan<short> steps = Steps;
        while (step < 255 && steps[step] < size)
            step++;
        return step;
    }

    // Encodes the pictures of a group: those at once of which none is made from another.
    private void EncodeWork()
    {
        foreach (
            IGrouping<int, Work> rank in _work
                .Where(one => one.Encode is not null)
                .GroupBy(one => one.Rank)
                .OrderBy(one => one.Key)
        )
        {
            settings.Stopping.ThrowIfCancellationRequested();
            Work[] pictures = [.. rank];
            int atOnce = Math.Clamp(settings.Threads, 1, pictures.Length);
            if (atOnce == 1)
            {
                foreach (Work one in pictures)
                {
                    settings.Stopping.ThrowIfCancellationRequested();
                    one.Data = one.Encode!(settings.Threads);
                }

                continue;
            }

            var options = new ParallelOptions { MaxDegreeOfParallelism = atOnce, CancellationToken = settings.Stopping };
            Parallel.For(0, pictures.Length, options, i => pictures[i].Data = pictures[i].Encode!(settings.Threads / atOnce));
        }
    }

    private void Plan(Picture<ushort> picture, GroupPicture place, PictureAnalysis analysis, int step)
    {
        bool isKey = place.Before == Nothing,
            isLeaf = !isKey && place.Layer > 0 && place.Behind - place.Before == 2;
        double share = Math.Max(Math.Pow(2, -settings.Strength * analysis.Weight), settings.LeastShare);
        int kept =
            isKey ? 0xFF
            : isLeaf ? 0
            : PlacesOf(PlaceFor(place.Number));
        PlannedPicture planned = Plan(picture, place, analysis, kept, StepOf(Steps[step] * share));
        int rank = 1 + (planned.From?.Aggregate(0, (most, from) => Math.Max(most, _ranks[from])) ?? _work.Count);
        for (int i = 0; i < Places; i++)
        {
            if ((kept >> i & 1) != 0)
                (_kept[i], _layers[i], _ranks[i]) = (place.Number, place.Layer, rank);
        }

        _work.Add(new Work(place.Number, place) { Rank = rank, Encode = planned.Encode });
        if (place.IsShown)
            _shown = place.Number;
    }

    /// <summary>The sizes of the 256 steps between values.</summary>
    protected abstract ReadOnlySpan<short> Steps { get; }

    /// <summary>Settles what a picture is made from. Pictures are planned in the order in which a player decodes them.</summary>
    /// <param name="picture">What it is to look like.</param>
    /// <param name="place">Where it stands. It is a key picture if nothing is before it.</param>
    /// <param name="analysis">What was found out about it.</param>
    /// <param name="kept">In which places it is kept, as bits.</param>
    /// <param name="step">The number of the step between its values, from 1 to 255.</param>
    protected abstract PlannedPicture Plan(
        Picture<ushort> picture,
        GroupPicture place,
        PictureAnalysis analysis,
        int kept,
        int step
    );

    /// <summary>Comes when all pictures of a group are encoded.</summary>
    protected virtual void EndGroup() { }

    /// <summary>
    /// Whether a picture is made from that in a place without waiting for one of its own layer, beside which it can then be encoded.
    /// </summary>
    protected bool IsReady(int place, GroupPicture picture) =>
        _ranks[place] == 0 || _layers[place] < picture.Layer || _kept[place] == picture.Before || _kept[place] == picture.Behind;

    /// <summary>Writes that the picture in a place is to be shown, for codecs that hide pictures.</summary>
    protected virtual byte[] WriteShown(int place) => throw new NotSupportedException();

    /// <summary>Puts one or more frames into one packet.</summary>
    protected virtual byte[] Pack(List<byte[]> frames, bool isKey) => throw new NotSupportedException();

    /// <summary>Tells which picture is in a place, or <see cref="Nothing"/>.</summary>
    protected long KeptIn(int place) => _kept[place];

    /// <summary>Tells in which layer the picture in a place was.</summary>
    protected int LayerIn(int place) => _layers[place];

    /// <summary>Gives the vectors that were found to the picture in a place.</summary>
    protected Vector[]? GuessesFor(int kept, GroupPicture place, PictureAnalysis analysis) =>
        _kept[kept] == place.Before ? analysis.Vectors[0]
        : _kept[kept] == place.Behind ? analysis.Vectors[1]
        : null;

    private void Show(long number)
    {
        _shown = number;
        if (reordered == 0)
            _work.Add(new Work(number, null) { Data = WriteShown(Array.IndexOf(_kept, number)) });
    }

    // The first pictures are decoded before the video begins, and each other one when that is shown which is as many before it.
    private void PlanDecoding(Waiting picture)
    {
        if (picture.Number == 0)
        {
            // A first picture that is shown for long is not to move the beginning far away.
            const int UsualRate = 25;
            long step = Math.Clamp(picture.Duration, 1, Math.Max((long)(settings.Second / UsualRate), 1));
            for (int i = reordered; i > 0; i--)
                _decodeTimes.Enqueue(picture.Time - i * step);
        }

        _decodeTimes.Enqueue(picture.Time);
    }

    private void SendAlone(byte[] data, (long Time, long Duration) shown, GroupPicture picture)
    {
        _packets.Enqueue(new EncodedPacket(data, shown.Time, _decodeTimes.Dequeue(), shown.Duration, picture.Before == Nothing));
    }

    /// <summary>Finds the place of the nearest picture on one side, or -1.</summary>
    protected int Nearest(long number, bool isLater)
    {
        int best = -1;
        for (int i = 0; i < Places; i++)
        {
            if (_kept[i] == Nothing || _kept[i] > number != isLater)
                continue;
            if (best < 0 || Math.Abs(_kept[i] - number) < Math.Abs(_kept[best] - number))
                best = i;
        }

        return best;
    }

    /// <summary>Finds the nearest of the finest pictures that is none of the other two.</summary>
    protected int Best(long number, int past, int future)
    {
        int best = -1;
        for (int i = 0; i < Places; i++)
        {
            if (_kept[i] == Nothing || _kept[i] == _kept[past] || future >= 0 && _kept[i] == _kept[future])
                continue;
            if (best < 0 || Weight(i) < Weight(best))
                best = i;
        }

        return best < 0 ? past : best;

        long Weight(int place) => Math.Abs(_kept[place] - number) * (1 + _layers[place]);
    }

    // Those that are not used have the same picture as the first.
    private int PlacesOf(int place) => place == 0 ? 1 | 0xFF << places & 0xFF : 1 << place;

    // The place of a picture that is needed least: one that was shown, of the coarsest and the oldest.
    private int PlaceFor(long number)
    {
        int best = -1;
        double worst = double.MinValue;
        for (int i = 0; i < places; i++)
        {
            double weight =
                _kept[i] == Nothing || Array.IndexOf(_kept, _kept[i]) < i ? double.MaxValue
                : _kept[i] > _shown ? double.MinValue
                : (number - _kept[i]) * (1 + _layers[i]);
            if (weight > worst)
                (worst, best) = (weight, i);
        }

        return best;
    }

    private void Send(Work work)
    {
        _hidden.Add(work.Data);
        if (work.Picture is { IsShown: false })
            return;
        bool isKey = work.Picture is { Before: Nothing };
        (long time, long duration) = _times.Dequeue();
        _packets.Enqueue(new EncodedPacket(Pack(_hidden, isKey), time, time, duration, isKey));
        _hidden.Clear();
    }
}
