namespace Darkraise.Imaging.Tests;

// A bound that separates "wedged" from "merely slow". It is NOT a timing assertion: no test here claims work
// finishes within it, only that work finishes at all.
//
// The suite runs under xUnit's default parallelism, one collection per core, so on a 6-core box a 5-second deadline
// was measuring scheduler luck rather than engine behaviour. All three members of the ledgered flake family —
// ThrowingUpdateHandler_DoesNotWedgeSession, Schedule_PinsRevisionForRenderLifetime_SurvivesConcurrentPublish
// and InteractiveJob_PreemptsSlicedBackgroundJob — failed intermittently just past their own 5-second marks
// under full-suite load while passing in isolation, several of them with WorkerThreads = 1.
//
// A genuine wedge never completes, so a generous bound catches it just as reliably; only the false failures
// go away. Where a real deadline IS the thing under test, use an explicit local value and say why.
internal static class HangGuard
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
}
