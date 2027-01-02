using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout.Text;

/// <summary>
/// The scripts of a paragraph's text. Brackets, digits and signs are set in the script of the letters in front of them, or in that
/// of their opening bracket, which a run that begins with them does not have: fonts give a bracket of Arabic and one of Latin
/// letters different glyphs.
/// </summary>
internal sealed class ParagraphScripts
{
    private readonly List<ScriptRun> _runs = [];
    private readonly Dictionary<UnicodeScript, string> _letters = [];

    internal ParagraphScripts(ReadOnlySpan<char> text)
    {
        foreach (ScriptRun run in ScriptRuns.Enumerate(text))
        {
            _runs.Add(run);
            if (!_letters.ContainsKey(run.Script) && LetterOf(run.Script, text.Slice(run.Start, run.Length)) is { } letter)
                _letters.Add(run.Script, letter);
        }
    }

    /// <summary>Whether a run begins with characters that have no script of their own, and not with spaces alone.</summary>
    internal static bool IsOpen(ReadOnlySpan<char> run)
    {
        foreach (Rune rune in run.EnumerateRunes())
            if (!Rune.IsWhiteSpace(rune))
                return UnicodeProperties.GetScript(rune.Value) == UnicodeScript.Common;
        return false;
    }

    /// <summary>
    /// A letter of the script that the beginning of a run has in the paragraph; null when the run alone gives it that script.
    /// </summary>
    internal string? LetterFor(ReadOnlySpan<char> run, int start)
    {
        (int low, int high) = (0, _runs.Count - 1);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_runs[middle].End <= start)
                low = middle + 1;
            else
                high = middle;
        }
        UnicodeScript script = _runs[low].Script;
        foreach (ScriptRun alone in ScriptRuns.Enumerate(run))
            return alone.Script == script ? null : _letters.GetValueOrDefault(script);
        return null;
    }

    private static string? LetterOf(UnicodeScript script, ReadOnlySpan<char> text)
    {
        foreach (Rune rune in text.EnumerateRunes())
            if (
                script is not (UnicodeScript.Common or UnicodeScript.Inherited)
                && UnicodeProperties.GetScript(rune.Value) == script
            )
                return rune.ToString();
        return null;
    }
}
