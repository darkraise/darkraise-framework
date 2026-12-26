namespace Darkraise.Text.Unicode;

/// <summary>Script runs by the Script and Script_Extensions properties (UAX #24, Unicode 16.0).</summary>
public static class ScriptRuns
{
    /// <summary>
    /// Enumerates the runs of a text that share one script, as section 5 of UAX #24 recommends. A character of the
    /// Common or Inherited script, or an unassigned one, joins the run around it, and a run of such characters alone
    /// is Common. A character whose Script_Extensions lists several scripts narrows the run to those it shares with
    /// them, and ends it when it shares none; a run still left with several is given the first in ISO 15924 code
    /// order. A combining mark (General_Category Mn, Mc or Me) never ends a run. A closing bracket takes the script of
    /// the opening one it pairs with (Bidi_Paired_Bracket, up to 63 open brackets deep; an opening bracket past that
    /// depth is not paired), so the brackets around a word of another script belong to the text around them. Offsets
    /// are UTF-16 code-unit indices; a surrogate pair is never split. Empty text has no run. The enumerator allocates
    /// nothing.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Checked every 4,096 code units.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled, here or during the enumeration.</exception>
    public static ScriptRunEnumerator Enumerate(ReadOnlySpan<char> text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new ScriptRunEnumerator(text, cancellationToken);
    }
}
