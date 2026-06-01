namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Two-state visual swap — mirrors the web template's <c>&lt;Swap&gt;</c>.
/// Renders either <see cref="OnContent"/> or <see cref="OffContent"/>
/// depending on <see cref="IsOn"/>. Clicking toggles state. Useful for
/// theme-mode toggles (sun/moon) and play/pause buttons.
/// </summary>
public class Swap : ContainerControl
{
    public Swap()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    private Control? _on;
    private Control? _off;
    private bool _isOn;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;
            if (_on is not null)
                _on.Visible = value;
            if (_off is not null)
                _off.Visible = !value;
            Invalidate();
        }
    }

    public Control? OnContent
    {
        get => _on;
        set
        {
            if (_on is not null)
                Remove(_on);
            _on = value;
            if (value is not null)
            {
                value.Visible = _isOn;
                Add(value);
            }
        }
    }

    public Control? OffContent
    {
        get => _off;
        set
        {
            if (_off is not null)
                Remove(_off);
            _off = value;
            if (value is not null)
            {
                value.Visible = !_isOn;
                Add(value);
            }
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnClick()
    {
        base.OnClick();
        IsOn = !_isOn;
    }
}
