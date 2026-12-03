using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Detects a second operation started on a context while one is in progress (spec §3.8). A context is not thread-safe:
/// the detector reports misuse instead of letting two flows corrupt its state, and never disturbs the holder.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ConcurrencyDetector
{
    private string? current;

    /// <summary>Whether an operation holds the detector.</summary>
    public bool IsHeld => Volatile.Read(ref current) is not null;

    /// <summary>Enters <paramref name="operation"/>; disposing the scope leaves it.</summary>
    /// <exception cref="InvalidOperationException">Another operation holds the detector.</exception>
    /// <param name="operation">The operation's name, given to an operation started meanwhile.</param>
    /// <param name="afterLeave">Runs after the scope leaves the detector, or null.</param>
    public Scope Enter(string operation, Action? afterLeave = null)
    {
        if (Interlocked.CompareExchange(ref current, operation, null) is { } inProgress)
        {
            throw new InvalidOperationException(
                $"A second operation was started on this context while '{inProgress}' was still in progress. A DbContext "
                    + "serves one operation at a time; use one context per concurrent flow."
            );
        }
        return new Scope(this, afterLeave);
    }

    private void Leave() => Interlocked.Exchange(ref current, null);

    /// <summary>An entered operation; disposing it leaves the detector.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly ConcurrencyDetector? detector;
        private readonly Action? afterLeave;

        internal Scope(ConcurrencyDetector detector, Action? afterLeave)
        {
            this.detector = detector;
            this.afterLeave = afterLeave;
        }

        public void Dispose()
        {
            detector?.Leave();
            afterLeave?.Invoke();
        }
    }
}
