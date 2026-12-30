using System.Globalization;
using System.Text;

namespace Darkraise.Dlender;

/// <summary>
/// What happens to an error nobody foresaw: it is written to a file, and the program ends with <see cref="ExitCode"/> and
/// without a word. Left alone, it would open a window on Windows that holds the program until somebody closes it.
/// </summary>
internal static class CrashFile
{
    public const int ExitCode = -1;

    /// <summary>The files a folder keeps; the oldest go first.</summary>
    internal const int Kept = 20;

    private const string Ending = ".crash.log";

    public static string UsualFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dlender", "crashes");

    /// <summary>Runs the program, and gives <see cref="ExitCode"/> when it throws.</summary>
    public static int Guard(Func<int> run, string folder)
    {
        try
        {
            return run();
        }
#pragma warning disable CA1031 // Whatever it is, it must not leave the program.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Write(error, folder);
            return ExitCode;
        }
    }

    /// <summary>Writes an error into a file of its own; an unwritable folder is no second error.</summary>
    public static void Write(object error, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string name = string.Create(
                CultureInfo.InvariantCulture,
                $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}-{Guid.NewGuid():N}{Ending}"
            );
            File.WriteAllText(
                Path.Combine(folder, name),
                $"dlender {Answer.Version}\n{error}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            );
            foreach (string old in Directory.GetFiles(folder, "*" + Ending).OrderDescending(StringComparer.Ordinal).Skip(Kept))
                File.Delete(old);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }
}
