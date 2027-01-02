using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Logging;

/// <summary>
/// Writes an error that nobody caught to a file and ends the process without a window. Without it Windows may show a box that calls the crash
/// a stack overrun and holds the process until somebody closes it.
/// </summary>
/// <remarks>
/// A stack overflow, <see cref="Environment.FailFast(string)"/> and a fault in native code reach no managed handler, so they are neither written
/// nor kept quiet.
/// </remarks>
public static class CrashLog
{
    /// <summary>The exit code on Windows of a process that was ended by an error nobody caught; elsewhere it is that of a killed one.</summary>
    public const int ExitCode = -1;

    /// <summary>How many files a folder keeps; the oldest go first.</summary>
    internal const int Kept = 20;

    private const string Ending = ".crash.log";

    private static readonly Lock Gate = new();
    private static string? s_folder;
    private static Action s_end = Kill;
    private static bool s_installed;
    private static object? s_written;
    private static string? s_path;

    /// <summary><c>crashes</c> in a folder with the program's name, under the user's local application data.</summary>
    public static string DefaultFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.GetFileNameWithoutExtension(ProgramName),
            "crashes"
        );

    // Not AppDomain.FriendlyName: it loses what follows a dot in the name of a NativeAOT program.
    private static string ProgramName => Path.GetFileName(Environment.ProcessPath) is { Length: > 0 } name ? name : "program";

    /// <summary>
    /// From now on an error that no code catches, on any thread, is written into <paramref name="folder"/> and ends the process with
    /// <see cref="ExitCode"/>: no window, nothing on the console, and no <see cref="AppDomain.ProcessExit"/>. Nothing is made on the disk
    /// before that. A later call changes the folder and the end. While a debugger is attached the error is written, and the debugger gets it.
    /// </summary>
    /// <param name="folder">Where the files go; <see cref="DefaultFolder"/> when null.</param>
    /// <param name="end">Ends the process in another way, such as with a code of the program's own.</param>
    public static void Install(string? folder = null, Action? end = null)
    {
        string full = Path.GetFullPath(folder ?? DefaultFolder);
        lock (Gate)
        {
            (s_folder, s_end) = (full, end ?? Kill);
            if (s_installed)
                return;
            s_installed = true;
        }
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
    }

    /// <summary>
    /// Writes <paramref name="exception"/> as a crash and lets the program go on: for an error that will end the program after some clearing up,
    /// which could fail too and hide it. The same error is written once. Does nothing before <see cref="Install"/>, and never throws.
    /// </summary>
    /// <returns>The path of the file, or null when none was written.</returns>
    public static string? Write(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return WriteOnce(exception);
    }

    private static void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        WriteOnce(e.ExceptionObject);
        if (!Debugger.IsAttached)
            s_end();
    }

    private static string? WriteOnce(object error)
    {
        lock (Gate)
        {
            if (s_folder is null)
                return null;
            if (ReferenceEquals(s_written, error))
                return s_path;
            s_written = error;
            return s_path = WriteTo(s_folder, error, DateTimeOffset.Now);
        }
    }

    /// <summary>Writes one file and deletes the oldest beyond <see cref="Kept"/>; null when the folder cannot be written.</summary>
    internal static string? WriteTo(string folder, object error, DateTimeOffset now)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string start = string.Create(
                CultureInfo.InvariantCulture,
                $"{now:yyyyMMdd-HHmmss-fff}-{Path.GetFileNameWithoutExtension(ProgramName)}-{Environment.ProcessId}"
            );
            string path = Path.Combine(folder, start + Ending);
            File.WriteAllText(path, Describe(error, now), new UTF8Encoding(false));
            DeleteOldest(folder);
            return path;
        }
        // The process is ending: whatever stands in the way of the file must not replace the error itself.
        catch (Exception)
        {
            return null;
        }
    }

    private static string Describe(object error, DateTimeOffset now)
    {
        // The arguments are left out on purpose: they may hold a key.
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Time:     {now:yyyy-MM-dd HH:mm:ss.fff zzz}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Program:  {Environment.ProcessPath}");
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"Version:  {Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}"
        );
        text.AppendLine(CultureInfo.InvariantCulture, $"Process:  {Environment.ProcessId}");
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"Thread:   {Environment.CurrentManagedThreadId} {Thread.CurrentThread.Name}"
        );
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"System:   {RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}"
        );
        text.AppendLine();
        text.AppendLine(error.ToString());
        return text.ToString();
    }

    private static void DeleteOldest(string folder)
    {
        // The names begin with the time, so their order is the order of the crashes.
        foreach (string old in Directory.GetFiles(folder, "*" + Ending).OrderDescending(StringComparer.Ordinal).Skip(Kept))
            File.Delete(old);
    }

    // Not Environment.Exit: it runs handlers that may wait for the thread that has just failed.
    private static void Kill()
    {
        using var process = Process.GetCurrentProcess();
        process.Kill();
        // macOS may end the process only after the call has returned, and the runtime would print the error meanwhile.
        if (!OperatingSystem.IsWindows())
            Thread.Sleep(Timeout.Infinite);
    }
}
