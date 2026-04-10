namespace Darkraise.Win32UI.Controls.Tabs.Input;

internal sealed class TabKeyboardController
{
    private const int VK_RETURN = 0x0D;
    private const int VK_SPACE = 0x20;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;

    private readonly TabControl _control;
    private int _focusIndex = -1;

    public TabKeyboardController(TabControl control)
    {
        _control = control;
        _focusIndex = control.ActiveTabIndex;
    }

    public int FocusIndex => _focusIndex;

    public void SyncFocusToActive() => _focusIndex = _control.ActiveTabIndex;

    public bool HandleKeyDown(int vkCode, bool ctrl, bool shift)
    {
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
            if (target < 0) return true;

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

        if ((vkCode == VK_RETURN || vkCode == VK_SPACE)
            && _control.ActivationMode == TabActivationMode.Manual
            && _focusIndex >= 0 && _focusIndex < _control.Tabs.Count
            && _control.Tabs[_focusIndex].IsEnabled)
        {
            _control.ActiveTabIndex = _focusIndex;
            return true;
        }

        return false;
    }

    private int FocusOrActive() =>
        _control.ActivationMode == TabActivationMode.Manual ? _focusIndex : _control.ActiveTabIndex;

    private int FindNextEnabled(int from, int step)
    {
        int count = _control.Tabs.Count;
        for (int i = from + step; i >= 0 && i < count; i += step)
        {
            if (_control.Tabs[i].IsEnabled) return i;
        }
        return -1;
    }
}
