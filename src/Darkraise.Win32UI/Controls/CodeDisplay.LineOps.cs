namespace Darkraise.Win32UI.Controls;

using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Diff;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Refactoring;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class CodeDisplay
{
    // ── Line operations ──

    private void MoveLines(bool down)
    {
        var (sL, _, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        int lineCount = _document.LineCount;
        if (down ? lastLine >= lineCount - 1 : sL <= 0)
            return;

        int caretColInBlock = _caretCol;
        if (down)
        {
            string moved = _document.GetLine(lastLine + 1);
            var sb = new StringBuilder(moved).Append('\n');
            for (int i = sL; i <= lastLine; i++)
            {
                sb.Append(_document.GetLine(i));
                if (i < lastLine)
                    sb.Append('\n');
            }
            _coalesceBroken = true;
            ApplyEdit(sL, 0, lastLine + 1, _document.GetLine(lastLine + 1).Length, sb.ToString(), EditKind.Other);
            ReselectBlock(sL + 1, lastLine + 1, caretColInBlock);
        }
        else
        {
            var sb = new StringBuilder();
            for (int i = sL; i <= lastLine; i++)
                sb.Append(_document.GetLine(i)).Append('\n');
            sb.Append(_document.GetLine(sL - 1));
            _coalesceBroken = true;
            ApplyEdit(sL - 1, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
            ReselectBlock(sL - 1, lastLine - 1, caretColInBlock);
        }
    }

    private void DuplicateLines(bool below)
    {
        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
        {
            sb.Append(_document.GetLine(i));
            if (i < lastLine)
                sb.Append('\n');
        }
        string block = sb.ToString();
        int span = lastLine - sL + 1;

        _coalesceBroken = true;
        if (below)
        {
            int endCol = _document.GetLine(lastLine).Length;
            ApplyEdit(lastLine, endCol, lastLine, endCol, "\n" + block, EditKind.Other);
            ReselectBlock(sL + span, lastLine + span, _caretCol);
        }
        else
        {
            ApplyEdit(sL, 0, sL, 0, block + "\n", EditKind.Other);
            ReselectBlock(sL, lastLine, _caretCol);
        }
    }

    private void DeleteLines()
    {
        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        int lineCount = _document.LineCount;
        _coalesceBroken = true;
        if (lastLine < lineCount - 1)
            ApplyEdit(sL, 0, lastLine + 1, 0, "", EditKind.Other);
        else if (sL > 0)
            ApplyEdit(sL - 1, _document.GetLine(sL - 1).Length, lastLine, _document.GetLine(lastLine).Length, "", EditKind.Other);
        else
            ApplyEdit(0, 0, lastLine, _document.GetLine(lastLine).Length, "", EditKind.Other);
    }

    /// <summary>
    /// Cut the selected lines — or the caret's line — whole, terminator included, as ONE undoable
    /// edit. Distinct from <see cref="Cut"/>, which cuts a selection as it stands and only falls back
    /// to the line when there is none.
    /// </summary>
    private void CutLine()
    {
        if (ReadOnly)
            return;

        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);

        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
            sb.Append(_document.GetLine(i)).Append('\n');

        // Only remove the text once it is safely on the clipboard — a failed write must not destroy
        // the user's lines silently.
        if (!ClipboardSet(sb.ToString()))
            return;

        DeleteLines(); // the same single edit, with the same terminator arithmetic at either end
    }

    private void ReselectBlock(int sL, int eL, int caretCol)
    {
        sL = Math.Clamp(sL, 0, _document.LineCount - 1);
        eL = Math.Clamp(eL, 0, _document.LineCount - 1);
        _anchorLine = sL;
        _anchorCol = 0;
        _caretLine = eL;
        _caretCol = Math.Clamp(caretCol, 0, _document.GetLine(eL).Length);
        _hasSelection = sL != eL;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // ── Comment toggling ──

    /// <summary>Toggle line comments on the selected lines (or the caret's line) for languages that have a line-comment syntax.</summary>
    /// <summary>
    /// Whether <see cref="ToggleLineComment"/> can do anything for the current
    /// <see cref="Language"/>. False where the language has no line-comment syntax, in which case
    /// the command returns silently — so a toolbar that binds a button to it without asking renders
    /// an enabled control that does nothing when clicked.
    /// </summary>
    public bool SupportsLineComment => LineCommentPrefix(_language) is not null;

    public void ToggleLineComment() => ApplyLineComment(null);

    /// <summary>
    /// Comment the selected lines (or the caret's line), leaving lines that are already commented
    /// alone. Idempotent, which is what separates it from <see cref="ToggleLineComment"/>: a keymap
    /// that offers Comment and Uncomment as two shortcuts must not have either of them undo itself
    /// on a second press.
    /// </summary>
    private void CommentSelection() => ApplyLineComment(true);

    /// <summary>Uncomment the selected lines (or the caret's line), leaving lines that carry no
    /// comment alone. The idempotent other half of <see cref="CommentSelection"/>.</summary>
    private void UncommentSelection() => ApplyLineComment(false);

    /// <param name="comment">True to comment only, false to uncomment only, null to toggle — where
    /// a block that is entirely commented is uncommented and anything else is commented.</param>
    private void ApplyLineComment(bool? comment)
    {
        if (ReadOnly)
            return;
        string? prefix = LineCommentPrefix(_language);
        if (prefix is null)
            return;

        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);

        bool allCommented;
        if (comment is { } direction)
        {
            allCommented = !direction;
        }
        else
        {
            allCommented = true;
            for (int i = sL; i <= lastLine; i++)
            {
                string trimmed = _document.GetLine(i).TrimStart();
                if (trimmed.Length > 0 && !trimmed.StartsWith(prefix, StringComparison.Ordinal))
                {
                    allCommented = false;
                    break;
                }
            }
        }

        // Track the column shift on the line the caret will land on so it stays on the same character.
        string lastOrig = _document.GetLine(lastLine);
        int lastWs = LeadingWhitespace(lastOrig);
        int lastDelta =
            allCommented ? Uncomment(lastOrig, prefix).Length - lastOrig.Length
            : !IsCommented(lastOrig, prefix) && lastOrig.Trim().Length > 0 ? AddComment(lastOrig, prefix).Length - lastOrig.Length
            : 0;

        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
        {
            string line = _document.GetLine(i);
            if (allCommented)
                line = Uncomment(line, prefix);
            else if (line.Trim().Length > 0 && !IsCommented(line, prefix))
                line = AddComment(line, prefix); // mixed selection: only comment the not-yet-commented lines
            sb.Append(line);
            if (i < lastLine)
                sb.Append('\n');
        }

        string replacement = sb.ToString();
        int lastLen = _document.GetLine(lastLine).Length;

        // A one-directional command that changes nothing writes nothing: pressing Uncomment twice
        // must not leave an undo step that restores identical text.
        if (
            comment is not null
            && string.Equals(replacement, _document.GetTextRange(sL, 0, lastLine, lastLen), StringComparison.Ordinal)
        )
            return;

        int caretCol = _caretCol;
        if (_caretLine == lastLine && caretCol >= lastWs)
            caretCol = Math.Max(lastWs, caretCol + lastDelta);

        _coalesceBroken = true;
        ApplyEdit(sL, 0, lastLine, lastLen, replacement, EditKind.Other);
        ReselectBlock(sL, lastLine, caretCol);
    }

    private static int LeadingWhitespace(string line)
    {
        int ws = 0;
        while (ws < line.Length && (line[ws] == ' ' || line[ws] == '\t'))
            ws++;
        return ws;
    }

    private static bool IsCommented(string line, string prefix) => line.TrimStart().StartsWith(prefix, StringComparison.Ordinal);

    private static string AddComment(string line, string prefix)
    {
        int ws = LeadingWhitespace(line);
        return line[..ws] + prefix + " " + line[ws..];
    }

    private static string Uncomment(string line, string prefix)
    {
        int ws = 0;
        while (ws < line.Length && (line[ws] == ' ' || line[ws] == '\t'))
            ws++;
        if (!line.AsSpan(ws).StartsWith(prefix))
            return line;
        int after = ws + prefix.Length;
        if (after < line.Length && line[after] == ' ')
            after++;
        return line[..ws] + line[after..];
    }

    private static string? LineCommentPrefix(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript or CodeLanguage.SrScript => "//",
            CodeLanguage.Python or CodeLanguage.Yaml or CodeLanguage.Bash => "#",
            CodeLanguage.Sql or CodeLanguage.Lua => "--",
            _ => null,
        };

    private static (string Open, string Close)? BlockCommentDelimiters(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp
            or CodeLanguage.JavaScript
            or CodeLanguage.TypeScript
            or CodeLanguage.Css
            or CodeLanguage.Sql
            or CodeLanguage.SrScript => ("/*", "*/"),
            CodeLanguage.Xml => ("<!--", "-->"),
            CodeLanguage.Lua => ("--[[", "]]"),
            _ => null,
        };

    // A Lua long comment ends at the first closer of its own level, so a selection holding "]]" takes the lowest
    // level whose closer it does not contain; a long comment of any level unwraps with its own delimiters, but only
    // when that first closer is the selection's last text, so "--[[ a ]] x --[[ b ]]" is two comments, not one.
    private static (string Open, string Close) LuaBlockDelimiters(string core)
    {
        if (core.StartsWith("--[", StringComparison.Ordinal))
        {
            int level = 0;
            while (3 + level < core.Length && core[3 + level] == '=')
                level++;
            if (3 + level < core.Length && core[3 + level] == '[')
            {
                string equals = new('=', level);
                string open = "--[" + equals + "[";
                string close = "]" + equals + "]";
                if (
                    core.Length >= open.Length + close.Length
                    && core.IndexOf(close, open.Length, StringComparison.Ordinal) == core.Length - close.Length
                )
                    return (open, close);
            }
        }
        for (int level = 0; ; level++)
        {
            string equals = new('=', level);
            if (!core.Contains("]" + equals + "]", StringComparison.Ordinal))
                return ("--[" + equals + "[", "]" + equals + "]");
        }
    }

    /// <summary>
    /// Wrap the selection (or the caret's line content) in a block comment — or unwrap it when it already
    /// is one — for languages with block-comment syntax (C#/JS/TS/CSS/SQL use <c>/* */</c>; XML/HTML use
    /// <c>&lt;!-- --&gt;</c>). One undoable edit; the affected text stays selected. No-op when read-only or
    /// when the language has no block-comment form. Unlike line comments, this can wrap a partial range
    /// spanning multiple lines.
    /// </summary>
    public void ToggleBlockComment()
    {
        if (ReadOnly)
            return;
        var delim = BlockCommentDelimiters(_language);
        if (delim is null)
            return;
        var (open, close) = delim.Value;
        EnsureInputLayout();

        int sL,
            sC,
            eL,
            eC;
        if (_hasSelection)
        {
            (sL, sC, eL, eC) = OrderedSelection();
        }
        else
        {
            // No selection: act on the caret line's content (leading whitespace excluded).
            string line = _document.GetLine(_caretLine);
            sL = eL = _caretLine;
            sC = LeadingWhitespace(line);
            eC = line.Length;
        }

        // Split into leading whitespace / trimmed core / trailing whitespace by index so the three pieces
        // always reconcatenate to the original text (a plain double-Trim doubles all-whitespace text).
        string text = _document.GetTextRange(sL, sC, eL, eC);
        int firstNonWs = 0;
        while (firstNonWs < text.Length && char.IsWhiteSpace(text[firstNonWs]))
            firstNonWs++;
        int lastNonWs = text.Length;
        while (lastNonWs > firstNonWs && char.IsWhiteSpace(text[lastNonWs - 1]))
            lastNonWs--;
        string lead = text[..firstNonWs];
        string core = text[firstNonWs..lastNonWs];
        string trail = text[lastNonWs..];
        if (_language == CodeLanguage.Lua)
            (open, close) = LuaBlockDelimiters(core);

        string replacement;
        if (
            core.Length >= open.Length + close.Length
            && core.StartsWith(open, StringComparison.Ordinal)
            && core.EndsWith(close, StringComparison.Ordinal)
        )
        {
            // Already block-commented → unwrap, dropping one optional padding space on each inner edge.
            string inner = core[open.Length..^close.Length];
            if (inner.StartsWith(' '))
                inner = inner[1..];
            if (inner.EndsWith(' '))
                inner = inner[..^1];
            replacement = lead + inner + trail;
        }
        else
        {
            replacement = lead + open + " " + core + " " + close + trail;
        }

        _coalesceBroken = true;
        _deferStateChanged = true;
        (int Line, int Col) after;
        try
        {
            after = ApplyEdit(sL, sC, eL, eC, replacement, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // Re-select the affected text so a repeat keystroke toggles it back.
        _anchorLine = sL;
        _anchorCol = sC;
        _caretLine = after.Line;
        _caretCol = after.Col;
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }
}
