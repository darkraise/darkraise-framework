namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Script output utilities. Writes to <see cref="Console.Out"/> by default,
/// with support for redirecting output to a custom <see cref="TextWriter"/>.
/// </summary>
public static class Print
{
    static TextWriter? _customWriter;

    static TextWriter Output => _customWriter ?? Console.Out;

    /// <summary>Writes a value to the output, followed by a newline.</summary>
    public static void It(object? value) => Output.WriteLine(value);

    /// <summary>Writes a formatted string to the output, followed by a newline.</summary>
    public static void It(string format, params object[] args) => Output.WriteLine(format, args);

    /// <summary>Writes a warning message prefixed with "WARNING: ".</summary>
    public static void Warning(string message) => Output.WriteLine($"WARNING: {message}");

    /// <summary>Writes an error message prefixed with "ERROR: " to the error output.</summary>
    public static void Error(string message)
    {
        var errorWriter = _customWriter ?? Console.Error;
        errorWriter.WriteLine($"ERROR: {message}");
    }

    /// <summary>Clears the console if the process is attached to one.</summary>
    public static void Clear()
    {
        if (IsConsoleProcess)
        {
            try
            {
                Console.Clear();
            }
            catch (IOException) { }
        }
    }

    /// <summary>Redirects output to a custom writer.</summary>
    public static void SetOutput(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _customWriter = writer;
    }

    /// <summary>Resets output back to <see cref="Console.Out"/>.</summary>
    public static void ResetOutput() => _customWriter = null;

    /// <summary>Returns true if the standard output handle refers to a console.</summary>
    public static bool IsConsoleProcess
    {
        get
        {
            try
            {
                return !Console.IsOutputRedirected;
            }
            catch
            {
                return false;
            }
        }
    }
}
