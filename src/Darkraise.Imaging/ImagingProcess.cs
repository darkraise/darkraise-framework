namespace Darkraise.Imaging;

/// <summary>
/// The application name this process runs under (editor spec D-ED10). Every engine derives its recovery
/// root, scratch prefix, export-preset path, worker names and verification variables from it, unless
/// <see cref="EngineOptions.ApplicationName"/> names another.
/// </summary>
public static class ImagingProcess
{
    public const string DefaultApplicationName = "darkraise-imaging";

    private static string s_applicationName = DefaultApplicationName;

    public static string ApplicationName => Volatile.Read(ref s_applicationName);

    /// <summary>
    /// Process-wide on purpose: the verification hooks are static, so a host calls this once at start-up,
    /// before anything can mark, sweep or build an engine. Calling it again with the same name does nothing,
    /// so a second assembly's initializer cannot reset hooks a running test has armed.
    /// </summary>
    public static void Configure(string applicationName)
    {
        ApplicationPaths.Validate(applicationName);
        string previous = Interlocked.Exchange(ref s_applicationName, applicationName);
        if (string.Equals(previous, applicationName, StringComparison.Ordinal))
            return;
        Diagnostics.VerificationHooks.UseApplicationName(applicationName);
    }
}
