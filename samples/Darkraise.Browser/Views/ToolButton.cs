using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Browser.Views;

/// <summary>A button of an icon alone, with a tooltip that is its name for a screen reader too.</summary>
internal sealed class ToolButton : Button
{
    private readonly Tooltip _tooltip;

    public ToolButton(IconKind icon, string name, string? keys = null)
    {
        Icon = icon;
        Variant = ButtonVariant.Ghost;
        _tooltip = new Tooltip { Target = this, ShowWhenDisabled = true };
        Describe(name, keys);
    }

    /// <summary>What the tooltip says.</summary>
    public string Tip => _tooltip.Text ?? "";

    public void Describe(string name, string? keys = null)
    {
        AutomationName = name;
        _tooltip.Text = keys is null ? name : $"{name} ({keys})";
    }

    protected override void OnDisposing()
    {
        _tooltip.Dispose();
        base.OnDisposing();
    }
}
