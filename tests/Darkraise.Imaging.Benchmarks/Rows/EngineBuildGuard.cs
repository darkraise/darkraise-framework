using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Benchmarks.Rows;

// Shared by every engine-hosted gesture row (panzoom.frame, transform.preview, move.drag): none of them
// resolve their own binary the way an app-spawning row can, so each inherits whatever configuration hosted
// it. An unoptimized Darkraise.Imaging costs several times over on the composite path these rows all drive,
// which would be recorded as an NFR miss that does not exist. First written for panzoom.frame; extracted
// here once a second and third row needed the identical guard.
public static class EngineBuildGuard
{
    // Test-only override. CI runs `-c Release` exclusively, so EngineIsOptimized is always true there — a
    // test that skips whenever it's true can never actually exercise RequireOptimizedEngine's throw path in
    // that environment, which means a call to it could be deleted from a row's Measure() without any test
    // going red. ForceOptimized lets a test pin the answer for its own scope regardless of how the host
    // assembly was actually built, so the throw path runs unconditionally everywhere, CI included.
    [ThreadStatic]
    private static bool? s_forcedOptimized;

    /// <summary>
    /// True when the loaded Darkraise.Imaging was JIT-optimizable, unless overridden by <see
    /// cref="ForceOptimized"/>. Release assemblies carry a <see cref="DebuggableAttribute"/> without
    /// <c>DisableOptimizations</c>; Debug ones set it.
    /// </summary>
    public static bool EngineIsOptimized =>
        s_forcedOptimized
        ?? typeof(EngineRuntime).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true;

    public static void RequireOptimizedEngine(string gesture)
    {
        if (!EngineIsOptimized)
            throw new InvalidOperationException(
                $"Darkraise.Imaging is a Debug build; {gesture} frame times run several times long and "
                    + "would be recorded as an NFR miss that does not exist. Build in Release (tools/bench-imaging.sh does)."
            );
    }

    /// <summary>
    /// Pins <see cref="EngineIsOptimized"/> to <paramref name="optimized"/> until the returned scope is
    /// disposed, which restores whatever value was pinned (or the real, assembly-derived answer) before it.
    /// </summary>
    public static IDisposable ForceOptimized(bool optimized)
    {
        bool? previous = s_forcedOptimized;
        s_forcedOptimized = optimized;
        return new ForcedScope(previous);
    }

    private sealed class ForcedScope(bool? previous) : IDisposable
    {
        public void Dispose() => s_forcedOptimized = previous;
    }
}
