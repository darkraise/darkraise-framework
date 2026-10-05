using System.Runtime.CompilerServices;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests;

// Runs once at assembly load (a CLR guarantee, independent of the test runner/host), before any test
// creates an engine. Redirects RecoveryManager.ResolveBaseDirectory's default fallback away from the
// real %LOCALAPPDATA%\darkfoto\recovery so every test engine built WITHOUT an explicit RecoveryDirectory
// (e.g. most of AtomicSaveTests) lands in a per-process temp dir instead of contending with other test
// runs — and with a real user profile — on the shared recovery root's startup sweep. Tests that pass an
// explicit RecoveryDirectory (the crash/recovery suites) are unaffected: that branch still wins.
internal static class TestRecoveryRootInitializer
{
    private static string? s_root;

    [ModuleInitializer]
    internal static void RedirectRecoveryRoot()
    {
        // Before the redirect below overwrites DARKFOTO_RECOVERY_ROOT: the sweep captures the variable as
        // this process inherited it, and that inherited value is the one that can name a store that is
        // not ours to delete. This is the backstop for the paths ProcessExit never reaches — a test host
        // killed outright leaves its root behind.
        TempHygiene.SweepInBackground();

        string root = Path.Combine(
            Path.GetTempPath(),
            "darkfoto-test-recovery",
            Guid.NewGuid().ToString("N")
        );
        Environment.SetEnvironmentVariable("DARKFOTO_RECOVERY_ROOT", root);

        // Unconditional, so this process is the only one that ever sets or deletes `root`: nothing else
        // runs this initializer, and the one child Engine.Tests spawns (CrashInjectionRunner's `dfverify
        // crashhost`, a different assembly) is handed an explicit recovery directory and never reads the
        // variable. No ownership flag is needed here, unlike GuiVerify's RecoveryRootInitializer, whose
        // redirect is guarded and can inherit.
        s_root = root;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => TryDeleteOwnRoot();
    }

    /// <summary>
    /// Best-effort, and silent by design: a test run must not fail — or print — over a scratch directory
    /// it could not remove at exit. Whatever this misses, the next run's sweep collects.
    /// </summary>
    private static void TryDeleteOwnRoot()
    {
        if (s_root is not { Length: > 0 } root)
            return;
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
