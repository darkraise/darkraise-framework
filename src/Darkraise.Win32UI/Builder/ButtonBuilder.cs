namespace Darkraise.Win32UI.Builder;

using System.Windows.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class ButtonBuilder : ViewBuilder<Button, ButtonBuilder>
{
    public ButtonBuilder(string text = "")
        : base(new Button { Text = text }) { }

    public ButtonBuilder Variant(ButtonVariant v)
    {
        Control.Variant = v;
        return this;
    }

    public ButtonBuilder Command(ICommand cmd)
    {
        Control.Command = cmd;
        return this;
    }

    public ButtonBuilder OnClick(Action action)
    {
        Control.Command = new RelayCommand(action);
        return this;
    }

    public ButtonBuilder Colors(ColorSet colors)
    {
        Control.CustomColors = colors;
        return this;
    }

    /// <summary>Sets CommandParameter passed to ICommand.Execute.</summary>
    public ButtonBuilder CommandParameter(object? param)
    {
        Control.CommandParameter = param;
        return this;
    }
}
