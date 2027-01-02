using System.Numerics;

namespace Darkraise.Inference.Constraints;

/// <summary>
/// Holds one answer to a constraint, token by token. A token is best drawn without the mask first: only when
/// <see cref="TryAccept"/> refuses it, <see cref="Apply"/> is needed and another one is drawn. Not thread-safe.
/// </summary>
internal sealed class GrammarMatcher(GrammarStates states)
{
    private GrammarState _state = states.Start;

    /// <summary>Whether the answer fits the constraint as it is, so that it may end.</summary>
    internal bool IsComplete => _state.IsComplete;

    /// <summary>Whether the answer is complete and nothing can follow it.</summary>
    internal bool IsFinished => _state.IsComplete && _state.Places.Length == 1;

    /// <summary>Takes the next token of the answer when it is allowed. One that ends the answer is, when the answer is complete.</summary>
    internal bool TryAccept(int token)
    {
        if (states.IsEnd(token))
            return IsComplete;
        if (states.After(_state, token) is not { } next)
            return false;
        _state = next;
        return true;
    }

    /// <summary>Bans each token that is not allowed next, and every column without a token.</summary>
    /// <param name="logits">The logits of the next token.</param>
    /// <param name="cancellationToken">Ends the search for the allowed tokens; the answer and the logits stay as they are.</param>
    /// <returns>False when nothing is left, because the vocabulary cannot write what has to come.</returns>
    internal bool Apply(Span<float> logits, CancellationToken cancellationToken = default)
    {
        ReadOnlySpan<ulong> mask = states.MaskOf(_state, cancellationToken);
        ulong any = 0;
        for (int start = 0; start < logits.Length; start += 64)
        {
            Span<float> block = logits.Slice(start, Math.Min(64, logits.Length - start));
            ulong inside = ulong.MaxValue >> (64 - block.Length);
            ulong allowed = start / 64 < mask.Length ? mask[start / 64] & inside : 0;
            any |= allowed;
            if (allowed == 0)
            {
                block.Fill(float.NegativeInfinity);
                continue;
            }

            for (ulong banned = ~allowed & inside; banned != 0; banned &= banned - 1)
                block[BitOperations.TrailingZeroCount(banned)] = float.NegativeInfinity;
        }

        return any != 0;
    }
}
