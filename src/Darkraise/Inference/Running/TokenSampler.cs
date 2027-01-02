using System.Runtime.InteropServices;
using Darkraise.Inference.Architectures;

namespace Darkraise.Inference.Running;

/// <summary>Draws the tokens of one answer. What is drawn depends on the logits and the seed alone. Not thread-safe.</summary>
/// <param name="settings">How they are drawn.</param>
/// <param name="seed">Null for another answer each time.</param>
internal sealed class TokenSampler(SamplingSettings settings, int? seed)
{
    /// <summary>The last tokens that the penalty for repetition looks at.</summary>
    internal const int PenalizedTokens = 256;

    private readonly Random _random = seed is { } number ? new Random(number) : new Random();
    private readonly List<Candidate> _candidates = [];

    /// <summary>Makes the last tokens of a text less likely, each once.</summary>
    /// <param name="logits">The logits of the next token.</param>
    /// <param name="text">The text, prompt and answer.</param>
    internal void Penalize(Span<float> logits, ReadOnlySpan<int> text)
    {
        float penalty = settings.RepetitionPenalty;
        if (penalty == 1)
            return;
        Span<int> recent = stackalloc int[Math.Min(text.Length, PenalizedTokens)];
        text[^recent.Length..].CopyTo(recent);
        recent.Sort();
        for (int i = 0; i < recent.Length; i++)
        {
            if (i > 0 && recent[i] == recent[i - 1])
                continue;
            ref float logit = ref logits[recent[i]];
            // An extreme penalty would make a number infinite, which means a banned token or a broken model.
            if (float.IsFinite(logit))
                logit = Math.Clamp(logit < 0 ? logit * penalty : logit / penalty, float.MinValue, float.MaxValue);
        }
    }

    /// <summary>Takes the penalty for presence from each token that an answer has.</summary>
    /// <param name="logits">The logits of the next token.</param>
    /// <param name="answer">The tokens of the answer, each once.</param>
    internal void PenalizePresence(Span<float> logits, HashSet<int> answer)
    {
        if (settings.PresencePenalty == 0)
            return;
        foreach (int token in answer)
        {
            ref float logit = ref logits[token];
            if (float.IsFinite(logit))
                logit = Math.Clamp(logit - settings.PresencePenalty, float.MinValue, float.MaxValue);
        }
    }

    /// <summary>
    /// Draws a token: of the logits over the temperature the largest <c>top-k</c>, of these the likeliest that have the share
    /// <c>top-p</c> together, and of these the ones that are at least <c>min-p</c> as likely as the first.
    /// </summary>
    /// <param name="logits">The logits of the next token; negative infinity for one that cannot come.</param>
    /// <returns>The token; -1 when none can come, or when the logits are no numbers.</returns>
    internal int Draw(ReadOnlySpan<float> logits)
    {
        int likeliest = -1;
        float largest = float.NegativeInfinity;
        for (int i = HostKernels.FindAbove(logits, 0, largest); i < logits.Length; i = HostKernels.FindAbove(logits, i, largest))
            (likeliest, largest) = (i, logits[i]);
        if (likeliest < 0 || !float.IsFinite(largest))
            return -1;
        if (settings.Temperature == 0)
            return likeliest;

        double total = Collect(logits, largest);
        if (settings.TopP < 1)
            total = KeepLikeliest(total);
        if (settings.MinP > 0)
        {
            // The likeliest token has the weight 1.
            _candidates.RemoveAll(candidate => candidate.Weight < settings.MinP);
            total = _candidates.Sum(candidate => (double)candidate.Weight);
        }

        double place = _random.NextDouble() * total;
        foreach (Candidate candidate in _candidates)
        {
            place -= candidate.Weight;
            if (place < 0)
                return candidate.Token;
        }

        return likeliest;
    }

    /// <summary>Gathers the tokens that <c>top-k</c> leaves, with a weight relative to the likeliest one.</summary>
    /// <returns>The sum of the weights.</returns>
    private double Collect(ReadOnlySpan<float> logits, float largest)
    {
        _candidates.Clear();
        float bound = settings.TopK == 0 ? float.NegativeInfinity : float.BitDecrement(SmallestOfTopK(logits));
        double total = 0;
        for (int i = HostKernels.FindAbove(logits, 0, bound); i < logits.Length; i = HostKernels.FindAbove(logits, i + 1, bound))
        {
            float weight = MathF.Exp((logits[i] - largest) / settings.Temperature);
            if (weight == 0)
                continue;
            _candidates.Add(new Candidate(weight, i));
            total += weight;
        }

        return total;
    }

    /// <summary>The <c>top-k</c>-th largest logit, which several tokens can have; negative infinity when there are fewer.</summary>
    private float SmallestOfTopK(ReadOnlySpan<float> logits)
    {
        PriorityQueue<int, float> largest = new();
        float bound = float.NegativeInfinity;
        for (int i = HostKernels.FindAbove(logits, 0, bound); i < logits.Length; i = HostKernels.FindAbove(logits, i + 1, bound))
        {
            if (largest.Count < settings.TopK)
                largest.Enqueue(i, logits[i]);
            else
                largest.DequeueEnqueue(i, logits[i]);
            if (largest.Count == settings.TopK)
                largest.TryPeek(out _, out bound);
        }

        return bound;
    }

    /// <summary>Takes away the least likely tokens as long as they have at most the share that <c>top-p</c> leaves over.</summary>
    /// <returns>The sum of the weights that stay.</returns>
    private double KeepLikeliest(double total)
    {
        double over = (1 - (double)settings.TopP) * total,
            taken = 0;
        // All tokens up to this weight are among them for sure, which leaves few to sort.
        double small = over / _candidates.Count;
        _candidates.RemoveAll(candidate =>
        {
            if (candidate.Weight == 1 || candidate.Weight > small)
                return false;
            taken += candidate.Weight;
            return true;
        });
        _candidates.Sort(static (a, b) => a.Weight == b.Weight ? a.Token.CompareTo(b.Token) : b.Weight.CompareTo(a.Weight));
        int kept = _candidates.Count;
        for (; kept > 1 && taken + _candidates[kept - 1].Weight <= over; kept--)
            taken += _candidates[kept - 1].Weight;
        CollectionsMarshal.SetCount(_candidates, kept);
        return total - taken;
    }

    private readonly record struct Candidate(float Weight, int Token);
}
