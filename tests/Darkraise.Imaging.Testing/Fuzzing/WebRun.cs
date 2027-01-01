using System.Text;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>What the targets of web pages share.</summary>
internal static class WebRun
{
    /// <summary>Fails the run when something that the code promises does not hold.</summary>
    public static void Promise(bool holds, string broken)
    {
        if (!holds)
            throw new InvalidOperationException(broken);
    }

    /// <summary>Gets the lines of a text in UTF-8, without their line feeds.</summary>
    public static string[] Lines(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes).Split('\n');
}
