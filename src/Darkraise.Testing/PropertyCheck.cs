using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

/// <summary>Deterministic generated examples that can be replayed with the same seed.</summary>
public static class PropertyCheck
{
    private const int ShrinkLimit = 100;

    /// <summary>Generates and checks examples until one fails. A shrinker can supply successively simpler examples.</summary>
    /// <remarks>Rerun with the same seed and generator to reproduce a failure. Shrinking tries at most 100 candidates.</remarks>
    public static void Check<T>(
        Func<Random, T> generate,
        Action<T> check,
        int seed = 0,
        int iterations = 100,
        Func<T, IEnumerable<T>>? shrink = null
    )
    {
        ArgumentNullException.ThrowIfNull(generate);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        Random random = new(seed);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        for (int i = 0; i < iterations; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            T value;
            try
            {
                value = generate(random);
            }
            catch (Exception generation) when (generation is not (SkipException or OperationCanceledException))
            {
                throw new AssertionFailedException($"Generator failed at iteration {i + 1}, seed {seed}\n{generation}");
            }
            if (Failure(value) is not { } error)
                continue;

            string? shrinkFailure = null;
            try
            {
                Minimize(ref value, ref error);
            }
            catch (Exception details) when (details is not OperationCanceledException)
            {
                shrinkFailure = $"\nShrinking failed: {details}";
            }
            string input;
            try
            {
                input = ValueFormatter.Format(value);
            }
            catch (Exception details) when (details is not OperationCanceledException)
            {
                input = $"could not format example ({details})";
            }
            throw new AssertionFailedException(
                $"Property failed at iteration {i + 1}, seed {seed}, input {input}\n{error}{shrinkFailure}"
            );
        }

        void Minimize(ref T value, ref Exception error)
        {
            int remaining = ShrinkLimit;
            while (shrink is not null && remaining > 0)
            {
                bool improved = false;
                foreach (T candidate in shrink(value))
                {
                    cancellation.ThrowIfCancellationRequested();
                    remaining--;
                    if (Failure(candidate, shrinking: true) is { } smaller && smaller.GetType() == error.GetType())
                    {
                        error = smaller;
                        value = candidate;
                        improved = true;
                        break;
                    }
                    if (remaining == 0)
                        break;
                }
                if (!improved)
                    break;
            }
        }

        Exception? Failure(T value, bool shrinking = false)
        {
            try
            {
                check(value);
                return null;
            }
            // A skipped candidate cannot replace a known failure.
            catch (Exception e) when (e is not OperationCanceledException && (shrinking || e is not SkipException))
            {
                return e;
            }
        }
    }
}
