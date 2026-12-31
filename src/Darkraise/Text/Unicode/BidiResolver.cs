using System.Buffers;

namespace Darkraise.Text.Unicode;

// UAX #9 revision 50 (Unicode 16.0), rules P2-P3, X1-X10, W1-W7, N0-N2 and I1-I2, written from the specification
// over one paragraph's code points. Every pass is linear: the weak rules are forward scans carrying the last strong
// type, BD16 pairs brackets with its 63-entry stack, and N0 resolves the pairs in one pass over their openers, reading
// each pair's inside from prefix counts (no bracket a pair resolves lies inside a pair resolved after it).
internal ref struct BidiResolver
{
    internal const int MaxDepth = 125;
    private const int MaxPairingDepth = 63;

    // Removed by X9 (RLE, LRE, RLO, LRO, PDF and BN): their current type is BN once the explicit pass has run.
    private const BidiClass Removed = BidiClass.BN;

    // The neutral override status; overrides are only L and R.
    private const BidiClass NoOverride = BidiClass.ON;

    private readonly ReadOnlySpan<BidiClass> _classes;
    private readonly ReadOnlySpan<int> _codePoints;
    private readonly Span<byte> _levels;
    private readonly CancellationToken _token;
    private readonly BidiClass[] _typesArray;
    private readonly int[] _matchArray;
    private readonly Span<BidiClass> _types;

    // An isolate initiator's matching PDI, a PDI's initiator (BD9), else -1.
    private readonly Span<int> _match;
    private byte _paragraphLevel;
    private long _steps;

    private BidiResolver(
        ReadOnlySpan<BidiClass> classes,
        ReadOnlySpan<int> codePoints,
        Span<byte> levels,
        CancellationToken token
    )
    {
        _classes = classes;
        _codePoints = codePoints;
        _levels = levels;
        _token = token;
        _typesArray = ArrayPool<BidiClass>.Shared.Rent(Math.Max(classes.Length, 1));
        _matchArray = ArrayPool<int>.Shared.Rent(Math.Max(classes.Length, 1));
        _types = _typesArray.AsSpan(0, classes.Length);
        _match = _matchArray.AsSpan(0, classes.Length);
    }

    /// <summary>
    /// Resolves the levels of one paragraph's code points into <paramref name="levels"/> and returns the paragraph
    /// level. <paramref name="codePoints"/> identifies paired brackets (BD14-BD16); empty, no bracket pairs.
    /// Characters removed by X9 take the level of the character before them, or the paragraph level.
    /// </summary>
    internal static byte Resolve(
        ReadOnlySpan<BidiClass> classes,
        ReadOnlySpan<int> codePoints,
        BidiDirection direction,
        Span<byte> levels,
        ref long steps,
        CancellationToken token
    )
    {
        var resolver = new BidiResolver(classes, codePoints, levels, token);
        try
        {
            resolver.Run(direction);
            steps += resolver._steps;
            return resolver._paragraphLevel;
        }
        finally
        {
            ArrayPool<BidiClass>.Shared.Return(resolver._typesArray);
            ArrayPool<int>.Shared.Return(resolver._matchArray);
        }
    }

    private void Run(BidiDirection direction)
    {
        MatchIsolates();
        _paragraphLevel = direction switch
        {
            BidiDirection.LeftToRight => 0,
            BidiDirection.RightToLeft => 1,
            _ => FirstStrongLevel(0, _classes.Length) == 1 ? (byte)1 : (byte)0,
        };
        ResolveExplicit();
        ResolveSequences();

        // X9's removed characters take the level of the character before them (section 5.2).
        for (int i = 0; i < _classes.Length; i++)
        {
            Tick();
            if (_types[i] == Removed)
                _levels[i] = i > 0 ? _levels[i - 1] : _paragraphLevel;
        }
    }

    private void Tick()
    {
        if ((++_steps & 4095) == 0)
            _token.ThrowIfCancellationRequested();
    }

    private static bool IsIsolateInitiator(BidiClass type) => type is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI;

    // BD9, with the initiators still open linked through their own entries.
    private void MatchIsolates()
    {
        int open = -1;
        for (int i = 0; i < _classes.Length; i++)
        {
            Tick();
            BidiClass type = _classes[i];
            if (IsIsolateInitiator(type))
            {
                _match[i] = open;
                open = i;
            }
            else if (type == BidiClass.PDI && open >= 0)
            {
                int outer = _match[open];
                _match[open] = i;
                _match[i] = open;
                open = outer;
            }
            else
            {
                _match[i] = -1;
            }
        }
        while (open >= 0)
        {
            Tick();
            int outer = _match[open];
            _match[open] = -1;
            open = outer;
        }
    }

    // P2-P3 over [start, end): 0 or 1 for the first L, R or AL outside isolates, -1 for none.
    private int FirstStrongLevel(int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            Tick();
            BidiClass type = _classes[i];
            if (type == BidiClass.L)
                return 0;
            if (type is BidiClass.R or BidiClass.AL)
                return 1;
            if (IsIsolateInitiator(type))
            {
                if (_match[i] < 0)
                    return -1;
                i = _match[i];
            }
        }
        return -1;
    }

    // X1-X8.
    private void ResolveExplicit()
    {
        Span<byte> stackLevel = stackalloc byte[MaxDepth + 2];
        Span<BidiClass> stackOverride = stackalloc BidiClass[MaxDepth + 2];
        Span<bool> stackIsolate = stackalloc bool[MaxDepth + 2];
        int top = 0;
        stackLevel[0] = _paragraphLevel;
        stackOverride[0] = NoOverride;
        stackIsolate[0] = false;
        int overflowIsolates = 0;
        int overflowEmbeddings = 0;
        int validIsolates = 0;

        for (int i = 0; i < _classes.Length; i++)
        {
            Tick();
            BidiClass type = _classes[i];
            switch (type)
            {
                case BidiClass.RLE:
                case BidiClass.LRE:
                case BidiClass.RLO:
                case BidiClass.LRO:
                {
                    int level = NextLevel(stackLevel[top], type is BidiClass.RLE or BidiClass.RLO);
                    if (level <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        top++;
                        stackLevel[top] = (byte)level;
                        stackOverride[top] = type switch
                        {
                            BidiClass.RLO => BidiClass.R,
                            BidiClass.LRO => BidiClass.L,
                            _ => NoOverride,
                        };
                        stackIsolate[top] = false;
                    }
                    else if (overflowIsolates == 0)
                    {
                        overflowEmbeddings++;
                    }
                    _levels[i] = stackLevel[top];
                    _types[i] = Removed;
                    break;
                }
                case BidiClass.RLI:
                case BidiClass.LRI:
                case BidiClass.FSI:
                {
                    _levels[i] = stackLevel[top];
                    _types[i] = stackOverride[top] == NoOverride ? type : stackOverride[top];
                    bool rightToLeft =
                        type == BidiClass.RLI
                        || (type == BidiClass.FSI && FirstStrongLevel(i + 1, _match[i] < 0 ? _classes.Length : _match[i]) == 1);
                    int level = NextLevel(stackLevel[top], rightToLeft);
                    if (level <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        validIsolates++;
                        top++;
                        stackLevel[top] = (byte)level;
                        stackOverride[top] = NoOverride;
                        stackIsolate[top] = true;
                    }
                    else
                    {
                        overflowIsolates++;
                    }
                    break;
                }
                case BidiClass.PDI:
                    if (overflowIsolates > 0)
                    {
                        overflowIsolates--;
                    }
                    else if (validIsolates > 0)
                    {
                        overflowEmbeddings = 0;
                        while (!stackIsolate[top])
                        {
                            Tick();
                            top--;
                        }
                        top--;
                        validIsolates--;
                    }
                    _levels[i] = stackLevel[top];
                    _types[i] = stackOverride[top] == NoOverride ? type : stackOverride[top];
                    break;
                case BidiClass.PDF:
                    if (overflowIsolates == 0)
                    {
                        if (overflowEmbeddings > 0)
                            overflowEmbeddings--;
                        else if (!stackIsolate[top] && top > 0)
                            top--;
                    }
                    _levels[i] = stackLevel[top];
                    _types[i] = Removed;
                    break;
                case BidiClass.B:
                    _levels[i] = _paragraphLevel;
                    _types[i] = BidiClass.B;
                    break;
                case BidiClass.BN:
                    _levels[i] = stackLevel[top];
                    _types[i] = Removed;
                    break;
                default:
                    _levels[i] = stackLevel[top];
                    _types[i] = stackOverride[top] == NoOverride ? type : stackOverride[top];
                    break;
            }
        }
    }

    // The least odd (right to left) or even level greater than the given one.
    private static int NextLevel(int level, bool rightToLeft) => rightToLeft ? (level + 1) | 1 : (level + 2) & ~1;

    // X10 (BD13): level runs over the characters X9 keeps, chained into isolating run sequences.
    private void ResolveSequences()
    {
        int length = _classes.Length;
        int[] runFirstArray = ArrayPool<int>.Shared.Rent(Math.Max(length, 1));
        int[] runLastArray = ArrayPool<int>.Shared.Rent(Math.Max(length, 1));
        int[] runOfArray = ArrayPool<int>.Shared.Rent(Math.Max(length, 1));
        int[] sequenceArray = ArrayPool<int>.Shared.Rent(Math.Max(length, 1));
        byte[] runLevelArray = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            Span<int> runFirst = runFirstArray.AsSpan(0, length);
            Span<int> runLast = runLastArray.AsSpan(0, length);
            Span<int> runOf = runOfArray.AsSpan(0, length);

            // The embedding levels, which resolving a sequence overwrites, for the sos and eos of later sequences.
            Span<byte> runLevel = runLevelArray.AsSpan(0, length);
            int runs = 0;
            for (int i = 0; i < length; i++)
            {
                Tick();
                if (_types[i] == Removed)
                    continue;
                if (runs == 0 || runLevel[runs - 1] != _levels[i])
                {
                    runFirst[runs] = i;
                    runLevel[runs] = _levels[i];
                    runs++;
                }
                runLast[runs - 1] = i;
                runOf[i] = runs - 1;
            }

            Span<int> sequence = sequenceArray.AsSpan(0, length);
            for (int run = 0; run < runs; run++)
            {
                int first = runFirst[run];
                int opener = _classes[first] == BidiClass.PDI ? _match[first] : -1;
                if (opener >= 0 && runLast[runOf[opener]] == opener)
                    continue;

                int count = 0;
                int current = run;
                while (true)
                {
                    for (int i = runFirst[current]; i <= runLast[current]; i++)
                    {
                        Tick();
                        if (_types[i] != Removed)
                            sequence[count++] = i;
                    }
                    int last = runLast[current];
                    if (!IsIsolateInitiator(_classes[last]) || _match[last] < 0)
                        break;

                    // A paragraph separator inside the isolate lies at the paragraph level, so the run that the PDI is in
                    // may begin with it. Such a run is a sequence of its own.
                    int next = runOf[_match[last]];
                    if (runFirst[next] != _match[last])
                        break;
                    current = next;
                }

                byte level = runLevel[run];
                int before = run > 0 ? runLevel[run - 1] : _paragraphLevel;
                int lastIndex = sequence[count - 1];
                int after =
                    IsIsolateInitiator(_classes[lastIndex]) || current + 1 >= runs ? _paragraphLevel : runLevel[current + 1];
                BidiClass sos = (Math.Max(level, before) & 1) == 0 ? BidiClass.L : BidiClass.R;
                BidiClass eos = (Math.Max(level, after) & 1) == 0 ? BidiClass.L : BidiClass.R;
                ResolveSequence(sequence[..count], level, sos, eos);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(runFirstArray);
            ArrayPool<int>.Shared.Return(runLastArray);
            ArrayPool<int>.Shared.Return(runOfArray);
            ArrayPool<int>.Shared.Return(sequenceArray);
            ArrayPool<byte>.Shared.Return(runLevelArray);
        }
    }

    // W1-W7, N0-N2 and I1-I2 over one isolating run sequence.
    private void ResolveSequence(ReadOnlySpan<int> sequence, byte level, BidiClass sos, BidiClass eos)
    {
        int count = sequence.Length;
        BidiClass[] typesArray = ArrayPool<BidiClass>.Shared.Rent(count);
        try
        {
            Span<BidiClass> types = typesArray.AsSpan(0, count);
            for (int i = 0; i < count; i++)
            {
                Tick();
                types[i] = _types[sequence[i]];
            }

            ResolveWeak(types, sos);
            BidiClass embedding = (level & 1) == 0 ? BidiClass.L : BidiClass.R;
            if (!_codePoints.IsEmpty)
                ResolvePairedBrackets(sequence, types, sos, embedding);
            ResolveNeutrals(types, sos, eos, embedding);

            for (int i = 0; i < count; i++)
            {
                Tick();
                BidiClass type = types[i];
                int resolved = level;
                if ((level & 1) == 0)
                {
                    if (type == BidiClass.R)
                        resolved++;
                    else if (type is BidiClass.AN or BidiClass.EN)
                        resolved += 2;
                }
                else if (type is BidiClass.L or BidiClass.EN or BidiClass.AN)
                {
                    resolved++;
                }
                _levels[sequence[i]] = (byte)resolved;
            }
        }
        finally
        {
            ArrayPool<BidiClass>.Shared.Return(typesArray);
        }
    }

    private void ResolveWeak(Span<BidiClass> types, BidiClass sos)
    {
        int count = types.Length;

        // W1, then W2 and W3 in the same scan.
        BidiClass previous = sos;
        BidiClass lastStrong = sos;
        for (int i = 0; i < count; i++)
        {
            Tick();
            BidiClass type = types[i];
            if (type == BidiClass.NSM)
                type = types[i] = previous;
            else
                previous = IsIsolateInitiator(type) || type == BidiClass.PDI ? BidiClass.ON : type;

            if (type is BidiClass.L or BidiClass.R or BidiClass.AL)
                lastStrong = type;
            else if (type == BidiClass.EN && lastStrong == BidiClass.AL)
                types[i] = BidiClass.AN;
            if (type == BidiClass.AL)
                types[i] = BidiClass.R;
        }

        // W4: a separator changed here is never a neighbour of a later one, so the scan reads settled types.
        for (int i = 1; i < count - 1; i++)
        {
            Tick();
            BidiClass type = types[i];
            BidiClass before = types[i - 1];
            if (before != types[i + 1])
                continue;
            if (before == BidiClass.EN && type is BidiClass.ES or BidiClass.CS)
                types[i] = BidiClass.EN;
            else if (before == BidiClass.AN && type == BidiClass.CS)
                types[i] = BidiClass.AN;
        }

        // W5.
        for (int i = 0; i < count; )
        {
            Tick();
            if (types[i] != BidiClass.ET)
            {
                i++;
                continue;
            }
            int end = i;
            while (end < count && types[end] == BidiClass.ET)
            {
                Tick();
                end++;
            }
            if ((i > 0 && types[i - 1] == BidiClass.EN) || (end < count && types[end] == BidiClass.EN))
                types[i..end].Fill(BidiClass.EN);
            i = end;
        }

        // W6, then W7 in the same scan.
        lastStrong = sos;
        for (int i = 0; i < count; i++)
        {
            Tick();
            BidiClass type = types[i];
            if (type is BidiClass.ES or BidiClass.ET or BidiClass.CS)
                types[i] = BidiClass.ON;
            else if (type is BidiClass.L or BidiClass.R)
                lastStrong = type;
            else if (type == BidiClass.EN && lastStrong == BidiClass.L)
                types[i] = BidiClass.L;
        }
    }

    // The direction a resolved type counts as in N0-N2: EN and AN count as R; ON for a neutral.
    private static BidiClass Strong(BidiClass type) =>
        type switch
        {
            BidiClass.L => BidiClass.L,
            BidiClass.R or BidiClass.EN or BidiClass.AN => BidiClass.R,
            _ => BidiClass.ON,
        };

    // BD16 and N0.
    private void ResolvePairedBrackets(ReadOnlySpan<int> sequence, Span<BidiClass> types, BidiClass sos, BidiClass embedding)
    {
        int count = types.Length;
        int[] closerArray = ArrayPool<int>.Shared.Rent(count);
        int[] strongArray = ArrayPool<int>.Shared.Rent(2 * (count + 1));
        try
        {
            // BD16: the closing bracket of each pair, by its opening bracket's position.
            Span<int> closer = closerArray.AsSpan(0, count);
            closer.Fill(-1);
            Span<int> openPosition = stackalloc int[MaxPairingDepth];
            Span<int> openCloser = stackalloc int[MaxPairingDepth];
            int depth = 0;
            bool paired = false;
            for (int i = 0; i < count; i++)
            {
                Tick();
                if (types[i] != BidiClass.ON)
                    continue;
                int codePoint = _codePoints[sequence[i]];
                BidiBracketType bracket = UnicodeProperties.GetBracketType(codePoint);
                if (bracket == BidiBracketType.Open)
                {
                    if (depth == MaxPairingDepth)
                        break;
                    UnicodeProperties.TryGetPairedBracket(codePoint, out int pair);
                    openPosition[depth] = i;
                    openCloser[depth] = Canonical(pair);
                    depth++;
                }
                else if (bracket == BidiBracketType.Close)
                {
                    int canonical = Canonical(codePoint);
                    for (int k = depth - 1; k >= 0; k--)
                    {
                        Tick();
                        if (openCloser[k] != canonical)
                            continue;
                        closer[openPosition[k]] = i;
                        depth = k;
                        paired = true;
                        break;
                    }
                }
            }
            if (!paired)
                return;

            // Strong types before each position, for the inside of a pair: no pair resolved below lies inside a
            // pair resolved after it, so the counts taken before N0 hold for every pair.
            Span<int> strongL = strongArray.AsSpan(0, count + 1);
            Span<int> strongR = strongArray.AsSpan(count + 1, count + 1);
            strongL[0] = strongR[0] = 0;
            for (int i = 0; i < count; i++)
            {
                Tick();
                BidiClass strong = Strong(types[i]);
                strongL[i + 1] = strongL[i] + (strong == BidiClass.L ? 1 : 0);
                strongR[i + 1] = strongR[i] + (strong == BidiClass.R ? 1 : 0);
            }

            BidiClass opposite = embedding == BidiClass.L ? BidiClass.R : BidiClass.L;
            int scanned = 0;
            BidiClass context = sos;
            for (int open = 0; open < count; open++)
            {
                Tick();
                int close = closer[open];
                if (close < 0)
                    continue;
                int insideL = strongL[close] - strongL[open + 1];
                int insideR = strongR[close] - strongR[open + 1];
                bool hasEmbedding = (embedding == BidiClass.L ? insideL : insideR) > 0;
                bool hasOpposite = (embedding == BidiClass.L ? insideR : insideL) > 0;
                BidiClass resolved;
                if (hasEmbedding)
                {
                    resolved = embedding;
                }
                else if (hasOpposite)
                {
                    // The context before the opener: positions behind it change only before they are scanned.
                    for (; scanned < open; scanned++)
                    {
                        Tick();
                        BidiClass strong = Strong(types[scanned]);
                        if (strong != BidiClass.ON)
                            context = strong;
                    }
                    resolved = context == opposite ? opposite : embedding;
                }
                else
                {
                    continue;
                }
                SetBracket(sequence, types, open, resolved);
                SetBracket(sequence, types, close, resolved);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(closerArray);
            ArrayPool<int>.Shared.Return(strongArray);
        }
    }

    // A resolved bracket and the characters of original type NSM right after it.
    private void SetBracket(ReadOnlySpan<int> sequence, Span<BidiClass> types, int position, BidiClass resolved)
    {
        types[position] = resolved;
        for (int i = position + 1; i < types.Length && _classes[sequence[i]] == BidiClass.NSM; i++)
        {
            Tick();
            types[i] = resolved;
        }
    }

    // BD16 compares brackets under canonical equivalence: U+2329 and U+232A decompose to U+3008 and U+3009.
    private static int Canonical(int codePoint) =>
        UnicodeProperties.TryDecompose(codePoint, out int first, out int second) && second == 0 ? first : codePoint;

    // N1-N2.
    private void ResolveNeutrals(Span<BidiClass> types, BidiClass sos, BidiClass eos, BidiClass embedding)
    {
        int count = types.Length;
        for (int i = 0; i < count; )
        {
            Tick();
            if (!IsNeutralOrIsolate(types[i]))
            {
                i++;
                continue;
            }
            int end = i;
            while (end < count && IsNeutralOrIsolate(types[end]))
            {
                Tick();
                end++;
            }
            BidiClass before = i == 0 ? sos : Strong(types[i - 1]);
            BidiClass after = end == count ? eos : Strong(types[end]);
            types[i..end].Fill(before == after ? before : embedding);
            i = end;
        }
    }

    private static bool IsNeutralOrIsolate(BidiClass type) =>
        type
            is BidiClass.B
                or BidiClass.S
                or BidiClass.WS
                or BidiClass.ON
                or BidiClass.LRI
                or BidiClass.RLI
                or BidiClass.FSI
                or BidiClass.PDI;
}
