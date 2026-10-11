namespace Darkraise.Imaging;

/// <summary>
/// Every string the engine writes or reads that names an application, derived from one application name
/// (editor spec D-ED6). Pure: a host can ask what its paths are without configuring anything.
/// </summary>
public static class ApplicationPaths
{
    /// <summary>
    /// A name becomes a path segment and part of environment-variable names, so it holds only ASCII
    /// letters, digits and hyphens.
    /// </summary>
    public static void Validate(string applicationName)
    {
        ArgumentException.ThrowIfNullOrEmpty(applicationName);
        foreach (char c in applicationName)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                throw new ArgumentException(
                    $"An application name holds only ASCII letters, digits and hyphens: '{applicationName}'.",
                    nameof(applicationName)
                );
        }
    }

    public static string EnvironmentPrefix(string applicationName)
    {
        Validate(applicationName);
        return applicationName.ToUpperInvariant().Replace('-', '_');
    }

    public static string RecoveryRootVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_RECOVERY_ROOT";

    public static string MarksVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_MARKS";

    public static string CrashPointVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_CRASHPOINT";

    public static string FaultVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_FAULT";

    public static string DefaultRecoveryRoot(string applicationName)
    {
        Validate(applicationName);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            applicationName,
            "recovery"
        );
    }

    public static string ScratchFilePrefix(string applicationName)
    {
        Validate(applicationName);
        return applicationName + "-scratch-";
    }

    public static string ExportPresetPath(string applicationName)
    {
        Validate(applicationName);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            applicationName,
            "export-presets.json"
        );
    }

    public static string WorkerThreadName(string applicationName, int index)
    {
        Validate(applicationName);
        return $"{applicationName}-worker-{index}";
    }
}
