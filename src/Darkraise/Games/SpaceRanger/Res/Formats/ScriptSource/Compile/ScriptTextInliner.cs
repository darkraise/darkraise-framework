namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// The exact inverse of <see cref="ScriptTextExtractor"/>: rewrites every
/// <c>CT("Script.&lt;name&gt;.N")</c> reference in compiled code back into the double-quoted literal it
/// replaced, so a derived source re-extracts to the identifiers, the table and the bytes it came from.
/// <para/>
/// Leaving the references in place is not an option. The extractor has no special case for a literal
/// that is already a <c>CT</c> argument — pinned by the oracle, since Mod_ShuDomiks ships a paired
/// binary built from a source containing a genuine double-quoted <c>CT()</c> — so a recompile would
/// extract the identifier string itself.
/// </summary>
public sealed class ScriptTextInliner
{
    private const string Marker = "CT(\"";
    private const string FormatOpen = "Format(";

    private readonly Dictionary<int, string> rows = [];
    private readonly string textPath;
    private readonly List<string> diagnostics = [];
    private readonly HashSet<int> referenced = [];
    private readonly bool preserve;

    /// <param name="table">The localisation rows, as read from the mod's own table.</param>
    /// <param name="textPath">The prefix the compiler built as <c>"Script." + name + "."</c>. A
    /// reference carrying any other prefix belongs to another script and is left alone.</param>
    /// <param name="preserve">Whether to leave every reference as the binary carries it, making inlining the identity.</param>
    public ScriptTextInliner(IReadOnlyList<ScriptTextEntry> table, string textPath, bool preserve = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrEmpty(textPath);

        this.textPath = textPath;
        this.preserve = preserve;

        // First row wins, matching ScriptTextExtractor.IdFor's first-match lookup over `previous`.
        foreach (var entry in table)
            rows.TryAdd(entry.Id, entry.Text);
    }

    /// <summary>Every reason a reference could not be inlined. A non-empty list means the derived
    /// document cannot reproduce its original bytes, which is what makes it lossy.</summary>
    public IReadOnlyList<string> Diagnostics => diagnostics;

    /// <summary>The identifiers the code actually used, accumulated across every <see cref="Inline"/>
    /// call.</summary>
    public IReadOnlySet<int> Referenced => referenced;

    public string Inline(string code)
    {
        ArgumentNullException.ThrowIfNull(code);

        // Preserve mode: every reference stays exactly as the binary carries it, so this is the
        // identity function. Unhoist must not run either — it and ScriptTextExtractor.Hoist are a
        // matched pair, and a shipped binary already holds the post-hoist form.
        return preserve ? code : Unhoist(References(code));
    }

    /// <summary>
    /// Folds a hoisted SINGLE-quoted literal back together.
    /// <para/>
    /// <see cref="ScriptTextExtractor"/> is not idempotent, and this is where that bites. A single
    /// quote is never extracted, so <c>Rewrite</c> keeps the literal and only hoists its embedded
    /// expressions: <c>'a &lt;expr&gt; b'</c> becomes <c>Format('a &lt;0&gt; b',"&lt;0&gt;",expr)</c>,
    /// and the <c>"&lt;0&gt;"</c> placeholder survives into the binary as a real double-quoted literal.
    /// Leaving it in the derived source means the next compile extracts THAT, hoists its
    /// <c>&lt;0&gt;</c> run in turn, and wraps the whole call in a second <c>Format</c> —
    /// <c>Format(Format('a &lt;0&gt; b',"&lt;0&gt;",0),…)</c>. Measured on Mod_EvoAmmoBox.scr: the
    /// recompile grew from 16,884 to 17,454 bytes.
    /// <para/>
    /// Only folded when every placeholder the arguments name actually appears in the head. A
    /// hand-written <c>Format</c> whose first argument happens to be single-quoted carries no
    /// placeholder, and folding it would drop a wrapper the author wrote.
    /// </summary>
    private static string Unhoist(string code)
    {
        const string Open = "Format('";
        var builder = new StringBuilder();
        int index = 0;

        while (true)
        {
            int start = code.IndexOf(Open, index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(code, index, code.Length - index);
                return builder.ToString();
            }

            int quoteStart = start + Open.Length - 1; // the opening quote itself
            int quoteEnd = code.IndexOf('\'', quoteStart + 1);
            var arguments = new List<string>();
            int end = quoteEnd < 0 ? -1 : ReadFormatArguments(code, quoteEnd + 1, arguments);

            if (end < 0 || arguments.Count == 0 || !Placeholders(code[(quoteStart + 1)..quoteEnd], arguments))
            {
                int skipTo = start + Open.Length;
                builder.Append(code, index, skipTo - index);
                index = skipTo;
                continue;
            }

            string body = Substitute(code[(quoteStart + 1)..quoteEnd], arguments);

            builder.Append(code, index, start - index);
            builder.Append('\'').Append(body).Append('\'');
            index = end;
        }
    }

    /// <summary>
    /// Puts each hoisted expression back where its placeholder stands, in ONE left-to-right pass.
    /// <para/>
    /// Sequential <c>String.Replace</c> calls are wrong here and the corpus proves it: in
    /// Mod_ExpAcryn.scr one argument is the literal <c>1</c>, so replacing <c>&lt;0&gt;</c> with
    /// <c>&lt;1&gt;</c> writes a placeholder the next replacement then clobbers. A single pass never
    /// revisits what it has already written.
    /// </summary>
    private static string Substitute(string text, IReadOnlyList<string> arguments)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i + 1 < arguments.Count; i += 2)
            map[arguments[i]] = arguments[i + 1];

        var builder = new StringBuilder();
        int index = 0;

        while (index < text.Length)
        {
            int open = text.IndexOf('<', index);
            int close = open < 0 ? -1 : text.IndexOf('>', open + 1);
            if (close < 0)
                break;

            builder.Append(text, index, open - index);
            string run = text[open..(close + 1)];
            builder.Append(map.TryGetValue(run, out string? expression) ? "<" + expression + ">" : run);
            index = close + 1;
        }

        return builder.Append(text, index, text.Length - index).ToString();
    }

    /// <summary>Whether every placeholder the argument list names is actually in the head, which is
    /// what separates a hoisted literal from a hand-written Format that merely looks like one.</summary>
    private static bool Placeholders(string head, List<string> arguments)
    {
        for (int i = 0; i + 1 < arguments.Count; i += 2)
        {
            if (!head.Contains(arguments[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    /// <summary>
    /// <see cref="UnreproducibleRows"/> is a near-verbatim copy of this walk — same marker scan, same
    /// wrapper adjacency test, same fold predicate — reading instead of rewriting. The two must stay
    /// in step: an edit here that is not mirrored there measures a different reference set than this
    /// method actually processes.
    /// </summary>
    private string References(string code)
    {
        var builder = new StringBuilder();
        int index = 0;

        while (true)
        {
            int marker = code.IndexOf(Marker + textPath, index, StringComparison.Ordinal);
            if (marker < 0)
            {
                builder.Append(code, index, code.Length - index);
                return builder.ToString();
            }

            int idStart = marker + Marker.Length + textPath.Length;
            int idEnd = idStart;
            while (idEnd < code.Length && char.IsAsciiDigit(code[idEnd]))
                idEnd++;

            // A well-formed reference closes with a quote and a paren. Anything else is text that
            // merely begins the same way, and copying past the marker keeps the scan moving.
            if (idEnd == idStart || idEnd + 1 >= code.Length || code[idEnd] != '"' || code[idEnd + 1] != ')')
            {
                int skipTo = marker + Marker.Length;
                builder.Append(code, index, skipTo - index);
                index = skipTo;
                continue;
            }

            int id = int.Parse(code.AsSpan(idStart, idEnd - idStart), CultureInfo.InvariantCulture);
            int end = idEnd + 2;

            // The extractor writes the wrapper immediately before the reference it wraps, so this is
            // an exact adjacency test rather than a search.
            bool wrapped =
                marker >= FormatOpen.Length
                && string.CompareOrdinal(code, marker - FormatOpen.Length, FormatOpen, 0, FormatOpen.Length) == 0;

            var arguments = new List<string>();
            bool folded = false;
            if (wrapped)
            {
                // A wrapper this cannot read is one the AUTHOR wrote, not one the extractor generated:
                // Mod_RefKillingPBFix ships NewsAdd(Format(CT(...),'system',Name(...))), whose
                // placeholder is single-quoted and named rather than the double-quoted "<N>" the
                // extractor emits. Leaving such a call alone and inlining only the reference reproduces
                // it exactly, so it is not a reason to give up on the file.
                int wrapperEnd = ReadFormatArguments(code, end, arguments);

                // Fold only when the wrapper is the extractor's own AND every placeholder it names
                // actually appears in the row, the same test Unhoist applies. Otherwise the arguments
                // have nowhere to substitute and folding would delete them, so the wrapper stays and
                // only the reference is inlined.
                if (wrapperEnd >= 0 && rows.TryGetValue(id, out string? rowText) && Placeholders(rowText, arguments))
                {
                    folded = true;
                    end = wrapperEnd;
                }
                else
                {
                    arguments.Clear();
                }
            }

            referenced.Add(id);
            builder.Append(code, index, (folded ? marker - FormatOpen.Length : marker) - index);
            builder.Append(Literal(id, arguments));
            index = end;
        }
    }

    /// <summary>
    /// Reads the <c>,"&lt;N&gt;",expression</c> pairs the extractor appended, returning the index just
    /// past the wrapper's closing paren, or -1 when the shape is not the one it writes.
    /// </summary>
    private static int ReadFormatArguments(string code, int index, List<string> arguments)
    {
        while (index < code.Length && code[index] == ',')
        {
            index++;

            // The placeholder is always a double-quoted literal the extractor wrote itself.
            if (index >= code.Length || code[index] != '"')
                return -1;

            int close = code.IndexOf('"', index + 1);
            if (close < 0)
                return -1;

            string placeholder = code.Substring(index + 1, close - index - 1);
            index = close + 1;

            if (index >= code.Length || code[index] != ',')
                return -1;

            index++;
            int expressionStart = index;
            int depth = 0;

            // The expression is arbitrary script code, so the scan has to be paren-, bracket- and
            // quote-aware: Max(a,b) carries a comma that does not end the argument.
            while (index < code.Length)
            {
                char c = code[index];
                if (c is '(' or '[')
                {
                    depth++;
                }
                else if (c == ']')
                {
                    depth--;
                }
                else if (c == ')')
                {
                    if (depth == 0)
                        break;

                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    break;
                }
                else if (c is '"' or '\'')
                {
                    int quoteEnd = code.IndexOf(c, index + 1);
                    if (quoteEnd < 0)
                        return -1;

                    index = quoteEnd;
                }

                index++;
            }

            if (index >= code.Length)
                return -1;

            arguments.Add(placeholder);
            arguments.Add(code[expressionStart..index]);
        }

        return index < code.Length && code[index] == ')' ? index + 1 : -1;
    }

    private string Literal(int id, IReadOnlyList<string> arguments)
    {
        if (!rows.TryGetValue(id, out string? text))
        {
            // Left verbatim rather than guessed at. The document is lossy from here on, and the
            // diagnostic is what tells the caller so.
            diagnostics.Add($"{textPath}{id} has no row in the localisation table");
            return Marker + textPath + id.ToString(CultureInfo.InvariantCulture) + "\")";
        }

        // HoistRun stored the run without its angle brackets, so they go back on here.
        return "\"" + Escape(Substitute(text, arguments)) + "\"";
    }

    /// <summary>Puts back the two escapes <see cref="ScriptTextExtractor"/>'s <c>Unescape</c> removed.
    /// A raw quote left in the literal would end the string early. The two replacements cannot
    /// interfere: neither escape sequence contains a quote or an apostrophe.</summary>
    private static string Escape(string text) => text.Replace("\"", "~quot~").Replace("'", "~apostrophe~");

    /// <summary>
    /// Whether inlined code still carries a double-quoted <c>Format("...")</c> wrapper that
    /// <see cref="References"/> left un-folded because the row's own text did not actually contain
    /// every placeholder its argument list named, whose own argument literals are bare markers.
    /// <para/>
    /// That is the shape which defeats <c>ScriptTextExtractor</c>'s bare-marker guard when the table
    /// ALSO holds a row whose entire text is a bare marker: the literals fall through into
    /// <c>IdFor</c>, which reuses that row's id for every one of them. Measured over three corpus
    /// roots, the two conditions together select exactly Mod_ExpRepair and Mod_ShuMiniBoss out of a
    /// 115-file population — see docs/superpowers/notes/2026-08-24-bare-marker-guard-defeat.md.
    /// <para/>
    /// Deliberately does NOT scan for <see cref="Unhoist"/>'s single-quoted <c>Format('...')</c>
    /// shape. That belongs to a different, author-written construct — a single-quoted literal whose
    /// embedded expression was hoisted, never table-backed — and was never observed to co-occur with
    /// the guard defeat anywhere in the corpus; accepting it here would be validated by nothing. The
    /// wrapper this method targets instead comes from <see cref="References"/>'s CT-reference
    /// fold-failure branch: when a reference's own <c>Format(CT(...),...)</c> wrapper does not fold,
    /// only the <c>CT("...")</c> call is replaced, by <see cref="Literal"/> — which always emits a
    /// DOUBLE-quoted string, verified directly against both target files' derived source.
    /// <para/>
    /// A double-quoted head is safe to close on the first following <c>"</c>: <see cref="Literal"/>
    /// runs <see cref="Escape"/> over the row text before quoting it, so no raw, unescaped <c>"</c>
    /// can appear inside — the same guarantee <see cref="Unhoist"/> relies on for its own
    /// single-quote scan.
    /// </summary>
    public static bool HasUnfoldedBareMarkerWrapper(string inlinedCode)
    {
        ArgumentNullException.ThrowIfNull(inlinedCode);

        const string Open = "Format(\"";
        int index = 0;

        while (true)
        {
            int start = inlinedCode.IndexOf(Open, index, StringComparison.Ordinal);
            if (start < 0)
                return false;

            int quoteStart = start + Open.Length - 1;
            int quoteEnd = inlinedCode.IndexOf('"', quoteStart + 1);
            var arguments = new List<string>();
            int end = quoteEnd < 0 ? -1 : ReadFormatArguments(inlinedCode, quoteEnd + 1, arguments);

            // Only an UNFOLDED wrapper matters. A folded one is rewritten before the extractor ever
            // sees its argument literals, so they cannot reach the guard.
            if (end >= 0 && arguments.Count > 0 && !Placeholders(inlinedCode[(quoteStart + 1)..quoteEnd], arguments))
            {
                for (int i = 0; i + 1 < arguments.Count; i += 2)
                {
                    if (IsBareMarker(arguments[i]))
                        return true;
                }
            }

            index = start + Open.Length;
        }
    }

    /// <summary>A placeholder naming nothing but a number. Always bare: <see cref="ReadFormatArguments"/>
    /// strips the surrounding quotes before storing the placeholder, so a quoted form never arrives.</summary>
    private static bool IsBareMarker(string argument)
    {
        if (argument.Length < 3 || argument[0] != '<' || argument[^1] != '>')
            return false;

        for (int i = 1; i < argument.Length - 1; i++)
        {
            if (!char.IsAsciiDigit(argument[i]))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Referenced row ids whose text carries a bracket run this build cannot put back where it found
    /// it: neither a display tag the extractor leaves alone, nor a placeholder a FOLDING wrapper
    /// actually supplies. Recompiling such a row invents a table row the shipped binary never had.
    /// <para/>
    /// The fold test is what keeps this from firing on a harmless stray marker. PC_final row 149
    /// carries a &lt;1&gt; its call never fills, but that call does not fold — the formatHead branch
    /// keeps the row — so it round-trips untouched and must not be reported here.
    /// </summary>
    public static IReadOnlyList<int> UnreproducibleRows(string code, IReadOnlyDictionary<int, string> rows, string textPath)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(textPath);

        var found = new List<int>();
        int index = 0;

        while (true)
        {
            int marker = code.IndexOf(Marker + textPath, index, StringComparison.Ordinal);
            if (marker < 0)
                return found;

            int idStart = marker + Marker.Length + textPath.Length;
            int idEnd = idStart;
            while (idEnd < code.Length && char.IsAsciiDigit(code[idEnd]))
                idEnd++;

            if (idEnd == idStart || idEnd + 1 >= code.Length || code[idEnd] != '"' || code[idEnd + 1] != ')')
            {
                index = marker + Marker.Length;
                continue;
            }

            int id = int.Parse(code.AsSpan(idStart, idEnd - idStart), CultureInfo.InvariantCulture);
            int end = idEnd + 2;

            bool wrapped =
                marker >= FormatOpen.Length
                && string.CompareOrdinal(code, marker - FormatOpen.Length, FormatOpen, 0, FormatOpen.Length) == 0;

            var arguments = new List<string>();
            bool folded = false;
            if (wrapped && rows.TryGetValue(id, out string? head))
            {
                int wrapperEnd = ReadFormatArguments(code, end, arguments);
                if (wrapperEnd >= 0 && Placeholders(head, arguments))
                {
                    folded = true;
                    end = wrapperEnd;
                }
                else
                {
                    arguments.Clear();
                }
            }

            if (rows.TryGetValue(id, out string? rowText) && !found.Contains(id) && Unreproducible(rowText, folded, arguments))
                found.Add(id);

            index = end;
        }
    }

    /// <summary>Whether any bracket run in <paramref name="rowText"/> defeats the round trip.</summary>
    private static bool Unreproducible(string rowText, bool folded, List<string> arguments)
    {
        // Runs only matter on the fold path. Off it the row text is inlined verbatim inside whatever
        // wrapper the binary shipped, and ScriptTextExtractor's `matched` shortcut maps the hoisted
        // result straight back onto the same row with the same arguments, so even an unrecognised run
        // round-trips byte-exactly. PC_final and PC_part0 ship <Money> and <Name> in their STORED row
        // text and are byte-identical across every corpus root; reporting them would strip four
        // working game-install scripts of their editable text for nothing.
        if (!folded)
            return false;

        for (int i = 0; i < rowText.Length; i++)
        {
            if (rowText[i] != '<')
                continue;

            int close = rowText.IndexOf('>', i + 1);
            if (close < 0)
                break; // ScriptTextExtractor.Hoist and Substitute both stop here too and copy the
            // rest of the text verbatim, so nothing past this point can be unreproducible.

            string run = rowText[i..(close + 1)];
            i = close;

            // ScriptTextExtractor.HoistRun short-circuits on `run.Length < 3` BEFORE it consults
            // IsExempt, so a run too short to name anything (e.g. "<>") is never hoisted out of the
            // row text and always round-trips untouched. Mirror that guard, or a two-character run
            // that IsDisplayTag rejects would be reported even though the extractor leaves it alone.
            if (run.Length < 3 || ScriptTextExtractor.IsDisplayTag(run))
                continue;

            // A digit-only run is the extractor's own placeholder marker. It is reproducible only
            // when the folding wrapper actually supplies it. The unfolded case never reaches here,
            // because an unfolded row is copied verbatim and returns above.
            bool marker = true;
            for (int d = 1; d < run.Length - 1 && marker; d++)
                marker = char.IsAsciiDigit(run[d]);

            if (marker)
            {
                bool supplied = false;
                for (int a = 0; a + 1 < arguments.Count && !supplied; a += 2)
                    supplied = string.Equals(arguments[a], run, StringComparison.Ordinal);

                if (!supplied)
                    return true;

                continue;
            }

            return true; // an unrecognised run: a misspelled tag, or two tags merged by a lost bracket
        }

        return false;
    }
}
