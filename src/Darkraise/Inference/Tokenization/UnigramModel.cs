using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Tokenization;

/// <summary>Cuts a text into the pieces of a SentencePiece model whose scores have the largest sum. Thread-safe.</summary>
internal sealed class UnigramModel : TokenModel
{
    private const float UnknownPenalty = 10;
    private const float ScoreRebase = 100_000;

    private readonly ByteTrie _trie;

    // Of a piece that is always kept whole NaN, because its score follows from its length.
    private readonly double[] _scores;
    private readonly double _unknownScore;
    private readonly int _unknownPiece;
    private readonly bool _sumsInSingle;

    /// <summary>Makes the search table of a model.</summary>
    /// <exception cref="FileFormatException">The model is not a unigram model, or has a piece twice.</exception>
    internal UnigramModel(SentencePieceModel model, CancellationToken cancellationToken = default)
    {
        if (model.Type != SentencePieceModelType.Unigram)
            throw new UnsupportedFormatException(
                $"The SentencePiece model is of the type {model.Type.ToString().ToUpperInvariant()}; only UNIGRAM is supported."
            );
        _sumsInSingle = true;
        _unknownPiece = model.UnknownPiece;
        _scores = AllocationHook.Allocate<double>(model.Pieces.Count);
        List<(byte[] Key, int Value)> entries = new(model.Pieces.Count);
        float lowest = float.MaxValue;
        for (int i = 0; i < model.Pieces.Count; i++)
        {
            SentencePiece piece = model.Pieces[i];
            if (piece.Type is not (SentencePieceType.Normal or SentencePieceType.UserDefined))
                continue;
            _scores[i] = piece.Type == SentencePieceType.UserDefined ? double.NaN : piece.Score;
            entries.Add((Encoding.UTF8.GetBytes(piece.Text), i));
            if (piece.Type == SentencePieceType.Normal)
                lowest = Math.Min(lowest, piece.Score);
        }

        if (lowest == float.MaxValue)
            throw new MalformedFileException("The SentencePiece model is damaged: it has no pieces.");
        _unknownScore = lowest - UnknownPenalty;
        _trie = ByteTrie.Create(entries, cancellationToken);
    }

    /// <summary>Makes a model that adds up its scores as the library <c>tokenizers</c> does.</summary>
    /// <param name="pieces">The pieces and their numbers.</param>
    /// <param name="scores">The score of each number.</param>
    /// <param name="unknownPiece">The number of what no piece covers.</param>
    internal UnigramModel(ByteTrie pieces, double[] scores, int unknownPiece)
    {
        _trie = pieces;
        _scores = scores;
        _unknownPiece = unknownPiece;
        _unknownScore = scores.Min() - UnknownPenalty;
    }

    /// <summary>Adds the pieces of a normalized text. What no piece covers is one unknown piece for each run.</summary>
    internal override void Encode(ReadOnlySpan<byte> text, List<TokenPiece> pieces, CancellationToken cancellationToken)
    {
        if (text.IsEmpty)
            return;

        // The best way to each place. For SentencePiece the sums are rounded to 32 bits, and rebased when they grow large, exactly
        // as it does: between two ways that are nearly equal the rounding decides which one the model was trained with.
        Step[] best = AllocationHook.Allocate<Step>((long)text.Length + 1);
        best.AsSpan().Fill(new Step(-1, 0, -1));
        int reached = 0;
        int steps = 0;
        for (int start = 0; start < text.Length; )
        {
            if (++steps % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            double before = best[start].Score;
            if (_sumsInSingle && Math.Abs(before) > ScoreRebase)
            {
                for (int i = start; i <= reached; i++)
                    best[i].Score = (float)(best[i].Score - before);
                before = 0;
            }

            int character = SentencePieceNormalizer.CharacterLength(text[start..]);
            bool covered = false;
            int node = ByteTrie.Root;
            for (int end = start; end < text.Length; )
            {
                node = _trie.Next(node, text[end++]);
                if (node < 0)
                    break;
                int piece = _trie.Value(node);
                if (piece < 0)
                    continue;
                int length = end - start;
                double score = _scores[piece];
                Offer(ref best[end], piece, before + (double.IsNaN(score) ? (float)(0.1 * (length - 1)) : score), start);
                reached = Math.Max(reached, end);
                covered |= length == character;
            }

            start += character;
            if (covered)
                continue;
            Offer(ref best[start], _unknownPiece, before + _unknownScore, start - character);
            reached = Math.Max(reached, start);
        }

        int first = pieces.Count;
        for (int end = text.Length; end > 0; end = best[end].Start)
        {
            TokenPiece piece = new(best[end].Piece, end - best[end].Start);
            if (piece.Token == _unknownPiece && pieces.Count > first && pieces[^1].Token == _unknownPiece)
                pieces[^1] = pieces[^1] with { Length = pieces[^1].Length + piece.Length };
            else
                pieces.Add(piece);
        }

        pieces.Reverse(first, pieces.Count - first);
    }

    private void Offer(ref Step best, int piece, double score, int start)
    {
        if (_sumsInSingle)
            score = (float)score;
        if (best.Start < 0 || score > best.Score)
            best = new Step(piece, score, start);
    }

    private record struct Step(int Piece, double Score, int Start);
}
