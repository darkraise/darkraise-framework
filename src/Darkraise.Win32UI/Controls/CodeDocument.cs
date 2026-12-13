namespace Darkraise.Win32UI.Controls;

using System.Text;

/// <summary>
/// The text model behind <see cref="CodeDisplay"/> — a list of lines decoupled from rendering.
/// <see cref="CodeDisplay"/> reads only this surface, never the underlying storage, so a future
/// <c>CodeEditor</c> can swap in a mutable buffer (piece table / gap buffer) with caret-aware edit
/// operations while keeping the control unchanged.
/// </summary>
public sealed class CodeDocument
{
    private readonly List<string> _lines = [""];
    private string? _text = "";

    /// <summary>
    /// Raised after the document's text changes, carrying the affected line span so a consumer can
    /// re-tokenize incrementally instead of rebuilding the whole document.
    /// </summary>
    public event Action<TextChange>? Changed;

    /// <summary>The full document text (with <c>\n</c> line separators).</summary>
    public string Text
    {
        get => _text ??= string.Join('\n', _lines);
        set => SetText(value);
    }

    /// <summary>Number of lines (always at least one).</summary>
    public int LineCount => _lines.Count;

    /// <summary>The text of line <paramref name="index"/> (without its trailing newline).</summary>
    public string GetLine(int index) => (uint)index < (uint)_lines.Count ? _lines[index] : "";

    /// <summary>Replace the whole document. Normalizes <c>\r\n</c> and <c>\r</c> to <c>\n</c>.</summary>
    public void SetText(string? text)
    {
        text ??= "";

        // Store the normalized form, not the input verbatim: every later edit rebuilds _text by
        // joining lines with a bare LF, so keeping CRLF here made Text silently change line
        // endings the first time the document was touched.
        _text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        _lines.Clear();

        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n')
            {
                _lines.Add(text.Substring(start, i - start));
                start = i + 1;
            }
            else if (c == '\r')
            {
                _lines.Add(text.Substring(start, i - start));
                if (i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                start = i + 1;
            }
        }
        _lines.Add(text.Substring(start));

        if (_lines.Count == 0)
            _lines.Add("");

        Changed?.Invoke(TextChange.Reset);
    }

    /// <summary>
    /// Extract the text between two positions (which may be supplied in any order). Multi-line ranges
    /// join with <c>\n</c>. Positions are clamped to valid bounds.
    /// </summary>
    public string GetTextRange(int startLine, int startCol, int endLine, int endCol)
    {
        if (startLine > endLine || (startLine == endLine && startCol > endCol))
            (startLine, startCol, endLine, endCol) = (endLine, endCol, startLine, startCol);

        startLine = Math.Clamp(startLine, 0, _lines.Count - 1);
        endLine = Math.Clamp(endLine, 0, _lines.Count - 1);
        startCol = Math.Clamp(startCol, 0, _lines[startLine].Length);
        endCol = Math.Clamp(endCol, 0, _lines[endLine].Length);

        if (startLine == endLine)
            return _lines[startLine][startCol..endCol];

        var sb = new StringBuilder();
        sb.Append(_lines[startLine][startCol..]);
        sb.Append('\n');
        for (int i = startLine + 1; i < endLine; i++)
        {
            sb.Append(_lines[i]);
            sb.Append('\n');
        }
        sb.Append(_lines[endLine][..endCol]);
        return sb.ToString();
    }

    /// <summary>
    /// Replace the text between two positions with <paramref name="text"/> (which may contain newlines),
    /// returning the position immediately after the inserted text. Insert is an empty range; delete is
    /// empty <paramref name="text"/>. Positions are normalized and clamped, so callers may pass them in
    /// any order. Raises <see cref="Changed"/> with the affected line span.
    /// </summary>
    public (int Line, int Col) ReplaceRange(int startLine, int startCol, int endLine, int endCol, string text)
    {
        if (startLine > endLine || (startLine == endLine && startCol > endCol))
            (startLine, startCol, endLine, endCol) = (endLine, endCol, startLine, startCol);

        text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");

        startLine = Math.Clamp(startLine, 0, _lines.Count - 1);
        endLine = Math.Clamp(endLine, 0, _lines.Count - 1);
        startCol = Math.Clamp(startCol, 0, _lines[startLine].Length);
        endCol = Math.Clamp(endCol, 0, _lines[endLine].Length);

        string prefix = _lines[startLine][..startCol];
        string suffix = _lines[endLine][endCol..];
        var inserted = text.Split('\n');
        int oldLineSpan = endLine - startLine + 1;

        // A single-line keystroke must not shift every later line twice.
        if (oldLineSpan != 1 || inserted.Length != 1)
            _lines.RemoveRange(startLine, oldLineSpan);

        int resultLine;
        int resultCol;
        if (inserted.Length == 1)
        {
            string replacement = prefix + inserted[0] + suffix;
            if (oldLineSpan == 1)
                _lines[startLine] = replacement;
            else
                _lines.Insert(startLine, replacement);
            resultLine = startLine;
            resultCol = prefix.Length + inserted[0].Length;
        }
        else
        {
            var replacement = new List<string>(inserted.Length) { prefix + inserted[0] };
            for (int i = 1; i < inserted.Length - 1; i++)
                replacement.Add(inserted[i]);
            replacement.Add(inserted[^1] + suffix);
            _lines.InsertRange(startLine, replacement);
            resultLine = startLine + inserted.Length - 1;
            resultCol = inserted[^1].Length;
        }

        if (_lines.Count == 0)
            _lines.Add("");
        // Line-based consumers never need a flat copy. A Changed subscriber may
        // read Text synchronously, so invalidate the snapshot before notifying.
        _text = null;
        Changed?.Invoke(new TextChange(startLine, oldLineSpan, inserted.Length, false));
        return (resultLine, resultCol);
    }
}

/// <summary>
/// Describes the line span touched by a <see cref="CodeDocument"/> edit. <see cref="StartLine"/> is the
/// first affected line; the edit replaced <see cref="OldLineCount"/> physical lines there with
/// <see cref="NewLineCount"/> new ones. <see cref="Reset"/> signals a full-document replacement, after
/// which a consumer must rebuild rather than splice.
/// </summary>
public readonly record struct TextChange(int StartLine, int OldLineCount, int NewLineCount, bool IsReset)
{
    /// <summary>A whole-document replacement (e.g. <see cref="CodeDocument.SetText"/>).</summary>
    public static TextChange Reset => new(0, 0, 0, true);
}
