// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ans.cc, dec_ans.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// Replaces repeated values of a stream by matches: a length token in the context of the match's first value, then a
// distance token in the context after the caller's. A match may cross contexts, because only values are compared.
internal static class JxlLz77
{
    public const uint MinLength = 3;

    // kWindowSize, the farthest a match reaches back.
    private const int MaxWindow = 1 << 20;

    // A match shorter than this is given up for a longer one at the next value.
    private const int MaxLazyLength = 256;

    // The neighbours a distance symbol names when the stream is rows of samples: columns, then rows back.
    private static ReadOnlySpan<sbyte> SpecialDistances =>
        [
            0,
            1,
            1,
            0,
            1,
            1,
            -1,
            1,
            0,
            2,
            2,
            0,
            1,
            2,
            -1,
            2,
            2,
            1,
            -2,
            1,
            2,
            2,
            -2,
            2,
            0,
            3,
            3,
            0,
            1,
            3,
            -1,
            3,
            3,
            1,
            -3,
            1,
            2,
            3,
            -2,
            3,
            3,
            2,
            -3,
            2,
            0,
            4,
            4,
            0,
            1,
            4,
            -1,
            4,
            4,
            1,
            -4,
            1,
            3,
            3,
            -3,
            3,
            2,
            4,
            -2,
            4,
            4,
            2,
            -4,
            2,
            0,
            5,
            3,
            4,
            -3,
            4,
            4,
            3,
            -4,
            3,
            5,
            0,
            1,
            5,
            -1,
            5,
            5,
            1,
            -5,
            1,
            2,
            5,
            -2,
            5,
            5,
            2,
            -5,
            2,
            4,
            4,
            -4,
            4,
            3,
            5,
            -3,
            5,
            5,
            3,
            -5,
            3,
            0,
            6,
            6,
            0,
            1,
            6,
            -1,
            6,
            6,
            1,
            -6,
            1,
            2,
            6,
            -2,
            6,
            6,
            2,
            -6,
            2,
            4,
            5,
            -4,
            5,
            5,
            4,
            -5,
            4,
            3,
            6,
            -3,
            6,
            6,
            3,
            -6,
            3,
            0,
            7,
            7,
            0,
            1,
            7,
            -1,
            7,
            5,
            5,
            -5,
            5,
            7,
            1,
            -7,
            1,
            4,
            6,
            -4,
            6,
            6,
            4,
            -6,
            4,
            2,
            7,
            -2,
            7,
            7,
            2,
            -7,
            2,
            3,
            7,
            -3,
            7,
            7,
            3,
            -7,
            3,
            5,
            6,
            -5,
            6,
            6,
            5,
            -6,
            5,
            8,
            0,
            4,
            7,
            -4,
            7,
            7,
            4,
            -7,
            4,
            8,
            1,
            8,
            2,
            6,
            6,
            -6,
            6,
            8,
            3,
            5,
            7,
            -5,
            7,
            7,
            5,
            -7,
            5,
            8,
            4,
            6,
            7,
            -6,
            7,
            7,
            6,
            -7,
            6,
            8,
            5,
            7,
            7,
            -7,
            7,
            8,
            6,
            8,
            7,
        ];

    // What the greedy search takes a match's length and distance to cost, by symbol.
    private static ReadOnlySpan<double> LengthCosts =>
        [
            2.797667318563126,
            3.213177690381199,
            2.5706009246743737,
            2.408392498667534,
            2.829649191872326,
            3.3923087753324577,
            4.029267451554331,
            4.415576699706408,
            4.509357574741465,
            9.21481543803004,
            10.020590190114898,
            11.858671627804766,
            12.45853300490526,
            11.713105831990857,
            12.561996324849314,
            13.775477692278367,
            13.174027068768641,
        ];

    private static ReadOnlySpan<double> DistanceCosts =>
        [
            6.368282626312716,
            5.680793277090298,
            8.347404197105247,
            7.641619201599141,
            6.914328374119438,
            7.959808291537444,
            8.70023120759855,
            8.71378518934703,
            9.379132523982769,
            9.110472749092708,
            9.159029569270908,
            9.430936766731973,
            7.278284055315169,
            7.8278514904267755,
            10.026641158289236,
            9.976049229827066,
            9.64351607048908,
            9.563403863480442,
            10.171474111762747,
            10.45950155077234,
            9.994813912104219,
            10.322524683741156,
            8.465808729388186,
            8.756254166066853,
            10.160930174662234,
            10.247329273413435,
            10.04090403724809,
            10.129398517544082,
            9.342311691539546,
            9.07608009102374,
            10.104799540677513,
            10.378079384990906,
            10.165828974075072,
            10.337595322341553,
            7.940557464567944,
            10.575665823319431,
            11.023344321751955,
            10.736144698831827,
            11.118277044595054,
            7.468468230648442,
            10.738305230932939,
            10.906980780216568,
            10.163468216353817,
            10.17805759656433,
            11.167283670483565,
            11.147050200274544,
            10.517921919244333,
            10.651764778156886,
            10.17074446448919,
            11.217636876224745,
            11.261630721139484,
            11.403140815247259,
            10.892472096873417,
            11.1859607804481,
            8.017346947551262,
            7.895143720278828,
            11.036577113822025,
            11.170562110315794,
            10.326988722591086,
            10.40872184751056,
            11.213498225466386,
            11.30580635516863,
            10.672272515665442,
            10.768069466228063,
            11.145257364153565,
            11.64668307145549,
            10.593156194627339,
            11.207499484844943,
            10.767517766396908,
            10.826629811407042,
            10.737764794499988,
            10.6200448518045,
            10.191315385198092,
            8.468384171390085,
            11.731295299170432,
            11.824619886654398,
            10.41518844301179,
            10.16310536548649,
            10.539423685097576,
            10.495136599328031,
            10.469112847728267,
            11.72057686174922,
            10.910326337834674,
            11.378921834673758,
            11.847759036098536,
            11.92071647623854,
            10.810628276345282,
            11.008601085273893,
            11.910326337834674,
            11.949212023423133,
            11.298614839104337,
            11.611603659010392,
            10.472930394619985,
            11.835564720850282,
            11.523267392285337,
            12.01055816679611,
            8.413029688994023,
            11.895784139536406,
            11.984679534970505,
            11.220654278717394,
            11.716311684833672,
            10.61036646226114,
            10.89849965960364,
            10.203762898863669,
            10.997560826267238,
            11.484217379438984,
            11.792836176993665,
            12.24310468755171,
            11.464858097919262,
            12.212747017409377,
            11.425595666074955,
            11.572048533398757,
            12.742093965163013,
            11.381874288645637,
            12.191870445817015,
            11.683156920035426,
            11.152442115262197,
            11.90303691580457,
            11.653292787169159,
            11.938615382266098,
            16.970641701570223,
            16.853602280380002,
            17.26240782594733,
            16.644655390108507,
            17.14310889757499,
            16.910935455445955,
            17.505678976959697,
            17.213498225466388,
            2.4162310293553024,
            3.494587244462329,
            3.5258600986408344,
            3.4959806589517095,
            3.098390886949687,
            3.343454654302911,
            3.588847442290287,
            4.14614790111827,
            5.152948641990529,
            7.433696808092598,
            9.716311684833672,
        ];

    // ApplyLZ77: searches matches as parameters say and, when they save enough bits, puts the shorter token lists into
    // streams and returns true; otherwise streams keep their tokens. minSymbol is the symbol of the shortest length.
    public static bool Apply(
        JxlHistogramParameters parameters,
        int contexts,
        IReadOnlyList<JxlTokenBuffer> streams,
        uint minSymbol,
        CancellationToken cancellationToken
    )
    {
        if (parameters.Lz77 == JxlLz77Method.None)
        {
            return false;
        }

        var costs = new SymbolCosts(contexts, parameters.ForceHuffman, streams, minSymbol, cancellationToken);
        var matched = new JxlTokenBuffer[streams.Count];
        float saved = 0;
        long total = 0;
        for (int i = 0; i < matched.Length; i++)
        {
            ReadOnlySpan<JxlToken> tokens = streams[i].Tokens;
            int width = RowLength(parameters, i);
            total += tokens.Length;
            matched[i] =
                parameters.Lz77 == JxlLz77Method.RunLength
                    ? FindRuns(tokens, width, (uint)contexts, costs, ref saved, cancellationToken)
                    : FindMatches(tokens, width, (uint)contexts, costs, ref saved, cancellationToken);
        }

        if (saved <= (total * 0.2) + 16)
        {
            return false;
        }

        if (parameters.Lz77 == JxlLz77Method.Optimal)
        {
            costs = new SymbolCosts(contexts + 1, parameters.ForceHuffman, matched, minSymbol, cancellationToken);
            for (int i = 0; i < matched.Length; i++)
            {
                int width = RowLength(parameters, i);
                matched[i] = FindCheapest(streams[i].Tokens, width, (uint)contexts, costs, cancellationToken);
            }
        }

        for (int i = 0; i < matched.Length; i++)
        {
            streams[i].Replace(matched[i].Tokens.ToArray(), matched[i].Count);
        }

        return true;
    }

    private static int RowLength(JxlHistogramParameters parameters, int stream) =>
        parameters.ImageWidths.Count > stream ? parameters.ImageWidths[stream] : 0;

    // ApplyLZ77_RLE: runs of the value before them only.
    private static JxlTokenBuffer FindRuns(
        ReadOnlySpan<JxlToken> tokens,
        int width,
        uint distanceContext,
        SymbolCosts costs,
        ref float saved,
        CancellationToken cancellationToken
    )
    {
        float[] running = costs.Accumulate(tokens, cancellationToken);
        var output = new JxlToken[tokens.Length];
        int count = 0;
        uint distance = width != 0 ? 1u : 0u;
        for (int i = 0; i < tokens.Length; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            int run = 0;
            while (i > 0 && i + run < tokens.Length && tokens[i + run].Value == tokens[i - 1].Value)
            {
                run++;
            }

            float cost = running[i + run] - running[i];
            float matchCost = run >= MinLength ? JxlBitReader.CeilLog2Nonzero((uint)run - MinLength + 1) + 1 : 0;
            if (run < MinLength || cost <= matchCost)
            {
                run = Math.Max(run, 1);
                tokens.Slice(i, run).CopyTo(output.AsSpan(count));
                count += run;
            }
            else
            {
                output[count++] = new JxlToken(tokens[i].Context, (uint)run - MinLength, isLz77Length: true);
                output[count++] = new JxlToken(distanceContext, distance);
                saved += cost - matchCost;
            }

            i += run;
        }

        return ToBuffer(output, count);
    }

    // ApplyLZ77_LZ77: at each value the longest match, or the one at the next value when it is longer.
    private static JxlTokenBuffer FindMatches(
        ReadOnlySpan<JxlToken> tokens,
        int width,
        uint distanceContext,
        SymbolCosts costs,
        ref float saved,
        CancellationToken cancellationToken
    )
    {
        float[] running = costs.Accumulate(tokens, cancellationToken);
        var output = new JxlToken[tokens.Length];
        int count = 0;
        var chain = new HashChain(tokens, width);

        // The values before this one are in the chain.
        int added = 0;
        for (int i = 0; i < tokens.Length; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            added = chain.AddUpTo(i + 1, added);
            var (length, distance) = chain.FindLongest(i);
            if (length >= MinLength && length < MaxLazyLength && i + 1 < tokens.Length)
            {
                added = chain.AddUpTo(i + 2, added);
                var next = chain.FindLongest(i + 1);
                if (next.Length > length)
                {
                    output[count++] = tokens[i++];
                    (length, distance) = next;
                }
            }

            if (length < MinLength)
            {
                output[count++] = tokens[i++];
                continue;
            }

            float cost = running[i + length] - running[i];
            uint context = tokens[i].Context;
            float matchCost = LengthCost((uint)length - MinLength) + DistanceCost(distance) + costs.MatchPenalty(context);
            if (matchCost <= cost)
            {
                output[count++] = new JxlToken(context, (uint)length - MinLength, isLz77Length: true);
                output[count++] = new JxlToken(distanceContext, distance);
                saved += cost - matchCost;
            }
            else
            {
                tokens.Slice(i, length).CopyTo(output.AsSpan(count));
                count += length;
            }

            i += length;
            added = chain.AddUpTo(i, added);
        }

        return ToBuffer(output, count);
    }

    // ApplyLZ77_Optimal: the matches and values that cost least together, under the costs the greedy search's result has.
    private static JxlTokenBuffer FindCheapest(
        ReadOnlySpan<JxlToken> tokens,
        int width,
        uint distanceContext,
        SymbolCosts costs,
        CancellationToken cancellationToken
    )
    {
        float[] running = costs.Accumulate(tokens, cancellationToken);
        var chain = new HashChain(tokens, width);

        // The cheapest last step of the first i values: a value, whose Distance is 0, or a match of distance symbol
        // Distance - 1.
        var steps = new (int Length, uint Distance, uint Context, float Cost)[tokens.Length + 1];
        steps.AsSpan(1).Fill((0, 0, 0, float.MaxValue));
        Span<(int Length, uint Distance)> matches = stackalloc (int, uint)[HashChain.MaxMatches];
        var distances = new uint[tokens.Length + 1];
        int runs = 0;
        int skipped = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            chain.AddUpTo(i + 1, i);
            float cost = steps[i].Cost + running[i + 1] - running[i];
            if (steps[i + 1].Cost > cost)
            {
                steps[i + 1] = (1, 0, tokens[i].Context, cost);
            }

            if (skipped > 0)
            {
                skipped--;
                continue;
            }

            // By length the nearest distance found for it, or for a longer match, whose start serves as well.
            int size = 0;
            foreach (var (length, distance) in matches[..chain.FindMatches(i, matches)])
            {
                if (size <= length)
                {
                    distances.AsSpan(size, length + 1 - size).Fill(distance);
                    size = length + 1;
                }

                distances[length] = Math.Min(distances[length], distance);
            }

            if (size <= MinLength)
            {
                continue;
            }

            uint nearest = distances[size - 1];
            for (int length = size - 1; length >= MinLength; length--)
            {
                nearest = Math.Min(nearest, distances[length]);
                distances[length] = nearest;
            }

            for (int length = (int)MinLength; length < size; length++)
            {
                float matchCost =
                    costs.LengthBits(tokens[i].Context, (uint)length - MinLength)
                    + costs.ValueBits(distanceContext, distances[length]);
                cost = steps[i].Cost + matchCost;
                if (steps[i + length].Cost > cost)
                {
                    steps[i + length] = (length, distances[length] + 1, tokens[i].Context, cost);
                }
            }

            // In a long run of one value all but its first and last eight are skipped, whose matches would cost quadratic
            // time.
            runs = distances[size - 1] == (width != 0 ? 1u : 0u) ? runs + 1 : 0;
            if (runs >= 8 && size > 9)
            {
                skipped = size - 10;
                runs = 0;
            }
        }

        var output = new JxlToken[tokens.Length];
        int count = 0;
        for (int end = tokens.Length; end > 0; )
        {
            var (length, distance, context, _) = steps[end];
            if (distance != 0)
            {
                output[count++] = new JxlToken(distanceContext, distance - 1);
                output[count++] = new JxlToken(context, (uint)length - MinLength, isLz77Length: true);
            }
            else
            {
                output[count++] = tokens[end - 1];
            }

            end -= length;
        }

        output.AsSpan(0, count).Reverse();
        return ToBuffer(output, count);
    }

    private static JxlTokenBuffer ToBuffer(JxlToken[] tokens, int count)
    {
        var buffer = new JxlTokenBuffer();
        buffer.Replace(tokens, count);
        return buffer;
    }

    private static float LengthCost(uint length)
    {
        uint symbol = new JxlUintConfig(1, 0, 0).Encode(length, out int count, out _);
        return (float)LengthCosts[(int)Math.Min(symbol, (uint)LengthCosts.Length - 1)] + count;
    }

    private static float DistanceCost(uint distance)
    {
        uint symbol = new JxlUintConfig(7, 0, 0).Encode(distance, out int count, out _);
        return (float)DistanceCosts[(int)Math.Min(symbol, (uint)DistanceCosts.Length - 1)] + count;
    }

    // SymbolCostEstimator: the bits of each symbol in each context, had every context a code of its own.
    private sealed class SymbolCosts
    {
        private readonly float[] _bits;
        private readonly float[] _matchPenalties;
        private readonly int _stride;
        private readonly uint _minSymbol;

        public SymbolCosts(
            int contexts,
            bool wholeBits,
            IReadOnlyList<JxlTokenBuffer> streams,
            uint minSymbol,
            CancellationToken cancellationToken
        )
        {
            JxlHistogram[] histograms = JxlEntropyEncoder.CountSymbols(
                JxlUintConfig.Default,
                contexts,
                streams,
                minSymbol,
                cancellationToken
            );
            foreach (JxlHistogram histogram in histograms)
            {
                _stride = Math.Max(_stride, histogram.Counts.Length);
            }

            _minSymbol = minSymbol;
            _bits = new float[checked(contexts * _stride)];
            _matchPenalties = new float[contexts];
            for (int i = 0; i < contexts; i++)
            {
                ReadOnlySpan<int> counts = histograms[i].Counts;
                float inverseTotal = 1.0f / (histograms[i].Total + 1e-8f);
                float total = 0;
                for (int j = 0; j < counts.Length; j++)
                {
                    float bits = 0;
                    if (counts[j] == 0)
                    {
                        bits = JxlAnsEncoder.LogTableSize;
                    }
                    else if (counts[j] != histograms[i].Total)
                    {
                        bits = -JxlAnsEncoder.FastLog2f(counts[j] * inverseTotal);
                        bits = wholeBits ? MathF.Ceiling(bits) : bits;
                    }

                    _bits[(i * _stride) + j] = bits;
                    total += bits * counts[j];
                }

                _matchPenalties[i] = Math.Max(0f, 6.0f - (total * inverseTotal));
            }
        }

        // What a length costs beside its own bits in a context whose symbols cost little.
        public float MatchPenalty(uint context) => _matchPenalties[context];

        public float ValueBits(uint context, uint value)
        {
            uint symbol = JxlUintConfig.Default.Encode(value, out int count, out _);
            return count + _bits[(int)((context * (uint)_stride) + symbol)];
        }

        // A length longer than all counted ones reads on into the next context's costs, as libjxl does; there always is one,
        // because the last context is that of the distances.
        public float LengthBits(uint context, uint length)
        {
            uint symbol = _minSymbol + JxlUintConfig.Lengths.Encode(length, out int count, out _);
            return count + _bits[(int)((context * (uint)_stride) + symbol)];
        }

        // The bits of the values before each one, and of all of them at the end.
        public float[] Accumulate(ReadOnlySpan<JxlToken> tokens, CancellationToken cancellationToken)
        {
            var running = new float[tokens.Length + 1];
            int i = 0;
            while (!tokens.IsEmpty)
            {
                foreach (JxlToken token in JxlEntropyEncoder.TakeSlice(ref tokens, cancellationToken))
                {
                    uint symbol = JxlUintConfig.Default.Encode(token.Value, out int count, out _);
                    running[i + 1] = _bits[(int)((token.Context * (uint)_stride) + symbol)] + count + running[i];
                    i++;
                }
            }

            return running;
        }
    }

    // The earlier places where the same three values start, latest first, and beside them those where as long a run of zeros
    // does.
    private sealed class HashChain
    {
        // maxchainlength, the places looked at.
        public const int MaxMatches = 256;

        private const int HashValues = 32768;
        private const int HashShift = 5;

        private readonly uint[] _values;
        private readonly int _windowMask;
        private readonly int[] _head = new int[HashValues];
        private readonly int[] _chain;
        private readonly int[] _hashes;
        private readonly int[] _zeroHead;
        private readonly int[] _zeroChain;
        private readonly int[] _zeros;
        private readonly Dictionary<int, uint> _specialDistances = [];
        private readonly int _specialCount;
        private int _zeroRun;

        public HashChain(ReadOnlySpan<JxlToken> tokens, int width)
        {
            _values = new uint[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
            {
                _values[i] = tokens[i].Value;
            }

            int window = (int)Math.Min(BitOperations.RoundUpToPowerOf2((uint)Math.Max(tokens.Length, 1)), MaxWindow);
            _windowMask = window - 1;
            _chain = new int[window];
            _hashes = new int[window];
            _zeroHead = new int[window + 1];
            _zeroChain = new int[window];
            _zeros = new int[window];
            Array.Fill(_head, -1);
            Array.Fill(_hashes, -1);
            Array.Fill(_zeroHead, -1);

            // An end of a chain points at itself.
            for (int i = 0; i < window; i++)
            {
                _chain[i] = i;
                _zeroChain[i] = i;
            }

            if (width != 0)
            {
                _specialCount = SpecialDistances.Length / 2;
                for (int i = _specialCount - 1; i >= 0; i--)
                {
                    int distance = SpecialDistances[2 * i] + (width * SpecialDistances[(2 * i) + 1]);
                    _specialDistances[Math.Max(distance, 1)] = (uint)i;
                }
            }
        }

        // Adds the values from the added ones up to end, and returns end.
        public int AddUpTo(int end, int added)
        {
            for (int position = added; position < end; position++)
            {
                Add(position);
            }

            return end;
        }

        // FindMatch: the longest match at position and of equally long ones the nearest; a length of 1 when there is none.
        public (int Length, uint Distance) FindLongest(int position)
        {
            Span<(int Length, uint Distance)> matches = stackalloc (int, uint)[MaxMatches];
            var best = (Length: 1, Distance: 0u);
            foreach (var match in matches[..FindMatches(position, matches)])
            {
                if (match.Length > best.Length || (match.Length == best.Length && match.Distance < best.Distance))
                {
                    best = match;
                }
            }

            return best;
        }

        // FindMatches: the lengths and distance symbols of the matches at position, which has just been added, into matches.
        // Returns their count.
        public int FindMatches(int position, Span<(int Length, uint Distance)> matches)
        {
            int windowPosition = position & _windowMask;
            int hash = Hash(position);
            int place = _chain[windowPosition];
            int previousDistance = 0;
            int longest = 0;
            int count = 0;
            for (int looked = 0; looked < MaxMatches; looked++)
            {
                int distance = (windowPosition - place) & _windowMask;
                if (distance < previousDistance)
                {
                    break;
                }

                previousDistance = distance;
                int length = 0;
                if (distance > 0)
                {
                    int known = _zeroRun > 3 ? Math.Min(_zeroRun - 1, _zeros[place]) : 0;
                    known = Math.Min(known, _values.Length - position - 1);
                    ReadOnlySpan<uint> here = _values.AsSpan(position + known);
                    length = known + here.CommonPrefixLength(_values.AsSpan(position + known - distance, here.Length));
                    if (length >= MinLength && length + 2 >= longest)
                    {
                        uint symbol = _specialDistances.TryGetValue(distance, out uint special)
                            ? special
                            : (uint)(_specialCount + distance - 1);
                        matches[count++] = (length, symbol);
                        longest = Math.Max(longest, length);
                    }
                }

                if (_zeroRun >= 3 && length > _zeroRun)
                {
                    if (place == _zeroChain[place])
                    {
                        break;
                    }

                    place = _zeroChain[place];
                    if (_zeros[place] != _zeroRun)
                    {
                        break;
                    }
                }
                else
                {
                    if (place == _chain[place])
                    {
                        break;
                    }

                    // A place that has been used again since is out of the window.
                    place = _chain[place];
                    if (_hashes[place] != hash)
                    {
                        break;
                    }
                }
            }

            return count;
        }

        private void Add(int position)
        {
            int hash = Hash(position);
            int place = position & _windowMask;
            _hashes[place] = hash;
            if (_head[hash] != -1)
            {
                _chain[place] = _head[hash];
            }

            _head[hash] = place;
            if (position > 0 && _values[position] != _values[position - 1])
            {
                _zeroRun = 0;
            }

            _zeroRun = CountZeros(position);
            _zeros[place] = _zeroRun;
            if (_zeroHead[_zeroRun] != -1)
            {
                _zeroChain[place] = _zeroHead[_zeroRun];
            }

            _zeroHead[_zeroRun] = place;
        }

        private int Hash(int position)
        {
            if (position + 2 >= _values.Length)
            {
                return 0;
            }

            uint hash = _values[position];
            hash ^= _values[position + 1] << HashShift;
            hash ^= _values[position + 2] << (HashShift * 2);
            return (int)(hash & (HashValues - 1));
        }

        // The zeros from position on, at most a window of them, counted on from those at the position before.
        private int CountZeros(int position)
        {
            int end = Math.Min(position + _windowMask + 1, _values.Length);
            if (_zeroRun > 0)
            {
                bool full = _zeroRun >= _windowMask && _values[end - 1] == 0 && end == position + _windowMask + 1;
                return full ? _zeroRun : _zeroRun - 1;
            }

            int zeros = _values.AsSpan(position, end - position).IndexOfAnyExcept(0u);
            return zeros < 0 ? end - position : zeros;
        }
    }
}
