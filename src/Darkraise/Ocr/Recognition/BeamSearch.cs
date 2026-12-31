using Darkraise.Imaging;
using Darkraise.Ocr.Models;
using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Recognition;

/// <summary>
/// Finds the best text for the labels of a line: at each place the best ways go on, some of them only with words of the
/// dictionary, which count more. After <c>RecodeBeamSearch</c> of Tesseract 5.5.0.
/// </summary>
internal sealed class BeamSearch
{
    // What may follow a label: anything, only the label once more, or anything but it.
    private const int Anything = 0;
    private const int OnlyRepeated = 1;
    private const int NotRepeated = 2;
    private const int Continuations = 3;

    private const int Lengths = CharacterCodes.MaxLength + 1;
    private const int Lists = 2 * Continuations * Lengths;

    // How much less a word counts that is not in the dictionary.
    private const float OutsideFactor = 2.25f;
    private const double Offset = -0.085;
    private const float LeastInDictionary = -25f / 7;
    private const float LeastCertainty = -20;
    private const byte TopTwo = 0;
    private const byte Top = 1;
    private const byte NotTop = 2;

    private static readonly float s_leastLikelihood = MathF.Exp(LeastCertainty);

    // How many ways are kept, by how many labels of an unfinished character they end with.
    private static readonly int[] s_widths = [5, 10, 16, 16, 16, 16, 16, 16, 16, 16];

    private readonly CharacterSet _characters;
    private readonly CharacterCodes _codes;
    private readonly WordLists? _words;
    private readonly int _nullLabel;

    private readonly byte[] _ranks;
    private readonly BestList<int> _best = new();
    private readonly PathNode?[] _starts = new PathNode?[Continuations];
    private BestList<PathNode>[] _now = CreateLists();
    private BestList<PathNode>[] _before = CreateLists();
    private int _first;
    private int _second;

    internal BeamSearch(CharacterSet characters, CharacterCodes codes, WordLists? words, int labels, int nullLabel)
    {
        if (codes.LabelCount > labels)
            throw new MalformedFileException("The OCR model is damaged: its characters have labels that its network lacks.");
        if (codes.IsPart(nullLabel) || !codes.Root.Final.Contains(nullLabel))
            throw new MalformedFileException("The OCR model is damaged: it has no label for no character.");
        (_characters, _codes, _words, _nullLabel) = (characters, codes, words, nullLabel);
        _ranks = new byte[labels];
    }

    /// <summary>Finds the best way through the labels of a line, from the first place to the last.</summary>
    internal PathNode[] Find(FeatureMap labels, CancellationToken cancellationToken)
    {
        Array.ForEach(_now, list => list.Clear());
        for (int place = 0; place < labels.Width; place++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (_before, _now) = (_now, _before);
            Array.ForEach(_now, list => list.Clear());
            ReadOnlySpan<float> outputs = labels.Floats(place);
            Rank(outputs);
            if (place == 0)
            {
                Continue(null, 0, outputs, TopTwo);
                if (_words is not null)
                    Continue(null, ListOf(true, Anything, 0), outputs, TopTwo);
                continue;
            }

            Array.Clear(_starts);
            int found = 0;
            for (byte rank = TopTwo; rank <= NotTop && found == 0; rank++)
            {
                for (int list = 0; list < Lists; list++)
                {
                    for (int i = _before[list].Count - 1; i >= 0; i--)
                        Continue(_before[list][i], list, outputs, rank);
                }

                for (int list = 0; list < Lists; list++)
                {
                    if (list / Lengths % Continuations == Anything)
                        found += _now[list].Count;
                }
            }

            for (int i = 0; i < Continuations; i++)
            {
                if (_starts[i] is { } start)
                    Push(ListOf(true, i, 0), 0, start);
            }
        }

        return FindBestPath(labels.Width);
    }

    private static BestList<PathNode>[] CreateLists()
    {
        var lists = new BestList<PathNode>[Lists];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = new BestList<PathNode>();
        return lists;
    }

    private static int ListOf(bool isInDictionary, int continuation, int length) =>
        ((isInDictionary ? Continuations : 0) + continuation) * Lengths + length;

    private static float ToCertainty(float likelihood) => likelihood > s_leastLikelihood ? MathF.Log(likelihood) : LeastCertainty;

    private void Rank(ReadOnlySpan<float> outputs)
    {
        _ranks.AsSpan().Fill(NotTop);
        (_first, _second) = (-1, -1);
        _best.Clear();
        for (int i = 0; i < outputs.Length; i++)
        {
            if (_best.Count < s_widths[0] || outputs[i] > _best.WorstScore)
            {
                _best.Add(outputs[i], i);
                if (_best.Count > s_widths[0])
                    _best.RemoveWorst();
            }
        }

        while (_best.Count > 0)
        {
            int label = _best.RemoveWorst();
            _ranks[label] = _best.Count > 1 ? Top : TopTwo;
            if (_best.Count == 1)
                _second = label;
            else if (_best.Count == 0)
                _first = label;
        }

        _ranks[_nullLabel] = TopTwo;
    }

    private void Continue(PathNode? previous, int list, ReadOnlySpan<float> outputs, byte rank)
    {
        int length = list % Lengths,
            continuation = list / Lengths % Continuations;
        bool isInDictionary = list >= Continuations * Lengths;
        CharacterCodes.Prefix prefix = FindPrefix(previous, length);
        if (previous is not null)
        {
            bool isNull = previous.Label == _nullLabel;
            if (_ranks[previous.Label] == rank)
            {
                float likelihood = outputs[previous.Label];
                if (continuation != NotRepeated)
                    PushPart(previous, length, true, previous.Label, previous.Character, Weigh(likelihood), Anything);
                if (continuation == Anything && rank == TopTwo && !isNull)
                {
                    float certainty = Weigh(likelihood + outputs[_nullLabel]);
                    PushPart(previous, length, true, previous.Label, previous.Character, certainty, NotRepeated);
                }
            }

            if (continuation == OnlyRepeated)
                return;
            if (!isNull && length > 0 && _ranks[_nullLabel] == rank)
            {
                float certainty = Weigh(outputs[_nullLabel]);
                PushPart(previous, length, false, _nullLabel, PathNode.NoCharacter, certainty, Anything);
            }
        }

        foreach (int label in prefix.Final)
        {
            if (_ranks[label] != rank || previous?.Label == label)
                continue;
            float certainty = Weigh(outputs[label]);
            if (certainty < LeastCertainty && label != _nullLabel)
                continue;
            int character = length == 0 && label == _nullLabel ? PathNode.NoCharacter : prefix.After[label].Character;
            PushCharacter(previous, isInDictionary, label, character, certainty, Anything);
            if (rank == TopTwo && label != _nullLabel)
            {
                certainty = Weigh(WithNull(previous, continuation, label, outputs));
                PushCharacter(previous, isInDictionary, label, character, certainty, OnlyRepeated);
            }
        }

        foreach (int label in prefix.Next)
        {
            if (_ranks[label] != rank || previous?.Label == label)
                continue;
            PushPart(previous, length + 1, false, label, PathNode.NoCharacter, Weigh(outputs[label]), Anything);
            if (rank == TopTwo && label != _nullLabel)
            {
                float certainty = Weigh(WithNull(previous, continuation, label, outputs));
                PushPart(previous, length + 1, false, label, PathNode.NoCharacter, certainty, OnlyRepeated);
            }
        }

        void PushPart(
            PathNode? previous,
            int length,
            bool isRepeated,
            int label,
            int character,
            float certainty,
            int continuation
        )
        {
            if (isInDictionary)
            {
                if (certainty <= LeastInDictionary)
                    return;
            }
            else
            {
                certainty *= OutsideFactor;
                if (certainty < LeastCertainty && label != _nullLabel)
                    return;
            }

            WordOrigin origin = previous?.Origin ?? (isInDictionary ? WordOrigin.None : WordOrigin.Network);
            Push(ListOf(isInDictionary, continuation, length), length, previous, label, character, origin, certainty, isRepeated);
        }
    }

    private static float Weigh(float likelihood) => (float)(ToCertainty(likelihood) + Offset);

    // A label is as likely as it is with nothing beside it, and with the end of the last one when only these two are likely.
    private float WithNull(PathNode? previous, int continuation, int label, ReadOnlySpan<float> outputs)
    {
        float likelihood = outputs[label] + outputs[_nullLabel];
        if (
            previous is not null
            && continuation == Anything
            && previous.Label != _nullLabel
            && ((previous.Label == _first && label == _second) || (label == _first && previous.Label == _second))
        )
            likelihood += outputs[previous.Label];
        return likelihood;
    }

    // The labels of the unfinished character that a way ends with.
    private CharacterCodes.Prefix FindPrefix(PathNode? node, int length)
    {
        Span<int> labels = stackalloc int[Lengths];
        for (int i = length - 1; i >= 0 && node is not null; i--)
        {
            while (node.IsRepeated || node.Label == _nullLabel)
                node = node.Previous!;
            labels[i] = node.Label;
            node = node.Previous;
        }

        CharacterCodes.Prefix prefix = _codes.Root;
        foreach (int label in labels[..length])
            prefix = prefix.After[label];
        return prefix;
    }

    private void PushCharacter(
        PathNode? previous,
        bool isInDictionary,
        int label,
        int character,
        float certainty,
        int continuation
    )
    {
        if (isInDictionary)
        {
            if (certainty > LeastInDictionary)
                PushWord(previous, label, character, certainty, continuation);
            return;
        }

        Push(ListOf(false, continuation, 0), 0, previous, label, character, WordOrigin.Network, certainty * OutsideFactor);
        if (_words is null)
            return;
        // Behind a space, and behind a character of a script without spaces, a word of the dictionary can start.
        if (character == CharacterSet.Space)
        {
            if (certainty > LeastInDictionary)
                PushStart(previous, label, character, WordOrigin.None, false, false, certainty, continuation);
        }
        else if (!IsSpaceDelimited(character))
        {
            float outside = certainty * OutsideFactor;
            PushStart(previous, label, character, WordOrigin.Network, false, false, outside, continuation);
        }
    }

    private bool IsSpaceDelimited(int character) => character == PathNode.NoCharacter || _characters[character].IsSpaceDelimited;

    private void PushWord(PathNode? previous, int label, int character, float certainty, int continuation)
    {
        int inside = ListOf(true, continuation, 0),
            outside = ListOf(false, continuation, 0);
        if (character == PathNode.NoCharacter)
        {
            Push(inside, 0, previous, label, character, WordOrigin.None, certainty);
            return;
        }

        float score = certainty + (previous?.Score ?? 0);
        if (IsTooBad(inside) && IsTooBad(outside))
            return;
        PathNode? last = previous;
        while (last is not null && (last.Character == PathNode.NoCharacter || last.IsRepeated))
            last = last.Previous;
        if (character == CharacterSet.Space)
        {
            if (last is { EndsWord: true })
            {
                PushStart(previous, label, character, last.Origin, false, false, certainty, continuation);
                Push(outside, 0, previous, label, character, last.Origin, certainty);
            }

            return;
        }

        if (
            last is { StartsDictionary: true, Character: not CharacterSet.Space }
            && IsSpaceDelimited(last.Character)
            && IsSpaceDelimited(character)
        )
            return;
        WordPosition[]? from = last is null ? _words!.Start : last.Words;
        if (from is null)
            return;
        var to = new List<WordPosition>();
        WordOrigin origin = _words!.Follow(from, character, to, out bool isEnd);
        if (origin == WordOrigin.None)
            return;
        bool startsWord = last?.StartsDictionary ?? true;
        Push(inside, 0, previous, label, character, origin, certainty, false, startsWord, isEnd, to);
        if (isEnd && !_characters.IsSpaceDelimited)
        {
            PushStart(previous, label, character, origin, startsWord, true, certainty, continuation);
            Push(outside, 0, previous, label, character, origin, certainty, false, startsWord, true);
        }

        bool IsTooBad(int list) => _now[list].Count >= s_widths[0] && score <= (float)_now[list].WorstScore;
    }

    private void PushStart(
        PathNode? previous,
        int label,
        int character,
        WordOrigin origin,
        bool startsWord,
        bool endsWord,
        float certainty,
        int continuation
    )
    {
        float score = certainty + (previous?.Score ?? 0);
        if (_starts[continuation] is { } best && score <= best.Score)
            return;
        _starts[continuation] = new PathNode
        {
            Label = label,
            Character = character,
            Origin = origin,
            StartsDictionary = true,
            StartsWord = startsWord,
            EndsWord = endsWord,
            Certainty = certainty,
            Score = score,
            Previous = previous,
            Words = _words!.Start,
            Hash = HashOf(label, false, previous),
        };
    }

    private void Push(
        int list,
        int length,
        PathNode? previous,
        int label,
        int character,
        WordOrigin origin,
        float certainty,
        bool isRepeated = false,
        bool startsWord = false,
        bool endsWord = false,
        List<WordPosition>? words = null
    )
    {
        float score = certainty + (previous?.Score ?? 0);
        if (_now[list].Count >= s_widths[length] && score <= (float)_now[list].WorstScore)
            return;
        Push(
            list,
            length,
            new PathNode
            {
                Label = label,
                Character = character,
                Origin = origin,
                StartsWord = startsWord,
                EndsWord = endsWord,
                IsRepeated = isRepeated,
                Certainty = certainty,
                Score = score,
                Previous = previous,
                Words = words is null ? null : [.. words],
                Hash = HashOf(label, isRepeated, previous),
            }
        );
    }

    private void Push(int list, int length, PathNode node)
    {
        BestList<PathNode> nodes = _now[list];
        if (nodes.Count >= s_widths[length] && node.Score <= (float)nodes.WorstScore)
            return;
        for (int i = 0; i < nodes.Count; i++)
        {
            PathNode other = nodes[i];
            if (
                (other.Label, other.Hash, other.Origin, other.StartsDictionary)
                != (node.Label, node.Hash, node.Origin, node.StartsDictionary)
            )
                continue;
            if (node.Score > other.Score)
                nodes.Replace(i, node.Score, node);
            return;
        }

        nodes.Add(node.Score, node);
        if (nodes.Count > s_widths[length])
            nodes.RemoveWorst();
    }

    private ulong HashOf(int label, bool isRepeated, PathNode? previous)
    {
        ulong hash = previous?.Hash ?? 0;
        if (isRepeated || label == _nullLabel)
            return hash;
        ulong labels = (ulong)_codes.LabelCount,
            carry = (hash >> 32) * labels >> 32;
        return hash * labels + carry + (ulong)label;
    }

    private PathNode[] FindBestPath(int length)
    {
        PathNode? best = null;
        for (int continuation = 0; continuation < Continuations; continuation++)
        {
            if (continuation == OnlyRepeated)
                continue;
            for (int i = 0; i < 2; i++)
            {
                BestList<PathNode> nodes = _now[ListOf(i == 1, continuation, 0)];
                for (int at = 0; at < nodes.Count; at++)
                {
                    if ((best is null || nodes[at].Score > best.Score) && (i == 0 || IsWhole(nodes[at])))
                        best = nodes[at];
                }
            }
        }

        var path = new PathNode[best is null ? 0 : length];
        for (int i = path.Length - 1; i >= 0; i--)
        {
            path[i] = best!;
            best = best!.Previous;
        }

        return path;
    }

    // Whether a way in the dictionary ends behind a word.
    private static bool IsWhole(PathNode? node)
    {
        while (node is not null && (node.Character == PathNode.NoCharacter || node.IsRepeated))
            node = node.Previous;
        return node is { EndsWord: true } or { Character: CharacterSet.Space };
    }
}
