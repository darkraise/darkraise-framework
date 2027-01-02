using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>
/// The cosines and then the sines of every pair of columns for each row that <see cref="Rotate"/> turns. The host makes them,
/// because a card's own functions are not exact enough for large angles.
/// </summary>
/// <param name="Positions">The position of each row.</param>
/// <param name="Frequencies">One number for each pair.</param>
/// <param name="Magnitude">What both are multiplied with.</param>
/// <param name="Place">Where they go, among what the host writes for a run.</param>
internal sealed record RotationTable(GraphValue Positions, GraphValue Frequencies, float Magnitude, Place Place)
{
    /// <summary>Writes the rows of a run.</summary>
    /// <param name="positions">The position of each of them.</param>
    /// <param name="target">The start of the table.</param>
    internal void Write(ReadOnlySpan<int> positions, Span<byte> target)
    {
        ReadOnlySpan<float> frequencies = Frequencies.Data.Span;
        int words = (int)Place.Words;
        Span<float> rows = MemoryMarshal.Cast<byte, float>(target);
        for (int row = 0; row < positions.Length; row++)
        {
            Span<float> cosines = rows.Slice(row * words, frequencies.Length),
                sines = rows.Slice(row * words + frequencies.Length, frequencies.Length);
            for (int i = 0; i < frequencies.Length; i++)
            {
                (float sine, float cosine) = MathF.SinCos(positions[row] * frequencies[i]);
                cosines[i] = cosine * Magnitude;
                sines[i] = sine * Magnitude;
            }
        }
    }
}
