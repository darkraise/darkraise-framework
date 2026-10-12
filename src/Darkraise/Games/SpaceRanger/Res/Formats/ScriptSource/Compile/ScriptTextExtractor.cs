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
    private const string FormatOpen = "Format(";

    private static readonly string[] ExemptTags = ["<br>", "<player>", "<playerfull>", "<clr>", "<clrend>"];

    private readonly IReadOnlyList<ScriptTextEntry> previous;
    private readonly string textPath;
    private readonly List<ScriptTextEntry> table = [];
    private readonly bool preserve;
    private readonly IReadOnlySet<int> reserved;
    private int nextId;

    /// <param name="previous">The previous build's table, whose identifiers are reused.</param>
    /// <param name="textPath">The prefix of the identifiers this extractor allocates.</param>
    /// <param name="preserve">Whether to leave the code untouched, so a document whose references were never
    /// inlined round-trips byte for byte.</param>
    /// <param name="reserved">Ids new text must not take: rows another script writes into the same Lang.dat
    /// table. Text <paramref name="previous"/> already holds keeps its id even when it is reserved.</param>
    public ScriptTextExtractor(
        IReadOnlyList<ScriptTextEntry> previous,
        string textPath,
        bool preserve = false,
        IReadOnlySet<int>? reserved = null
    )
    {
        this.previous = previous;
        this.textPath = textPath;
        this.preserve = preserve;
        this.reserved = reserved ?? new HashSet<int>();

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
        // Preserve mode: the document's references were never inlined, so there is nothing to put
        // back and nothing to hoist. Returning the code untouched is what makes the round trip
        // byte-exact by construction instead of by rule.
        if (preserve)
            return code;

        var literals = ScriptStatementScanner.ScanStringLiterals(code);
        var builder = new StringBuilder(code);

        // Last to first: splicing a rewrite in shifts everything after it, so earlier offsets have to
        // be consumed while they are still valid. It also keeps the replacement text — which contains
        // double-quoted literals of its own — out of the scan.
        for (int i = literals.Count - 1; i >= 0; i--)
        {
            var literal = literals[i];
            // Whether this literal is the head of a Format( call in the ORIGINAL code. When it is, the
            // wrapper is already present — ScriptTextInliner preserved one it could not fold — so the
            // literal must map straight back to its row instead of being hoisted into a second wrapper.
            bool formatHead =
                literal.Start >= FormatOpen.Length
                && string.CompareOrdinal(code, literal.Start - FormatOpen.Length, FormatOpen, 0, FormatOpen.Length) == 0;

            builder.Remove(literal.Start, literal.Length);
            builder.Insert(literal.Start, Rewrite(literal, formatHead));
        }

        return builder.ToString();
    }

    private static string Unescape(string text) => text.Replace("~quot~", "\"").Replace("~apostrophe~", "'");

    /// <summary>
    /// A bracketed display tag the extractor leaves in the text rather than hoisting into a row.
    /// <para/>
    /// Matched by NAME — brackets stripped, whitespace trimmed — so a typo'd-but-recognisable tag
    /// such as <c>&lt;br &gt;</c> stays put instead of being hoisted into a table row the shipped
    /// binary never had. Darkraise.RScript's IsFormattingTag reached the same rule independently;
    /// only the trimming is borrowed, not its tag set (it hoists player names, we do not).
    /// </summary>
    public static bool IsDisplayTag(string run) => IsExempt(run);

    private static bool IsExempt(string run)
    {
        if (run.Length >= 2 && run[0] == '<' && run[^1] == '>')
        {
            string name = run[1..^1].Trim();
            foreach (var tag in ExemptTags)
            {
                // ExemptTags carries the bracketed form, so compare against its inner name.
                if (name.Equals(tag[1..^1], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        // Deliberately unchanged, and deliberately Contains rather than a name test: this also
        // exempts MERGED runs such as "<x </color>" that a name comparison would miss.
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

    /// <summary>A literal that is nothing but a positional placeholder is a marker this extractor
    /// wrote itself and <see cref="ScriptTextInliner"/> preserved, not translatable text. Extracting it
    /// would allocate a row for "&lt;0&gt;" and hoist its own run straight back out.</summary>
    private static bool IsPlaceholderLiteral(string inner)
    {
        if (inner.Length < 3 || inner[0] != '<' || inner[^1] != '>')
            return false;

        for (int i = 1; i < inner.Length - 1; i++)
        {
            if (!char.IsAsciiDigit(inner[i]))
                return false;
        }

        return true;
    }

    /// <summary>Whether any <c>&lt;N&gt;</c> run survives in the text, which marks it as a hoisted
    /// template rather than a literal restored whole.</summary>
    private static bool HasPositionalPlaceholder(string inner)
    {
        for (int open = inner.IndexOf('<'); open >= 0; open = inner.IndexOf('<', open + 1))
        {
            int close = inner.IndexOf('>', open + 1);
            if (close < 0)
                return false;

            if (IsPlaceholderLiteral(inner[open..(close + 1)]))
                return true;
        }

        return false;
    }

    /// <summary>Whether the table already holds the text this literal would hoist to. A bare
    /// <c>&lt;N&gt;</c> always hoists to the body <c>&lt;0&gt;</c>, whatever N was, because Hoist
    /// numbers placeholders from zero as it meets them.</summary>
    private bool TableHoldsHoistOf(string inner) => HoldsHoistOf(previous, inner);

    private static bool HoldsHoistOf(IReadOnlyList<ScriptTextEntry> table, string inner)
    {
        string body = Hoist(inner, []);
        foreach (var entry in table)
        {
            if (entry.Text == body)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The row a double-quoted literal with this <paramref name="inner"/> text compiles to under
    /// <paramref name="table"/>, by the rules <see cref="Extract"/> applies, or null when it gets no row
    /// of that table: a bare marker the table does not hold, or text no row holds yet.
    /// <paramref name="formatHead"/> is whether the literal opens a <c>Format(</c> call in the code.
    /// </summary>
    public static int? RowIdOf(IReadOnlyList<ScriptTextEntry> table, string inner, bool formatHead = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(inner);

        string whole = Unescape(inner);
        int matched = -1;
        foreach (var entry in table)
        {
            if (entry.Text == whole)
            {
                matched = entry.Id;
                break;
            }
        }

        if (IsPlaceholderLiteral(inner) && !HoldsHoistOf(table, inner))
            return null;

        if (matched >= 0 && (formatHead || !HasPositionalPlaceholder(inner)))
            return matched;

        string body = Unescape(Hoist(inner, []));
        foreach (var entry in table)
        {
            if (entry.Text == body)
                return entry.Id;
        }

        return null;
    }

    private string Rewrite(ScriptStringLiteral literal, bool formatHead)
    {
        // What the table already holds for this exact text, if anything. Both rules below turn on it,
        // and mod_invaders proves why: its row 2 IS the text "<0>", used to synthesise a placeholder
        // string at runtime, so no shape test alone can tell a marker from translatable text.
        int matched = -1;
        if (literal.Quote == '"')
        {
            string whole = Unescape(literal.Inner);
            foreach (var entry in previous)
            {
                if (entry.Text == whole)
                {
                    matched = entry.Id;
                    break;
                }
            }
        }

        // A bare <N> is a marker this extractor wrote and ScriptTextInliner preserved around a wrapper
        // it could not fold — UNLESS the table really holds the row hoisting it would land on.
        //
        // Both readings occur. In PC_part0 the "<0>" beside a preserved wrapper is a marker, and
        // hoisting it would allocate a junk row for "<0>". In mod_invaders row 2 IS the text "<0>", so
        // Format(CT(2),"<0>",1) folds to the literal "<1>" — a different index, but hoisting it yields
        // body "<0>" and argument 1, which is exactly the call it came from. The row's existence is
        // what separates the two, so the probe hoists first and asks whether the table knows the body.
        if (literal.Quote == '"' && IsPlaceholderLiteral(literal.Inner) && !TableHoldsHoistOf(literal.Inner))
            return "\"" + literal.Inner + "\"";

        // A literal matching a row verbatim is one the inliner restored, and re-hoisting it would
        // mutate the text out of its own row, renumber it, and swallow the Format arguments the
        // original call carried.
        //
        // Not when a positional placeholder survives in it, though. Substitute puts a hoisted
        // expression back INSIDE its angle brackets, so a row reading "a <0> b" whose expression is the
        // literal 0 restores to "a <0> b" unchanged — indistinguishable from the row itself. That is a
        // hoisted template, and it has to go through Hoist to get its Format wrapper back.
        // A Format head keeps its row even with a placeholder still in it: PC_final row 149 carries a
        // stray <1> the call never fills, and hoisting that would invent a row and nest a second
        // wrapper around one the code already has.
        if (matched >= 0 && (formatHead || !HasPositionalPlaceholder(literal.Inner)))
        {
            Record(matched, Unescape(literal.Inner));
            return "CT(\"" + textPath + matched.ToString(CultureInfo.InvariantCulture) + "\")";
        }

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

        while (reserved.Contains(nextId))
            nextId++;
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
