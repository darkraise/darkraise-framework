namespace Darkraise.Win32UI.Controls.Tabs.Input;

internal sealed class TabKeyboardController
{
    private const int VK_RETURN = 0x0D;
    private const int VK_SPACE = 0x20;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;
    private const int VK_TAB = 0x09;
    private const int VK_W = 0x57;
    private const int VK_HOME = 0x24;
    private const int VK_END = 0x23;

    private readonly TabControl _control;
    private int _focusIndex = -1;

    public TabKeyboardController(TabControl control)
    {
        _control = control;
        _focusIndex = control.ActiveTabIndex;
    }

    public int FocusIndex => _focusIndex;

    /// <summary>The keys that act on the focused strip rather than on the whole TabControl, whatever the modifiers.</summary>
    public static bool IsHeaderKey(int vkCode) =>
        vkCode is VK_LEFT or VK_RIGHT or VK_UP or VK_DOWN or VK_HOME or VK_END or VK_RETURN or VK_SPACE;

    public void SyncFocusToActive() => _focusIndex = _control.ActiveTabIndex;

    public bool HandleKeyDown(int vkCode, bool ctrl, bool shift)
    {
        // ── Always-on: arrows, manual commit, Home/End ──
        int step = vkCode switch
        {
            VK_RIGHT when _control.Position == TabPosition.Top => +1,
            VK_LEFT when _control.Position == TabPosition.Top => -1,
            VK_DOWN when _control.Position == TabPosition.Left => +1,
            VK_UP when _control.Position == TabPosition.Left => -1,
            _ => 0,
        };

        if (step != 0)
        {
            int target = FindNextEnabled(FocusOrActive(), step);
            if (target < 0)
                return true;

            if (_control.ActivationMode == TabActivationMode.Automatic)
            {
                _control.ActiveTabIndex = target;
                _focusIndex = target;
            }
            else
            {
                _focusIndex = target;
                _control.Invalidate();
            }
            return true;
        }

        if (
            (vkCode == VK_RETURN || vkCode == VK_SPACE)
            && _control.ActivationMode == TabActivationMode.Manual
            && _focusIndex >= 0
            && _focusIndex < _control.Tabs.Count
            && _control.Tabs[_focusIndex].IsEnabled
        )
        {
            _control.ActiveTabIndex = _focusIndex;
            return true;
        }

        if (vkCode == VK_HOME)
        {
            int first = FindFirstEnabled();
            if (first >= 0)
                _control.ActiveTabIndex = first;
            return true;
        }

        if (vkCode == VK_END)
        {
            int last = FindLastEnabled();
            if (last >= 0)
                _control.ActiveTabIndex = last;
            return true;
        }

        // ── Extended shortcuts (gated) ──
        if (!_control.EnableKeyboardShortcuts)
            return false;

        if (ctrl && vkCode == VK_TAB)
        {
            int direction = shift ? -1 : +1;
            int target = FindNextEnabledWrap(_control.ActiveTabIndex, direction);
            if (target >= 0)
                _control.ActiveTabIndex = target;
            return true;
        }

        if (ctrl && vkCode == VK_W)
        {
            if (_control.ActiveTabIndex >= 0 && _control.Tabs[_control.ActiveTabIndex].IsClosable)
            {
                _control.RequestCloseTab(_control.ActiveTabIndex);
            }
            return true;
        }

        if (ctrl && vkCode >= 0x31 && vkCode <= 0x39) // Ctrl+1..9
        {
            int target = vkCode - 0x31;
            if (target < _control.Tabs.Count && _control.Tabs[target].IsEnabled)
                _control.ActiveTabIndex = target;
            return true;
        }

        return false;
    }

    private int FocusOrActive() => _control.ActivationMode == TabActivationMode.Manual ? _focusIndex : _control.ActiveTabIndex;

    private int FindNextEnabled(int from, int step)
    {
        int count = _control.Tabs.Count;
        for (int i = from + step; i >= 0 && i < count; i += step)
        {
            if (_control.Tabs[i].IsEnabled)
                return i;
        }
        return -1;
    }

    private int FindNextEnabledWrap(int from, int step)
    {
        int count = _control.Tabs.Count;
        if (count == 0)
            return -1;
        for (int i = 1; i <= count; i++)
        {
            int idx = ((from + step * i) % count + count) % count;
            if (_control.Tabs[idx].IsEnabled)
                return idx;
        }
        return -1;
    }

    private int FindFirstEnabled()
    {
        for (int i = 0; i < _control.Tabs.Count; i++)
            if (_control.Tabs[i].IsEnabled)
                return i;
        return -1;
    }

    private int FindLastEnabled()
    {
        for (int i = _control.Tabs.Count - 1; i >= 0; i--)
            if (_control.Tabs[i].IsEnabled)
                return i;
        return -1;
    }
}
