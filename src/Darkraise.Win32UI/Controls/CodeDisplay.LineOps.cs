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
    public void ToggleLineComment()
    {
        if (ReadOnly)
            return;
        string? prefix = LineCommentPrefix(_language);
        if (prefix is null)
            return;

        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);

        bool allCommented = true;
        for (int i = sL; i <= lastLine; i++)
        {
            string trimmed = _document.GetLine(i).TrimStart();
            if (trimmed.Length > 0 && !trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                allCommented = false;
                break;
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

        int caretCol = _caretCol;
        if (_caretLine == lastLine && caretCol >= lastWs)
            caretCol = Math.Max(lastWs, caretCol + lastDelta);

        _coalesceBroken = true;
        ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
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
            CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript => "//",
            CodeLanguage.Python or CodeLanguage.Yaml or CodeLanguage.Bash => "#",
            CodeLanguage.Sql => "--",
            _ => null,
        };

    private static (string Open, string Close)? BlockCommentDelimiters(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript or CodeLanguage.Css or CodeLanguage.Sql => (
                "/*",
                "*/"
            ),
            CodeLanguage.Xml => ("<!--", "-->"),
            _ => null,
        };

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

    private void DragVTo(int y)
    {
        int contentH = _document.LineCount * _lineHeight;
        int thumbH = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextH * _viewTextH / Math.Max(1, contentH)));
        int space = _viewTextH - thumbH;
        if (space > 0 && _maxScrollY > 0)
        {
            double ratio = (double)_maxScrollY / space;
            _scrollY = Math.Clamp(_dragStartScroll + (int)((y - _dragStart) * ratio), 0, _maxScrollY);
            Invalidate();
        }
    }

    private void DragHTo(int x)
    {
        int contentW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        int thumbW = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextW * _viewTextW / Math.Max(1, contentW)));
        int space = _viewTextW - thumbW;
        if (space > 0 && _maxScrollX > 0)
        {
            double ratio = (double)_maxScrollX / space;
            _scrollX = Math.Clamp(_dragStartScroll + (int)((x - _dragStart) * ratio), 0, _maxScrollX);
            Invalidate();
        }
    }
}
