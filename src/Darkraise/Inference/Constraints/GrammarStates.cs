namespace Darkraise.Inference.Constraints;

/// <summary>A place in a grammar.</summary>
/// <param name="Position">The element that comes next, or -1 where the text ends.</param>
/// <param name="Below">Where to go on when the rule of the element is done; null where the text ends.</param>
internal readonly record struct GrammarPlace(int Position, GrammarPlaces? Below);

/// <summary>
/// Places that are possible at the same time. Ways through the grammar that differ only in what is above share what is below, so
/// an ambiguous grammar does not need a stack of its own for each of them. There is one object for equal places.
/// </summary>
/// <param name="places">The places in their order.</param>
/// <param name="levels">The containers that are open at any of them, when something can be above.</param>
/// <param name="number">A number that no other object has.</param>
internal sealed class GrammarPlaces(GrammarPlace[] places, int levels, long number)
{
    internal GrammarPlace[] Places => places;

    internal int Levels => levels;

    internal long Number => number;
}

/// <summary>What a text can go on with. Texts that allow the same have one state.</summary>
/// <param name="places">The places, each at a set of bytes or at the end of the text.</param>
internal sealed class GrammarState(GrammarPlace[] places)
{
    internal GrammarPlace[] Places => places;

    /// <summary>Whether the text is complete as it is.</summary>
    internal bool IsComplete { get; } = Array.Exists(places, place => place.Below is null);

    /// <summary>Whether no text that begins so follows the grammar.</summary>
    internal bool IsDead => places.Length == 0;

    /// <summary>The states behind each byte, as far as they are known.</summary>
    internal GrammarState?[] Next { get; } = new GrammarState?[256];

    /// <summary>A bit for each token that may come next, or null while it is not known.</summary>
    internal ulong[]? Mask { get; set; }
}

/// <summary>
/// What a grammar allows next, for each token of a vocabulary. States and masks are found when they are needed and kept for all
/// answers. Thread-safe.
/// </summary>
internal sealed class GrammarStates(Grammar grammar, TokenTrie tokens)
{
    internal const int MaxMasks = 256;

    private const int MaxStates = 4_096;
    private const int MaxPlaces = 1_048_576;

    private static readonly GrammarPlace Done = new(-1, null);
    private static readonly GrammarPlaces OnlyDone = new([Done], 0, 0);
    private static readonly GrammarState Dead = new([]);

    private readonly Lock _gate = new();
    private readonly Dictionary<GrammarPlace[], GrammarPlaces> _known = new(new SamePlaces());
    private readonly Dictionary<GrammarPlace[], GrammarState> _states = new(new SamePlaces());
    private readonly Dictionary<GrammarPlace[], GrammarState> _followed = new(new SamePlaces());
    private readonly Queue<GrammarState> _masked = new();
    private GrammarState? _start;
    private long _lastNumber;
    private int _placeCount;

    // Places that are still to be followed, those that were, and those at a byte or the end that they led to.
    private readonly Stack<GrammarPlace> _open = new();
    private readonly HashSet<GrammarPlace> _seen = [];
    private readonly List<GrammarPlace> _found = [];

    /// <summary>The state before the first byte.</summary>
    internal GrammarState Start
    {
        get
        {
            lock (_gate)
            {
                if (_start is not null)
                    return _start;
                Enter(grammar.Root, OnlyDone);
                return _start = Take();
            }
        }
    }

    internal bool IsEnd(int token) => tokens.IsEnd(token);

    /// <summary>The state behind a token that writes text, or null when the token is not allowed.</summary>
    internal GrammarState? After(GrammarState state, int token)
    {
        if (tokens.BytesOf(token) is not { } bytes)
            return null;
        foreach (byte value in bytes)
        {
            state = Step(state, value);
            if (state.IsDead)
                return null;
        }

        return state;
    }

    /// <summary>A bit for each token that is allowed in a state, the tokens that end an answer included.</summary>
    internal ReadOnlySpan<ulong> MaskOf(GrammarState state, CancellationToken cancellationToken = default)
    {
        if (state.Mask is { } known)
            return known;
        // Without the lock, so that other answers go on meanwhile. Two that need the same mask both make it.
        ulong[] mask = CreateMask(state, cancellationToken);
        lock (_gate)
        {
            if (state.Mask is null)
            {
                state.Mask = mask;
                if (_masked.Count == MaxMasks)
                    _masked.Dequeue().Mask = null;
                _masked.Enqueue(state);
            }
        }

        return mask;
    }

    private ulong[] CreateMask(GrammarState state, CancellationToken cancellationToken)
    {
        ulong[] mask = new ulong[tokens.MaskLength];
        if (state.IsComplete)
        {
            foreach (int token in tokens.Ends)
                Allow(token);
        }

        ReadOnlySpan<TokenTrie.Node> nodes = tokens.Nodes;
        GrammarState[] path = new GrammarState[tokens.Depth + 1];
        path[0] = state;
        for (int i = 1; i < nodes.Length - 1; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            ref readonly TokenTrie.Node node = ref nodes[i];
            GrammarState next = Step(path[node.Depth - 1], node.Label);
            if (next.IsDead)
            {
                i = node.Next;
                continue;
            }

            path[node.Depth] = next;
            i++;
            foreach (int token in tokens.Tokens[node.FirstToken..nodes[i].FirstToken])
                Allow(token);
        }

        return mask;

        void Allow(int token) => mask[token >> 6] |= 1UL << token;
    }

    private GrammarState Step(GrammarState state, byte value)
    {
        if (state.Next[value] is { } known)
            return known;
        lock (_gate)
            return state.Next[value] ??= Follow(state, value);
    }

    private GrammarState Follow(GrammarState state, byte value)
    {
        foreach (GrammarPlace place in state.Places)
        {
            if (place != Done && grammar[place.Position].Bytes.Contains(value))
                _open.Push(place with { Position = place.Position + 1 });
        }

        if (_open.Count == 0)
            return Dead;
        // Most bytes lead where others did, as the letters of a text do.
        GrammarPlace[] behind = [.. _open];
        if (_followed.TryGetValue(behind, out GrammarState? known))
        {
            _open.Clear();
            return known;
        }

        GrammarState next = Take();
        if (_placeCount <= MaxPlaces)
        {
            _followed.Add(behind, next);
            _placeCount += behind.Length;
        }

        return next;
    }

    /// <summary>Follows the open places up to the next bytes and gives the state that they make.</summary>
    private GrammarState Take()
    {
        while (_open.TryPop(out GrammarPlace place))
        {
            if (!_seen.Add(place))
                continue;
            if (place.Below is not { } below || grammar[place.Position].IsByte)
            {
                _found.Add(place);
                continue;
            }

            GrammarElement element = grammar[place.Position];
            if (element.IsEnd)
            {
                foreach (GrammarPlace next in below.Places)
                    _open.Push(next);
                continue;
            }

            // The last reference of an alternative needs no way back, so a list of any length stays as it is below.
            GrammarPlace behind = place with { Position = place.Position + 1 };
            Enter(element.Rule, grammar[behind.Position].IsEnd ? below : PlacesOf([behind]));
        }

        _seen.Clear();
        if (_found.Count == 0)
            return Dead;
        GrammarPlace[] places = Join();
        _found.Clear();
        if (_states.TryGetValue(places, out GrammarState? known))
            return known;
        if (_states.Count == MaxStates || _placeCount > MaxPlaces)
        {
            // Answers that run keep the states that they are in, and lead to new ones from there.
            _states.Clear();
            _known.Clear();
            _followed.Clear();
            _masked.Clear();
            _start = null;
            _placeCount = 0;
        }

        GrammarState state = new(places);
        _states.Add(places, state);
        _placeCount += places.Length;
        return state;
    }

    private void Enter(int rule, GrammarPlaces below)
    {
        foreach (GrammarAlternative alternative in grammar.AlternativesOf(rule))
        {
            if (below.Levels + alternative.Levels <= Grammar.MaxLevels)
                _open.Push(new GrammarPlace(alternative.Start, below));
        }
    }

    /// <summary>The found places in their order, with one place for all at the same element and level.</summary>
    private GrammarPlace[] Join()
    {
        _found.Sort(Compare);
        List<GrammarPlace> joined = [];
        for (int i = 0; i < _found.Count; )
        {
            GrammarPlace place = _found[i];
            int first = i;
            do i++;
            while (i < _found.Count && _found[i].Position == place.Position && _found[i].Below?.Levels == place.Below?.Levels);
            if (i - first > 1)
            {
                HashSet<GrammarPlace> below = [];
                for (int j = first; j < i; j++)
                    below.UnionWith(_found[j].Below!.Places);
                GrammarPlace[] all = [.. below];
                Array.Sort(all, Compare);
                place = place with { Below = PlacesOf(all) };
            }

            joined.Add(place);
        }

        return [.. joined];
    }

    private GrammarPlaces PlacesOf(GrammarPlace[] places)
    {
        if (_known.TryGetValue(places, out GrammarPlaces? known))
            return known;
        int levels = places[0].Below is { } below ? below.Levels + (grammar.IsInContainer(places[0].Position) ? 1 : 0) : 0;
        GrammarPlaces added = new(places, levels, ++_lastNumber);
        _known.Add(places, added);
        _placeCount += places.Length;
        return added;
    }

    private static int Compare(GrammarPlace a, GrammarPlace b)
    {
        int order = a.Position.CompareTo(b.Position);
        if (order == 0)
            order = (a.Below?.Levels ?? 0).CompareTo(b.Below?.Levels ?? 0);
        return order == 0 ? (a.Below?.Number ?? 0).CompareTo(b.Below?.Number ?? 0) : order;
    }

    private sealed class SamePlaces : IEqualityComparer<GrammarPlace[]>
    {
        public bool Equals(GrammarPlace[]? a, GrammarPlace[]? b) => a.AsSpan().SequenceEqual(b);

        public int GetHashCode(GrammarPlace[] places)
        {
            HashCode hash = default;
            foreach (GrammarPlace place in places)
            {
                hash.Add(place.Position);
                hash.Add(place.Below?.Number ?? 0);
            }

            return hash.ToHashCode();
        }
    }
}
