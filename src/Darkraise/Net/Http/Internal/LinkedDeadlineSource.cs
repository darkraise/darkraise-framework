namespace Darkraise.Net.Http.Internal;

/// <summary>
/// Creates a linked cancellation source whose <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/> runs on
/// a given <see cref="TimeProvider"/>, which <see cref="CancellationTokenSource.CreateLinkedTokenSource(CancellationToken, CancellationToken)"/>
/// cannot take. The system provider gets the BCL's own linked source.
/// </summary>
internal static class LinkedDeadlineSource
{
    public static CancellationTokenSource Create(
        TimeProvider timeProvider,
        CancellationToken first,
        CancellationToken second = default
    ) =>
        timeProvider == TimeProvider.System
            ? CancellationTokenSource.CreateLinkedTokenSource(first, second)
            : new TimedLinkedSource(timeProvider, first, second);

    private sealed class TimedLinkedSource : CancellationTokenSource
    {
        private readonly CancellationTokenRegistration _first;
        private readonly CancellationTokenRegistration _second;

        public TimedLinkedSource(TimeProvider timeProvider, CancellationToken first, CancellationToken second)
            : base(Timeout.InfiniteTimeSpan, timeProvider)
        {
            _first = first.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), this);
            _second = second.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Unregistering first waits out a callback in flight, so it never cancels a disposed source.
                _first.Dispose();
                _second.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
