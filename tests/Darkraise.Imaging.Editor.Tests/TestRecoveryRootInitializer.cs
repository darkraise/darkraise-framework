using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Editor.Tests;

// Runs once at assembly load, before any test builds an engine. Every engine locks a session directory under
// its recovery root, and this suite configures no application name, so without the redirect each test engine
// would leave one under %LOCALAPPDATA%\darkraise-imaging\recovery. Darkraise.Imaging.Tests installs the same
// redirect.
internal static class TestRecoveryRootInitializer
{
    private static string? s_root;

    internal static string RecoveryRootVariable { get; } =
        ApplicationPaths.RecoveryRootVariable(ImagingProcess.DefaultApplicationName);

    [ModuleInitializer]
    internal static void RedirectRecoveryRoot()
    {
        // Before the redirect: the sweep captures the variable as this process inherited it.
        TempHygiene.SweepInBackground(TempHygieneOptions.Default);

        string root = Path.Combine(
            Path.GetTempPath(),
            "darkraise-imaging-test-recovery",
            Guid.NewGuid().ToString("N")
        );
        Environment.SetEnvironmentVariable(RecoveryRootVariable, root);
        s_root = root;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => TryDeleteOwnRoot();
    }

    /// <summary>
    /// Best-effort and silent: a test run must not fail over a scratch directory it could not remove at
    /// exit. Whatever this misses, the next run's sweep collects.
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
