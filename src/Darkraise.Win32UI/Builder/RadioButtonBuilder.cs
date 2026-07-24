namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="RadioButton"/>.</summary>
public class RadioButtonBuilder : ViewBuilder<RadioButton, RadioButtonBuilder>
{
    public RadioButtonBuilder(string text = "")
        : base(new RadioButton { Text = text }) { }

    /// <summary>Sets the mutual-exclusion group; buttons sharing a name deselect each other.</summary>
    public RadioButtonBuilder GroupName(string g)
    {
        Control.GroupName = g;
        return this;
    }

    /// <summary>Sets the initial selection state.</summary>
    public RadioButtonBuilder Selected(bool s = true)
    {
        Control.IsSelected = s;
        return this;
    }

    /// <summary>Sets the outer indicator circle size in pixels. Wins over the <see cref="Size(ControlSize)"/> ramp.</summary>
    public RadioButtonBuilder Size(int indicatorSize)
    {
        Control.IndicatorSize = indicatorSize;
        return this;
    }

    /// <summary>Sets the size ramp step (Sm, Md, Lg). Defaults to <see cref="ControlSize.Md"/>.</summary>
    public RadioButtonBuilder Size(ControlSize size)
    {
        Control.Size = size;
        return this;
    }

    /// <summary>Sets the inner dot diameter in pixels.</summary>
    public RadioButtonBuilder DotSize(int dotDiameter)
    {
        Control.InnerDotDiameter = dotDiameter;
        return this;
    }

    /// <summary>Sets the gap between the indicator and the label.</summary>
    public RadioButtonBuilder Gap(int gap)
    {
        Control.IndicatorGap = gap;
        return this;
    }
}
