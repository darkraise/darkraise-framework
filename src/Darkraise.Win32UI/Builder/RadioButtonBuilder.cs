namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class RadioButtonBuilder : ViewBuilder<RadioButton, RadioButtonBuilder>
{
    public RadioButtonBuilder(string text = "")
        : base(new RadioButton { Text = text }) { }

    public RadioButtonBuilder GroupName(string g)
    {
        Control.GroupName = g;
        return this;
    }

    public RadioButtonBuilder Selected(bool s = true)
    {
        Control.IsSelected = s;
        return this;
    }

    public RadioButtonBuilder Size(int indicatorSize)
    {
        Control.IndicatorSize = indicatorSize;
        return this;
    }

    public RadioButtonBuilder DotSize(int dotDiameter)
    {
        Control.InnerDotDiameter = dotDiameter;
        return this;
    }

    public RadioButtonBuilder Gap(int gap)
    {
        Control.IndicatorGap = gap;
        return this;
    }
}
