using Xunit;

// Fixes collection parallelism at 16 threads. Verified empirically (task 22g) that xUnit v3's
// CollectionBehaviorAttribute IS honored by the Microsoft.Testing.Platform runner this project uses.
//
// ⚠ THE NAME AND THE ORIGINAL RATIONALE ARE BOTH WRONG, kept here because the value is load-bearing history
// rather than a considered choice. This was introduced as "half this CI class's logical processors
// (32 -> 16)" to relieve the three deadline-based flakes. Neither half of that holds:
//
//   1. It is not a cap on the machines actually in use. xUnit's default IS Environment.ProcessorCount, and
//      this dev box has SIX logical processors (the headless VM has eight). On both, the attribute RAISES
//      parallelism — 6 -> 16 here — rather than halving anything.
//   2. It is not what fixed those flakes. Measured 2026-08-10 by differential: 3 failure events / 4 runs at
//      the default versus 2 / 4 at `--max-threads 3`. No signal. The flakes were charged-deadline and
//      ordering defects in the tests themselves and are now fixed at their source (HangGuard, the stress
//      budget starting with the work, and the preemption test's FIFO-vs-lane discriminator).
//
// The value is left at 16 because the suite is green and stable there — six consecutive full runs at
// 1303/1303 after those fixes. Whether 16 is the right number for a 6-core box is an open question about
// suite wall-clock, not about correctness, and changing it is not this comment's business to pre-empt.
//
// ⚠ THAT LAST CLAUSE WAS TESTED ON 2026-08-27, at 1444 tests, and it holds — but only because the flake it
// was tested against was fixed at ITS source. Recorded here so the next person meets the measurement
// rather than repeating it.
//
//   RenderDirectorTests.RequestFullFrame_ProducesAFrame_WithoutADocumentChange failed 2 full-suite runs
//   out of 3 at this value, always on its SETUP wait, and passed 7/7 in isolation. It was not a
//   RenderDirector bug: its WaitFor deadline was 30 s of WALL CLOCK, and CompositeSamplerParallelTests
//   (added 2026-08-18) now runs 120 rounds of deliberately parallel compositing and holds every core for
//   8+ minutes of every full run, so a render worker can wait tens of seconds merely to be scheduled.
//
// Lowering the cap was measured and rejected on the same evidence that rejected it the first time.
// --max-threads 6 ran the suite in 10 m 05 s against 7 m 46 s here, so THIS VALUE IS FASTER, and the
// third 16-thread run passed — the failure is load-dependent and probabilistic, not a threshold this
// number crosses. The fix went where the earlier flake family's did: into the test, whose deadline is a
// hang guard rather than a latency budget and is now 120 s.
//
// The standing lesson is about the deadline, not the number: any test in this suite that time-boxes an
// asynchronous wait is measuring the scheduler as much as the code, and should be written so its
// deadline can only catch a genuine hang.
[assembly: CollectionBehavior(MaxParallelThreads = 16)]
