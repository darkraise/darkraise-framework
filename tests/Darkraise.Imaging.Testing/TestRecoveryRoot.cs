namespace Darkraise.Imaging.Testing;

/// <summary>
/// Keeps test engines out of the real recovery root. <see cref="Redirect"/> sweeps stale temp leftovers, then points
/// every engine built without an explicit <c>RecoveryDirectory</c> at a per-process temp directory that is deleted at
/// exit. A test assembly calls it once, from a module initializer, before any test creates an engine.
/// </summary>
public static class TestRecoveryRoot
{
    private static string? s_root;

    public static string Variable { get; } = ApplicationPaths.RecoveryRootVariable(ImagingProcess.DefaultApplicationName);

    public static void Redirect()
    {
        if (s_root is not null)
            return;

        // Before the redirect: the sweep captures the variable as this process inherited it, and that inherited
        // value is the one that can name a store that is not ours to delete. This is the backstop for the paths
        // ProcessExit never reaches, such as a test host killed outright.
        TempHygiene.SweepInBackground(TempHygieneOptions.Default);

        string root = Path.Combine(Path.GetTempPath(), "darkraise-imaging-test-recovery", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(Variable, root);
        s_root = root;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => TryDeleteOwnRoot();
    }

    // Best-effort and silent: a test run must not fail, or print, over a scratch directory it could not remove at
    // exit. Whatever this misses, the next run's sweep collects.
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
