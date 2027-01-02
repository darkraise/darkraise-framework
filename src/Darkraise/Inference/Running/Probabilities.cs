namespace Darkraise.Inference.Running;

/// <summary>Turns logits into probabilities.</summary>
internal static class Probabilities
{
    /// <summary>The probabilities of a row of logits. Logits that are no numbers give probabilities that are none.</summary>
    internal static void Softmax(ReadOnlySpan<float> logits, Span<float> probabilities)
    {
        float largest = float.NegativeInfinity;
        foreach (float logit in logits)
            largest = MathF.Max(largest, logit);
        double sum = 0;
        for (int i = 0; i < logits.Length; i++)
            sum += probabilities[i] = MathF.Exp(logits[i] - largest);
        for (int i = 0; i < logits.Length; i++)
            probabilities[i] = (float)(probabilities[i] / sum);
    }

    /// <summary>The place of the largest number, the first of several equal ones.</summary>
    internal static int IndexOfLargest(ReadOnlySpan<float> numbers)
    {
        int largest = 0;
        for (int i = 1; i < numbers.Length; i++)
        {
            if (numbers[i] > numbers[largest])
                largest = i;
        }

        return largest;
    }
}
