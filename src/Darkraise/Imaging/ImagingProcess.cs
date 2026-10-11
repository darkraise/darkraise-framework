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
    private static readonly Lock s_gate = new();

    public static string ApplicationName => Volatile.Read(ref s_applicationName);

    /// <summary>
    /// Process-wide on purpose: the verification hooks are static, so a host calls this once at start-up,
    /// before anything can mark, sweep or build an engine. Calling it again with the same name does nothing,
    /// so a second assembly's initializer cannot reset hooks a running test has armed.
    /// <para>
    /// A name different from the current one makes this call re-read the application's verification
    /// variables (<c>&lt;NAME&gt;_MARKS</c>, <c>_CRASHPOINT</c>, <c>_FAULT</c>) at once, and nothing re-reads
    /// them afterwards: a hook variable set in-process after Configure is ignored. Set them before calling
    /// this, or arm the hooks through <c>VerificationHooks.ResetForTests</c>. Configuring the name already in
    /// effect re-reads nothing, so under the default name the hooks still load on first use.
    /// </para>
    /// </summary>
    public static void Configure(string applicationName)
    {
        ApplicationPaths.Validate(applicationName);
        // One lock for the exchange and the reload: two concurrent calls with different names would
        // otherwise leave the name and the hooks' prefix pointing at different applications. The hooks go
        // first, so a reader that sees the new name finds the hooks already on it.
        lock (s_gate)
        {
            if (string.Equals(s_applicationName, applicationName, StringComparison.Ordinal))
                return;
            Diagnostics.VerificationHooks.UseApplicationName(applicationName);
            Volatile.Write(ref s_applicationName, applicationName);
        }
    }
}
