namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

/// <summary>
/// Rewrites the double-quoted literals of emitted code into <c>CT("Script.&lt;name&gt;.N")</c>
/// references, building the identifier table that ships beside the compiled script.
///
/// Identifiers are keyed by content and reused from the previous build's table, never renumbered:
/// a translator's work is filed under the identifier, so renumbering on every rebuild would silently
/// reassign every translated string. Allocation is what carries that guarantee: a new identifier
/// starts above the previous table's maximum rather than above the new table's, so one freed by
/// deleted code is never reissued. A consequence is that a text present in the previous table can
/// never hold a different number in the new one, which is why the order the two tables are probed in
/// does not matter. What does matter is that re-encountering a text reuses its existing row instead
/// of appending a second one, or the emitted text file would carry the same identifier twice.
/// </summary>
public sealed class ScriptTextExtractor
{
    private static readonly string[] ExemptTags = ["<br>", "<player>", "<playerfull>", "<clr>", "<clrend>"];

    private readonly IReadOnlyList<ScriptTextEntry> previous;
    private readonly string textPath;
    private readonly List<ScriptTextEntry> table = [];
    private int nextId;

    public ScriptTextExtractor(IReadOnlyList<ScriptTextEntry> previous, string textPath)
    {
        this.previous = previous;
        this.textPath = textPath;

        int max = -1;
        foreach (var entry in previous)
        {
            if (entry.Id > max)
                max = entry.Id;
        }

        nextId = max + 1;
    }

    /// <summary>The table this build produced, in first-encounter order. Entries of
    /// <c>previous</c> that no surviving literal references are absent, which is how deleted text
    /// leaves a gap in the identifier sequence.</summary>
    public IReadOnlyList<ScriptTextEntry> Table => table;

    public string Extract(string code)
    {
        var literals = ScriptStatementScanner.ScanStringLiterals(code);
        var builder = new StringBuilder(code);

        // Last to first: splicing a rewrite in shifts everything after it, so earlier offsets have to
        // be consumed while they are still valid. It also keeps the replacement text — which contains
        // double-quoted literals of its own — out of the scan.
        for (int i = literals.Count - 1; i >= 0; i--)
        {
            var literal = literals[i];
            builder.Remove(literal.Start, literal.Length);
            builder.Insert(literal.Start, Rewrite(literal));
        }

        return builder.ToString();
    }

    private static string Unescape(string text) => text.Replace("~quot~", "\"").Replace("~apostrophe~", "'");

    private static bool IsExempt(string run)
    {
        foreach (var tag in ExemptTags)
        {
            if (run.Equals(tag, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return run.Contains("<color", StringComparison.OrdinalIgnoreCase)
            || run.Contains("</color", StringComparison.OrdinalIgnoreCase);
    }

    private static string HoistRun(string run, List<string> arguments, ref int counter)
    {
        // A run too short to name anything, a display tag the game renders itself, and the two
        // player-name calls all stay in the text: hoisting them would push presentation into the
        // code and out of the translator's reach.
        if (run.Length < 3 || IsExempt(run))
            return run;
        if (run.Equals("<name(player())>", StringComparison.OrdinalIgnoreCase))
            return "<PlayerFull>";
        if (run.Equals("<shortname(player())>", StringComparison.OrdinalIgnoreCase))
            return "<Player>";

        string placeholder = "<" + counter.ToString(CultureInfo.InvariantCulture) + ">";
        counter++;
        arguments.Add("\"" + placeholder + "\"");
        arguments.Add(run.Substring(1, run.Length - 2));
        return placeholder;
    }

    /// <summary>Replaces every embedded <c>&lt;…&gt;</c> run that names an expression with a
    /// positional placeholder, collecting the placeholder/expression pairs as format arguments.</summary>
    private static string Hoist(string inner, List<string> arguments)
    {
        var builder = new StringBuilder();
        int index = 0;
        int counter = 0;

        while (index < inner.Length)
        {
            int open = inner.IndexOf('<', index);
            if (open < 0)
                break;

            int close = inner.IndexOf('>', open + 1);
            if (close < 0)
                break;

            builder.Append(inner, index, open - index);
            builder.Append(HoistRun(inner.Substring(open, close - open + 1), arguments, ref counter));
            index = close + 1;
        }

        return builder.Append(inner, index, inner.Length - index).ToString();
    }

    private string Rewrite(ScriptStringLiteral literal)
    {
        var arguments = new List<string>();
        string body = Hoist(literal.Inner, arguments);

        // Only a double-quoted literal is translatable text. Single quotes mark an identifier the
        // game matches by value — a command name, a dialog name, a ship expression — so extracting
        // one would break the lookup even though its content may match a table entry exactly.
        string head =
            literal.Quote == '"'
                ? "CT(\"" + textPath + IdFor(Unescape(body)).ToString(CultureInfo.InvariantCulture) + "\")"
                : literal.Quote + body + literal.Quote;

        if (arguments.Count == 0)
            return head;

        return "Format(" + head + "," + string.Join(",", arguments) + ")";
    }

    private int IdFor(string text)
    {
        foreach (var entry in previous)
        {
            if (entry.Text == text)
            {
                Record(entry.Id, text);
                return entry.Id;
            }
        }

        foreach (var entry in table)
        {
            if (entry.Text == text)
                return entry.Id;
        }

        int id = nextId++;
        table.Add(new ScriptTextEntry { Id = id, Text = text });
        return id;
    }

    private void Record(int id, string text)
    {
        foreach (var entry in table)
        {
            if (entry.Id == id)
                return;
        }

        table.Add(new ScriptTextEntry { Id = id, Text = text });
    }
}
