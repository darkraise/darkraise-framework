using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>What the corrections share: rows on several threads, and the way back to a 16-bit sample.</summary>
internal static class CorrectionRows
{
    /// <summary>
    /// Calls <paramref name="body"/> once for each number below <paramref name="count"/>, in any order and on up to the
    /// context's workers, checking the token before each.
    /// </summary>
    public static void Run(int count, RawDecodeContext context, Action<int> body)
    {
        CancellationToken cancellationToken = context.CancellationToken;
        if (context.Workers == 1 || count < 2)
        {
            for (int i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                body(i);
            }

            return;
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = context.Workers, CancellationToken = cancellationToken };
        CancellableParallel.For(
            0,
            count,
            options,
            i =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                body(i);
            }
        );
    }

    /// <summary>The nearest sample, clipped at both ends; what is not a number becomes 0.</summary>
    public static ushort Clip(double value) => (ushort)Math.Clamp((int)(value + 0.5), 0, ushort.MaxValue);
}
