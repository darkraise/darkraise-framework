namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Splits a script code string (one <c>ScrCodeSpan</c>'s worth of source, e.g. a state's or dialog
/// message's compiled code) into statements, tracking string/comment state and bracket depth so a
/// <c>;</c> or <c>{</c> inside either never desynchronises the split. This is a scanner, not a parser:
/// there is no expression tree and no operator precedence, only enough structure to say where one
/// statement ends and the next begins. The corpus (not any grammar document — none exists for this
/// version) is what the segmentation rules below were measured against.
///
/// A single combined bracket depth (incremented by any of <c>( [ {</c>, decremented by the matching
/// closer) decides when a terminator is "real": a <c>;</c> only ends a statement at depth 0, and so
/// does a <c>}</c> that brings depth back down to 0. That second rule is what ends an <c>if</c>,
/// <c>else</c>, <c>while</c>, <c>for</c> or bare <c>{ }</c> block without needing to recognise any of
/// those keywords by name — the corpus contains all five shapes (including C-style
/// <c>for(i=0;i&lt;n;i=i+1)</c>, whose internal semicolons sit at depth 1 inside the loop header's own
/// parens and so never end the statement early), and a keyword allowlist would have to be kept in
/// sync with the game's own keyword set, which is exactly what is not available here.
///
/// <see cref="ScriptStatementKind"/> labelling is a separate, purely cosmetic step layered on top
/// of that boundary rule: it does look at the leading keyword (including <c>for</c>, about a tenth
/// of non-empty spans in the corpus), but only after the statement's extent is already decided, so
/// a misclassification can never affect segmentation or <see cref="Reprint"/>.
/// </summary>
public static class ScriptStatementScanner
{
    public static IReadOnlyList<ScriptStatement> Scan(string code)
    {
        var statements = new List<ScriptStatement>();
        int length = code.Length;
        int pos = 0;

        while (pos < length)
        {
            int start = pos;
            int end = ScanOneStatement(code, start);
            string text = code.Substring(start, end - start);
            statements.Add(new ScriptStatement(start, text.Length, text, Classify(text)));
            pos = end;
        }

        return statements;
    }

    public static string Reprint(IReadOnlyList<ScriptStatement> statements)
    {
        var builder = new StringBuilder();
        foreach (var statement in statements)
            builder.Append(statement.Text);
        return builder.ToString();
    }

    /// <summary>Locates every string literal in <paramref name="code"/>, walking the same
    /// string-and-comment state machine <see cref="ScanOneStatement"/> uses so a quote inside a
    /// comment is never mistaken for a literal and vice versa. A rewriter (text extraction) needs
    /// offsets, which <see cref="ScriptStatement"/> deliberately does not carry, and a second lexer
    /// written for that purpose could disagree with this one about where a literal begins.</summary>
    public static IReadOnlyList<ScriptStringLiteral> ScanStringLiterals(string code)
    {
        var literals = new List<ScriptStringLiteral>();
        int length = code.Length;
        int i = 0;

        while (i < length)
        {
            char c = code[i];

            if (c is '\'' or '"')
            {
                int end = SkipString(code, i, c);
                bool closed = end - i >= 2 && code[end - 1] == c;
                int innerStart = i + 1;
                int innerEnd = closed ? end - 1 : end;
                literals.Add(new ScriptStringLiteral(i, end - i, c, code.Substring(innerStart, innerEnd - innerStart)));
                i = end;
                continue;
            }

            if (c == '/' && Peek(code, i + 1) == '/')
            {
                i = SkipLineComment(code, i);
                continue;
            }

            if (c == '/' && Peek(code, i + 1) == '*')
            {
                i = SkipBlockComment(code, i);
                continue;
            }

            i++;
        }

        return literals;
    }

    /// <summary>Scans forward from <paramref name="start"/> and returns the exclusive end of one
    /// statement, including any trailing whitespace folded into it (see the loop's tail below). Never
    /// throws on malformed input — an unterminated string/comment or an unbalanced bracket both just
    /// run to end of input rather than desynchronising the walk, because the corpus contains a
    /// handful of real files with a genuinely mismatched brace (see the class remarks) and the scanner
    /// must still produce a lossless partition of the text either way.</summary>
    private static int ScanOneStatement(string code, int start)
    {
        int length = code.Length;
        int depth = 0;
        int i = start;

        while (i < length)
        {
            char c = code[i];

            if (c is '\'' or '"')
            {
                i = SkipString(code, i, c);
                continue;
            }

            if (c == '/' && Peek(code, i + 1) == '/')
            {
                i = SkipLineComment(code, i);
                continue;
            }

            if (c == '/' && Peek(code, i + 1) == '*')
            {
                i = SkipBlockComment(code, i);
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
                i++;
                continue;
            }

            if (c is ')' or ']' or '}')
            {
                depth--;
                i++;
                if (depth <= 0)
                {
                    // A closer this scanner never opened (only possible on malformed source, e.g. an
                    // extra trailing '}' left by a buggy mod script) is clamped rather than let go
                    // negative, so it behaves the same as a balanced close: harmless for ')'/']', and
                    // for '}' it still ends the statement below.
                    depth = 0;
                    if (c == '}')
                        break;
                }
                continue;
            }

            if (c == ';' && depth == 0)
            {
                i++;
                break;
            }

            i++;
        }

        // Fold immediately-following whitespace (typically the line ending after the terminator) into
        // this statement, so a trailing blank line never becomes its own whitespace-only statement —
        // required for e.g. "if(x>0){a=1;b=2;}\r\n" to scan as one statement, not two.
        while (i < length && char.IsWhiteSpace(code[i]))
            i++;

        return i;
    }

    private static int SkipString(string code, int i, char quote)
    {
        int length = code.Length;
        i++; // opening quote
        while (i < length)
        {
            // Backslash escaping (not doubled-quote escaping) is what the corpus actually uses —
            // confirmed against real strings such as "Cargo klig\'s container is missing!" and
            // "doesn\'t take off". Consuming the escaped character unconditionally, whatever it is,
            // also happens to leave a doubled quote ('' or "") harmless: without an escape before it,
            // the first quote just closes the string and the second immediately reopens an adjacent
            // one, which never desynchronises bracket or terminator tracking either way.
            if (code[i] == '\\' && i + 1 < length)
            {
                i += 2;
                continue;
            }
            if (code[i] == quote)
            {
                i++;
                break;
            }
            i++;
        }
        return i;
    }

    private static int SkipLineComment(string code, int i)
    {
        int length = code.Length;
        i += 2; // "//"
        while (i < length && code[i] != '\n')
            i++;
        return i;
    }

    private static int SkipBlockComment(string code, int i)
    {
        int length = code.Length;
        i += 2; // "/*"
        while (i < length && !(code[i] == '*' && Peek(code, i + 1) == '/'))
            i++;
        return Math.Min(i + 2, length);
    }

    private static char Peek(string code, int i) => i < code.Length ? code[i] : '\0';

    /// <summary>Classifies from the first keyword of the statement, skipping leading whitespace AND
    /// leading comments first — real scripts routinely precede an <c>if</c>/<c>else</c>/<c>while</c>
    /// with an explanatory same-block comment (e.g. "//Прогресс сброшен\r\nelse{...}"), and a
    /// whitespace-only trim would silently misclassify those as Simple. <c>for</c> is checked the
    /// same way — the corpus's C-style <c>for(init;cond;incr){...}</c> loops are common enough
    /// (about a tenth of non-empty spans) that leaving them as Simple would misrepresent control
    /// flow to any later graph derivation.</summary>
    private static ScriptStatementKind Classify(string text)
    {
        int i = 0;
        int length = text.Length;

        while (true)
        {
            while (i < length && char.IsWhiteSpace(text[i]))
                i++;

            if (i + 1 < length && text[i] == '/' && text[i + 1] == '/')
            {
                i = SkipLineComment(text, i);
                continue;
            }
            if (i + 1 < length && text[i] == '/' && text[i + 1] == '*')
            {
                i = SkipBlockComment(text, i);
                continue;
            }
            break;
        }

        if (i >= length)
            return ScriptStatementKind.Simple;

        if (text[i] == '{')
            return ScriptStatementKind.Block;
        if (StartsWithKeyword(text, i, "if"))
            return ScriptStatementKind.If;
        if (StartsWithKeyword(text, i, "else"))
            return ScriptStatementKind.Else;
        if (StartsWithKeyword(text, i, "while"))
            return ScriptStatementKind.While;
        if (StartsWithKeyword(text, i, "for"))
            return ScriptStatementKind.For;

        return ScriptStatementKind.Simple;
    }

    private static bool StartsWithKeyword(string text, int start, string keyword)
    {
        if (start + keyword.Length > text.Length)
            return false;
        for (int k = 0; k < keyword.Length; k++)
        {
            if (text[start + k] != keyword[k])
                return false;
        }
        int after = start + keyword.Length;
        // Reject a keyword that is really just a prefix of a longer identifier ("ifValue", "elseif"
        // written solid, "whileTrue" as a variable name).
        return after >= text.Length || !(char.IsLetterOrDigit(text[after]) || text[after] == '_');
    }
}
