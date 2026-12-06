namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Vertical group of <see cref="RadioButton"/>s sharing a single
/// selection — mirrors the web template's <c>&lt;RadioGroup&gt;</c>.
/// </summary>
/// <remarks>
/// selection.md: the group is ONE tab stop with roving focus, not a stack of individually
/// focusable radios. Every option this class constructs via <see cref="AddOption"/> is
/// <c>Focusable = false</c>; the group itself is the tab stop and tracks which option is the
/// current roving-focus target. A <see cref="RadioButton"/> created directly by a caller (the
/// standalone/<see cref="RadioButton.GroupName"/> pattern) is untouched by this and keeps its own
/// individual focusability — this restructure only affects buttons this class builds.
/// </remarks>
public class RadioGroup : Panel
{
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;

    private readonly List<(RadioButton Button, string Value)> _options = [];
    private int _focusIndex = -1;

    public RadioGroup()
    {
        Padding = Padding.Zero;
        Layout = new StackLayout(Orientation.Vertical, ThemeTokens.FormLabelGap);
        // Not a Tab stop until it has an option: an empty group has no height, so focus there would vanish.
        Focusable = false;
        // The router's same-control reconcile flips IsFocusVisible without a focus event.
        FocusVisibleChanged += SyncFocusRing;
    }

    public string SelectedValue { get; private set; } = "";
    public event System.Action<string>? SelectionChanged;

    private bool _isReadOnly;

    /// <summary>The group keeps its look and focus but ignores clicks and keys, mirroring
    /// <see cref="CheckBox.IsReadOnly"/>.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            foreach (var (btn, _) in _options)
                btn.GroupReadOnly = value;
        }
    }

    /// <summary>Shows <paramref name="value"/> as the selection without raising
    /// <see cref="SelectionChanged"/>: the caller is displaying stored state, not the user choosing.</summary>
    public RadioGroup Select(string value)
    {
        SelectedValue = "";
        for (int i = 0; i < _options.Count; i++)
        {
            bool selected = _options[i].Value == value;
            if (selected)
            {
                SelectedValue = value;
                _focusIndex = i;
            }
            if (_options[i].Button.IsSelected != selected)
                _options[i].Button.IsSelected = selected;
        }
        SyncFocusRing();
        return this;
    }

    private bool _hasError;

    /// <summary>
    /// selection.md RadioGroup Invalid row: all unselected indicators take a <c>Destructive</c>
    /// stroke; clears the moment a selection is made. The 12px message + 16px icon below the group
    /// render in the wrapping <see cref="Field"/>, never inside the group.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            foreach (var (btn, _) in _options)
                btn.GroupInvalid = value;
        }
    }

    /// <summary>
    /// Append a labelled option. The first <c>AddOption</c> call with
    /// <paramref name="value"/> matching <see cref="SelectedValue"/>
    /// pre-checks that button and becomes the group's initial roving-focus target; with no
    /// preselected option, the first enabled option takes that role instead.
    /// </summary>
    public RadioGroup AddOption(string label, string value)
    {
        var btn = new RadioButton { Text = label, Focusable = false };
        bool isPreselected = value == SelectedValue;
        btn.IsSelected = isPreselected;
        btn.GroupInvalid = _hasError; // options added while invalid inherit the stroke
        btn.GroupReadOnly = _isReadOnly;

        int index = _options.Count;
        if (index == 0)
            Focusable = true;
        _options.Add((btn, value));
        // RadioButton.OnClick() doesn't call base.OnClick() (it owns GroupName-based sibling
        // deselection instead), so the base Click event never fires for it — SelectedChanged does.
        btn.SelectedChanged += selected =>
        {
            if (selected)
                SelectByMouse(index);
        };
        Add(btn);

        if (isPreselected)
            _focusIndex = index;
        else if (_focusIndex < 0 && btn.Enabled)
            _focusIndex = index;

        return this;
    }

    private void SelectByMouse(int index)
    {
        CommitSelection(index);
        _focusIndex = index;
        // SetFocus reconciles IsFocusVisible to false (mouse — no ring) even when the group is
        // already the focused control; SyncFocusRing after it propagates the cleared flag to the
        // roving option's indicator ring.
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: false);
        SyncFocusRing();
    }

    private void CommitSelection(int index)
    {
        var (_, value) = _options[index];
        SelectedValue = value;
        for (int i = 0; i < _options.Count; i++)
        {
            var opt = _options[i].Button;
            bool selected = i == index;
            if (opt.IsSelected != selected)
                opt.IsSelected = selected;
        }
        // "Clears the moment a selection is made" — before the event, so a SelectionChanged
        // handler that re-validates and re-sets HasError is not clobbered.
        HasError = false;
        SelectionChanged?.Invoke(value);
    }

    private void MoveFocusAndSelect(int index)
    {
        _focusIndex = index;
        SyncFocusRing();
        CommitSelection(index);
    }

    /// <summary>
    /// The focused option renders its focus ring only while the group itself has keyboard focus —
    /// selection.md: "Halo on the focused option's indicator only — never a ring around the whole
    /// group."
    /// </summary>
    private void SyncFocusRing()
    {
        for (int i = 0; i < _options.Count; i++)
        {
            var btn = _options[i].Button;
            bool visible = IsFocusVisible && i == _focusIndex;
            if (btn.IsFocusVisible != visible)
                btn.IsFocusVisible = visible;
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        SyncFocusRing();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        SyncFocusRing();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_isReadOnly)
            return false;
        if (_options.Count == 0)
            return base.OnKeyDown(keyCode);

        int delta = keyCode switch
        {
            VkDown or VkRight => 1,
            VkUp or VkLeft => -1,
            _ => 0,
        };

        if (delta != 0)
        {
            int next = RovingIndex.Move(_options.Count, _focusIndex, delta, wrap: true, i => _options[i].Button.Enabled);
            if (next >= 0)
                MoveFocusAndSelect(next);
            return true;
        }

        if (keyCode == VkHome)
        {
            int first = RovingIndex.First(_options.Count, i => _options[i].Button.Enabled);
            if (first >= 0)
                MoveFocusAndSelect(first);
            return true;
        }

        if (keyCode == VkEnd)
        {
            int last = RovingIndex.Last(_options.Count, i => _options[i].Button.Enabled);
            if (last >= 0)
                MoveFocusAndSelect(last);
            return true;
        }

        if (keyCode == VkSpace)
        {
            if (_focusIndex >= 0 && _focusIndex < _options.Count && _options[_focusIndex].Button.Enabled)
                CommitSelection(_focusIndex);
            return true;
        }

        return base.OnKeyDown(keyCode);
    }
}
