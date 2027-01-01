using Darkraise.IO;

namespace Darkraise.Inference.Tokenization;

/// <summary>What two neighbours become, and how early. The lowest order goes first.</summary>
internal readonly record struct Merge(double Order, int Token);

/// <summary>What a <see cref="BytePairModel"/> knows of its vocabulary.</summary>
internal sealed class BytePairVocabulary
{
    /// <summary>The token of each byte, or -1. Null when a word begins as characters and not as bytes.</summary>
    internal int[]? Bytes { get; init; }

    /// <summary>The token of each byte of a character that the vocabulary does not have; null when there are none.</summary>
    internal int[]? SpareBytes { get; init; }

    /// <summary>The tokens by their text; needed when a word begins as characters, and for whole words.</summary>
    internal ByteTrie? Tokens { get; init; }

    /// <summary>What two tokens become; null when any two do whose text together is one of <see cref="Tokens"/>.</summary>
    internal Dictionary<(int Left, int Right), Merge>? Merges { get; init; }

    /// <summary>How likely each token is, for a vocabulary without merges.</summary>
    internal double[] Scores { get; init; } = [];

    /// <summary>Whether a word that is a token becomes that token without merges.</summary>
    internal bool TakesWholeWords { get; init; }

    /// <summary>The token for a character without one, or -1.</summary>
    internal int Unknown { get; init; } = -1;

    /// <summary>Whether several unknown characters in a row are one token.</summary>
    internal bool FusesUnknown { get; init; }
}

/// <summary>Byte pair encoding: joins neighbours, the best pair first and the left one of two equal ones.</summary>
internal sealed class BytePairModel(BytePairVocabulary vocabulary) : TokenModel
{
    internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken)
    {
        if (word.IsEmpty)
            return;
        if (vocabulary.TakesWholeWords && vocabulary.Tokens!.Find(word) is >= 0 and int whole)
        {
            pieces.Add(new TokenPiece(whole, word.Length));
            return;
        }

        int first = pieces.Count;
        Part[] parts = Begin(word, out int count);
        Join(word, parts.AsSpan(0, count), cancellationToken);
        for (int i = 0; i >= 0; i = parts[i].Next)
        {
            Part part = parts[i];
            if (part.Token >= 0 || vocabulary.Bytes is not null)
                pieces.Add(new TokenPiece(part.Token, part.Length));
            else
                AddUnknown(word.Slice(part.Start, part.Length), pieces, first);
        }
    }

    private Part[] Begin(ReadOnlySpan<byte> word, out int count)
    {
        Part[] parts = AllocationHook.Allocate<Part>(word.Length);
        count = 0;
        bool isAfterUnknown = false;
        for (int start = 0, end = 0; end < word.Length; )
        {
            int token;
            if (vocabulary.Bytes is { } bytes)
            {
                // Where no token stands for what is unknown, a byte without one is left out before anything is joined, so its
                // neighbours can be: HunYuan has none for a carriage return, and both ends of a line are one token to it. The
                // place goes to a neighbour.
                token = bytes[word[end++]];
                if (token < 0 && vocabulary.Unknown >= 0)
                {
                    if (isAfterUnknown && vocabulary.FusesUnknown)
                    {
                        parts[count - 1].Length++;
                        start = end;
                        continue;
                    }

                    isAfterUnknown = true;
                    token = vocabulary.Unknown;
                }
                else if (token < 0 && end < word.Length)
                    continue;
                else if (token < 0 && count > 0)
                {
                    parts[count - 1].Length += end - start;
                    break;
                }
                else
                    isAfterUnknown = false;
            }
            else
            {
                end += SentencePieceNormalizer.CharacterLength(word[end..]);
                token = vocabulary.Tokens!.Find(word[start..end]);
            }

            parts[count] = new Part(token, start, end - start, count - 1, count + 1);
            count++;
            start = end;
        }

        parts[count - 1].Next = -1;
        return parts;
    }

    private void Join(ReadOnlySpan<byte> word, Span<Part> parts, CancellationToken cancellationToken)
    {
        PriorityQueue<Candidate, Turn> candidates = new();
        for (int i = 0; i + 1 < parts.Length; i++)
            Offer(word, parts, i, candidates);
        for (int step = 1; candidates.TryDequeue(out Candidate candidate, out Turn turn); step++)
        {
            if (step % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ref Part left = ref parts[turn.Place];
            // One of the two may have been joined with its other neighbour since.
            if (left.Length != candidate.LeftLength || left.Next < 0 || parts[left.Next].Length != candidate.RightLength)
                continue;
            ref Part right = ref parts[left.Next];
            left.Token = candidate.Token;
            left.Length += right.Length;
            left.Next = right.Next;
            right.Length = 0;
            if (left.Next >= 0)
            {
                parts[left.Next].Previous = turn.Place;
                Offer(word, parts, turn.Place, candidates);
            }

            if (left.Previous >= 0)
                Offer(word, parts, left.Previous, candidates);
        }
    }

    private void Offer(ReadOnlySpan<byte> word, ReadOnlySpan<Part> parts, int place, PriorityQueue<Candidate, Turn> candidates)
    {
        Part left = parts[place];
        Part right = parts[left.Next];
        Merge merge;
        if (vocabulary.Merges is { } merges)
        {
            if (!merges.TryGetValue((left.Token, right.Token), out merge))
                return;
        }
        else
        {
            int token = vocabulary.Tokens!.Find(word.Slice(left.Start, left.Length + right.Length));
            if (token < 0)
                return;
            merge = new Merge(-vocabulary.Scores[token], token);
        }

        candidates.Enqueue(new Candidate(merge.Token, left.Length, right.Length), new Turn(merge.Order, place));
    }

    private void AddUnknown(ReadOnlySpan<byte> character, List<TokenPiece> pieces, int first)
    {
        if (vocabulary.SpareBytes is { } spare)
        {
            bool hasAll = true;
            foreach (byte value in character)
                hasAll &= spare[value] >= 0;
            if (hasAll)
            {
                foreach (byte value in character)
                    pieces.Add(new TokenPiece(spare[value], 1));
                return;
            }
        }

        if (vocabulary.FusesUnknown && pieces.Count > first && pieces[^1].Token == vocabulary.Unknown)
            pieces[^1] = pieces[^1] with { Length = pieces[^1].Length + character.Length };
        else
            pieces.Add(new TokenPiece(vocabulary.Unknown, character.Length));
    }

    /// <summary>A part of the word. The parts are a list by their places; one that was joined to its left has the length 0.</summary>
    private record struct Part(int Token, int Start, int Length, int Previous, int Next);

    private readonly record struct Candidate(int Token, int LeftLength, int RightLength);

    private readonly record struct Turn(double Order, int Place) : IComparable<Turn>
    {
        public int CompareTo(Turn other)
        {
            int order = Order.CompareTo(other.Order);
            return order != 0 ? order : Place.CompareTo(other.Place);
        }
    }
}
