namespace Darkraise.Win32UI.Controls.Editing;

/// <summary>
/// A minimal, HWND-free single-line text model with a caret. Handles insertion, deletion,
/// and caret movement; the host (DataGrid) owns painting, commit, cancel, and focus. VK
/// codes are the Win32 virtual-key constants the host forwards.
/// </summary>
public sealed class InlineTextEditor
{
    private string _text;
    private int _caret;

    public InlineTextEditor(string initial)
    {
        _text = initial ?? "";
        _caret = _text.Length;
    }

    public string Text => _text;
    public int Caret => _caret;

    public void TypeChar(char c)
    {
        _text = _text.Insert(_caret, c.ToString());
        _caret++;
    }

    /// <summary>Handles an editing key. Returns true if consumed; false leaves it for the host.</summary>
    public bool HandleKey(int vk)
    {
        switch (vk)
        {
            case 0x08: // VK_BACK
                if (_caret > 0)
                {
                    _text = _text.Remove(_caret - 1, 1);
                    _caret--;
                }
                return true;

            case 0x2E: // VK_DELETE
                if (_caret < _text.Length)
                    _text = _text.Remove(_caret, 1);
                return true;

            case 0x25: // VK_LEFT
                if (_caret > 0)
                    _caret--;
                return true;

            case 0x27: // VK_RIGHT
                if (_caret < _text.Length)
                    _caret++;
                return true;

            case 0x24: // VK_HOME
                _caret = 0;
                return true;

            case 0x23: // VK_END
                _caret = _text.Length;
                return true;

            default:
                return false;
        }
    }
}
