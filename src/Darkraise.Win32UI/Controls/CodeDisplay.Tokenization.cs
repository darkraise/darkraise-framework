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
    // ── Tokenization ──

    private void EnsureTokens()
    {
        if (!_tokensDirty)
            return;
        FullRetokenize();
    }

    private void FullRetokenize()
    {
        var tokenizer = SyntaxTokenizers.For(_language);
        int n = _document.LineCount;
        _lineTokens.Clear();
        _lineEndStates.Clear();
        _lineCols.Clear();
        _maxLineCols = 1;

        var state = default(TokenizerState);
        for (int i = 0; i < n; i++)
        {
            var list = new List<CodeToken>();
            int cols = TokenizeLine(tokenizer, i, ref state, list);
            _lineTokens.Add(list);
            _lineEndStates.Add(state);
            _lineCols.Add(cols);
            _maxLineCols = Math.Max(_maxLineCols, cols);
        }
        _tokensDirty = false;
    }

    /// <summary>
    /// Splice the per-line caches to match an edit and re-tokenize only from the changed line forward,
    /// stopping once a line's carry-state matches what it was before the edit (downstream is untouched).
    /// </summary>
    private void IncrementalRetokenize(TextChange change)
    {
        if (_tokensDirty || change.IsReset || _lineEndStates.Count == 0)
        {
            ResetBracketDepths();
            _tokensDirty = true;
            FullRetokenize();
            return;
        }

        int start = Math.Clamp(change.StartLine, 0, _lineTokens.Count - 1);
        int removeCount = Math.Min(change.OldLineCount, _lineTokens.Count - start);
        if (removeCount != change.NewLineCount)
        {
            ResetBracketDepths();
            _lineTokens.RemoveRange(start, removeCount);
            _lineEndStates.RemoveRange(start, removeCount);
            _lineCols.RemoveRange(start, removeCount);
            for (int i = 0; i < change.NewLineCount; i++)
            {
                _lineTokens.Insert(start + i, []);
                _lineEndStates.Insert(start + i, default);
                _lineCols.Insert(start + i, 0);
            }
        }

        var tokenizer = SyntaxTokenizers.For(_language);
        int firstStable = start + change.NewLineCount; // first line that existed before the edit
        var state = start == 0 ? default : _lineEndStates[start - 1];
        int n = _document.LineCount;
        int previousMax = _maxLineCols;
        bool lostMax = removeCount != change.NewLineCount;
        _depthStart = Math.Min(_depthStart, start);
        for (int i = start; i < n; i++)
        {
            TokenizerState? prevEnd = i >= firstStable ? _lineEndStates[i] : null;
            var list = _lineTokens[i];
            list.Clear();
            int cols = TokenizeLine(tokenizer, i, ref state, list);
            _lineEndStates[i] = state;
            lostMax |= _lineCols[i] == previousMax && cols < previousMax;
            _maxLineCols = Math.Max(_maxLineCols, cols);
            _lineCols[i] = cols;
            _depthThrough = Math.Max(_depthThrough, i);
            if (i >= firstStable && prevEnd is { } pe && state == pe)
                break; // carry-state converged — following lines are unaffected
        }
        if (lostMax && _maxLineCols == previousMax)
            RecomputeMaxCols();
    }

    private int TokenizeLine(ISyntaxTokenizer tokenizer, int index, ref TokenizerState state, List<CodeToken> into)
    {
        string line = _document.GetLine(index);
        try
        {
            tokenizer.Tokenize(line, ref state, into);
        }
        catch
        {
            // A misbehaving tokenizer must never break rendering — fall back to plain text.
            into.Clear();
            if (line.Length > 0)
                into.Add(new CodeToken(0, line.Length, TokenKind.Default));
        }
        return VisualColumn(line, line.Length);
    }

    private void RecomputeMaxCols()
    {
        int max = 1;
        for (int i = 0; i < _lineCols.Count; i++)
            if (_lineCols[i] > max)
                max = _lineCols[i];
        _maxLineCols = max;
    }

    /// <summary>Canonical dump of every line's tokens and carry-state — lets tests compare the
    /// incrementally-maintained cache against a fresh full rebuild.</summary>
    internal string DebugTokenSnapshot()
    {
        EnsureTokens();
        var sb = new StringBuilder();
        for (int i = 0; i < _lineTokens.Count; i++)
        {
            sb.Append(i).Append(':');
            foreach (var t in _lineTokens[i])
                sb.Append(t.Start).Append(',').Append(t.Length).Append(',').Append((int)t.Kind).Append(';');
            sb.Append('|').Append(_lineEndStates[i].Context).Append(',').Append(_lineEndStates[i].Data);
            sb.Append('/').Append(_lineCols[i]).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Force a from-scratch retokenization (ground truth for incremental-parity tests).</summary>
    internal void DebugForceFullRetokenize()
    {
        _tokensDirty = true;
        FullRetokenize();
    }

    /// <summary>Resolve the bracket pair adjacent to the caret (test hook for bracket matching).</summary>
    internal bool DebugBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        EnsureTokens();
        return TryGetBracketMatch(out a, out b);
    }

    // ── Tab-aware column math (monospace ⇒ exact, no DirectWrite hit-testing needed) ──

    private int VisualColumn(string line, int rawIndex)
    {
        int col = 0;
        int end = Math.Min(rawIndex, line.Length);
        for (int i = 0; i < end; i++)
        {
            if (line[i] == '\t')
            {
                col += _tabSize - col % _tabSize;
                continue;
            }

            // A surrogate pair is two code units but one glyph, so it advances one column.
            if (i + 1 < line.Length && char.IsHighSurrogate(line[i]) && char.IsLowSurrogate(line[i + 1]))
                i++;

            col++;
        }
        return col;
    }

    private int RawIndexFromVisualColumn(string line, int targetCol)
    {
        int col = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (col >= targetCol)
                return i;

            if (line[i] == '\t')
            {
                col += _tabSize - col % _tabSize;
                continue;
            }

            // Never return an index between the halves of a surrogate pair.
            if (i + 1 < line.Length && char.IsHighSurrogate(line[i]) && char.IsLowSurrogate(line[i + 1]))
                i++;

            col++;
        }
        return line.Length;
    }
}
