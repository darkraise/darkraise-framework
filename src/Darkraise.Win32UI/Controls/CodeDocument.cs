namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The text model behind <see cref="CodeDisplay"/> — a list of lines decoupled from rendering.
/// <see cref="CodeDisplay"/> reads only this surface, never the underlying storage, so a future
/// <c>CodeEditor</c> can swap in a mutable buffer (piece table / gap buffer) with caret-aware edit
/// operations while keeping the control unchanged.
/// </summary>
public sealed class CodeDocument
{
    private readonly List<string> _lines = [""];
    private string _text = "";

    /// <summary>Raised after the document's text changes.</summary>
    public event Action? Changed;

    /// <summary>The full document text (with <c>\n</c> line separators).</summary>
    public string Text
    {
        get => _text;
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
        _text = text;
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

        Changed?.Invoke();
    }
}
