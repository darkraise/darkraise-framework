namespace Darkraise.Inference.Running;

/// <summary>The markers that a translation still has to write, as columns of the logits.</summary>
/// <param name="Values">Those that may come in any order.</param>
/// <param name="Tags">Those that come in this order.</param>
/// <param name="NextTag">The place of the next one in <paramref name="Tags"/>.</param>
internal sealed record OpenMarkers(int[] Values, int[] Tags, int NextTag)
{
    internal static OpenMarkers None { get; } = new([], [], 0);

    internal bool IsEmpty => Values.Length == 0 && NextTag == Tags.Length;

    /// <summary>What is left when a token has been written.</summary>
    internal OpenMarkers After(int column)
    {
        if (NextTag < Tags.Length && Tags[NextTag] == column)
            return this with { NextTag = NextTag + 1 };
        int at = Array.IndexOf(Values, column);
        return at < 0 ? this : this with { Values = [.. Values.AsSpan(0, at), .. Values.AsSpan(at + 1)] };
    }
}

/// <summary>
/// Changes the logits of a translation so that it writes each of its markers once: a marker can only be written while it is
/// open, those with an order only in it, and the translation cannot end before. Where it would end, only open markers are left.
/// </summary>
/// <param name="markers">The columns of all markers of the model.</param>
/// <param name="end">The column of the end token.</param>
internal sealed class MarkerConstraint(int[] markers, int end)
{
    private const float Banned = float.NegativeInfinity;

    internal void Apply(ref LogitRow row, OpenMarkers open)
    {
        Span<float> logits = row.Logits;
        int count = open.Values.Length + 1;
        Span<float> kept = count <= 256 ? stackalloc float[count] : new float[count];
        ReadAllowed(logits, open, kept);
        foreach (int marker in markers)
            logits[marker] = Banned;
        if (open.IsEmpty)
            return;

        float endLogit = logits[end];
        logits[end] = Banned;
        WriteAllowed(logits, open, kept);
        if (HostKernels.FindAbove(logits, 0, endLogit) < logits.Length)
            return;
        logits.Fill(Banned);
        row.Rest = Banned;
        WriteAllowed(logits, open, kept);
    }

    private static void ReadAllowed(ReadOnlySpan<float> logits, OpenMarkers open, Span<float> kept)
    {
        for (int i = 0; i < open.Values.Length; i++)
            kept[i] = logits[open.Values[i]];
        if (open.NextTag < open.Tags.Length)
            kept[^1] = logits[open.Tags[open.NextTag]];
    }

    private static void WriteAllowed(Span<float> logits, OpenMarkers open, ReadOnlySpan<float> kept)
    {
        for (int i = 0; i < open.Values.Length; i++)
            logits[open.Values[i]] = kept[i];
        if (open.NextTag < open.Tags.Length)
            logits[open.Tags[open.NextTag]] = kept[^1];
    }
}
