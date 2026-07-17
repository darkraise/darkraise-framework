namespace Darkraise.Win32UIShowcase.CodeEditor;

using Darkraise.Win32UI.Controls;

/// <summary>
/// App-local <see cref="CodeDisplay"/> that opens the completion list while typing a member
/// access (spec §5.2: typing <c>e.Ke</c> opens the popup). The framework editor triggers
/// completion only on Ctrl+Space; this subclass calls the same public
/// <see cref="CodeDisplay.TriggerCompletion"/> after an identifier character typed directly
/// after a dot, and the built-in session then re-filters as typing continues. Everything
/// else — the popup, filtering, acceptance — is the stock built-in session.
/// </summary>
public sealed class EditorCodeDisplay : CodeDisplay
{
    protected override void OnChar(char c)
    {
        base.OnChar(c);
        if (ReadOnly || IsCompletionActive || !(char.IsLetterOrDigit(c) || c == '_'))
            return;
        if (CaretInMemberAccess())
            TriggerCompletion();
    }

    private bool CaretInMemberAccess()
    {
        string line = CurrentLineText();
        int col = Math.Min(CaretColumn, line.Length);
        int wordStart = col;
        while (wordStart > 0 && IsIdentifierChar(line[wordStart - 1]))
            wordStart--;
        if (wordStart == col || wordStart == 0 || line[wordStart - 1] != '.')
            return false;
        return wordStart >= 2 && IsIdentifierChar(line[wordStart - 2]);
    }

    private string CurrentLineText()
    {
        string code = Code;
        int start = 0;
        for (int i = 0; i < CaretLine; i++)
        {
            int next = code.IndexOf('\n', start);
            if (next < 0)
                return "";
            start = next + 1;
        }
        int end = code.IndexOf('\n', start);
        if (end < 0)
            end = code.Length;
        return code[start..end].TrimEnd('\r');
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
