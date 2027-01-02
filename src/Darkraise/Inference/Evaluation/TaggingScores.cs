namespace Darkraise.Inference.Evaluation;

/// <summary>A part of a text with a label, such as a name.</summary>
/// <param name="Start">Its first character in the text.</param>
/// <param name="Length">The number of its characters.</param>
/// <param name="Label">What it is.</param>
public readonly record struct LabelledSpan(int Start, int Length, string Label);

/// <summary>How many spans were found and how many of them are right.</summary>
/// <param name="Precision">The share of the found spans that are right, from 0 to 1; 0 when none was found.</param>
/// <param name="Recall">The share of the expected spans that were found, from 0 to 1; 0 when none is expected.</param>
/// <param name="F">The weighted harmonic mean of the two.</param>
/// <param name="Found">The spans that were found.</param>
/// <param name="Expected">The spans that are expected.</param>
/// <param name="Correct">The spans that are both.</param>
public readonly record struct SpanScore(double Precision, double Recall, double F, int Found, int Expected, int Correct);

/// <summary>Measures labels of words against those that people gave.</summary>
public static class TaggingScores
{
    /// <summary>Precision, recall and F of spans that must agree in place and label. All texts are counted together.</summary>
    /// <param name="found">The spans of each text that a model found.</param>
    /// <param name="expected">The spans of each text that are right, in the same order.</param>
    /// <param name="beta">How many times as much the recall counts as the precision: 1 for F1, 0.5 for corrections.</param>
    /// <returns>The scores.</returns>
    /// <exception cref="ArgumentException">The two are not of the same texts, or the weight is not above zero.</exception>
    public static SpanScore Spans(
        IReadOnlyList<IReadOnlyList<LabelledSpan>> found,
        IReadOnlyList<IReadOnlyList<LabelledSpan>> expected,
        double beta = 1
    )
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(beta);
        if (found.Count != expected.Count)
            throw new ArgumentException("Each text needs its expected spans.", nameof(expected));

        int foundCount = 0,
            expectedCount = 0,
            correct = 0;
        for (int i = 0; i < found.Count; i++)
        {
            foundCount += found[i].Count;
            expectedCount += expected[i].Count;
            // A span that is there twice is right as often as it is expected.
            Dictionary<LabelledSpan, int> left = expected[i].CountBy(span => span).ToDictionary();
            foreach (LabelledSpan span in found[i])
            {
                if (left.GetValueOrDefault(span) == 0)
                    continue;
                left[span]--;
                correct++;
            }
        }

        double precision = foundCount == 0 ? 0 : (double)correct / foundCount,
            recall = expectedCount == 0 ? 0 : (double)correct / expectedCount,
            weight = beta * beta;
        double f = correct == 0 ? 0 : (1 + weight) * precision * recall / ((weight * precision) + recall);
        return new SpanScore(precision, recall, f, foundCount, expectedCount, correct);
    }

    /// <summary>
    /// Joins words with <c>B-</c> and <c>I-</c> labels into spans. A word with <c>I-</c> that no span of its label comes before
    /// begins one, as does a word with a label that has neither.
    /// </summary>
    /// <param name="words">All words of a text in their order, also those with the label <c>O</c>, which are in no span.</param>
    /// <returns>The spans, from the first character of their first word to the last one of their last word.</returns>
    public static IReadOnlyList<LabelledSpan> FromTags(IReadOnlyList<TaggedWord> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        List<LabelledSpan> spans = [];
        bool isOpen = false;
        foreach (TaggedWord word in words)
        {
            bool isInside = word.Label.StartsWith("I-", StringComparison.Ordinal);
            string label = isInside || word.Label.StartsWith("B-", StringComparison.Ordinal) ? word.Label[2..] : word.Label;
            if (isInside && isOpen && spans[^1].Label == label)
                spans[^1] = spans[^1] with { Length = word.Start + word.Length - spans[^1].Start };
            else if (word.Label != "O")
                spans.Add(new LabelledSpan(word.Start, word.Length, label));
            isOpen = word.Label != "O";
        }

        return spans;
    }
}
