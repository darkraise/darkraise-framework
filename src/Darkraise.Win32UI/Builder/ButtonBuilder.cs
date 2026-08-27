namespace Darkraise.Win32UI.Builder;

using System.Windows.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="Button"/>.</summary>
public class ButtonBuilder : ViewBuilder<Button, ButtonBuilder>
{
    public ButtonBuilder(string text = "")
        : base(new Button { Text = text }) { }

    /// <summary>Sets the button caption after construction — needed to vary it by breakpoint.</summary>
    public ButtonBuilder Text(string text)
    {
        Control.Text = text;
        return this;
    }

    /// <summary>Sets the visual variant (Primary, Secondary, Outline, Ghost, ...).</summary>
    public ButtonBuilder Variant(ButtonVariant v)
    {
        Control.Variant = v;
        return this;
    }

    /// <summary>Sets the size ramp step (Sm, Md, Lg). Defaults to <see cref="ButtonSize.Md"/>.</summary>
    public ButtonBuilder Size(ButtonSize size)
    {
        Control.Size = size;
        return this;
    }

    /// <summary>Sets the ICommand executed on click.</summary>
    public ButtonBuilder Command(ICommand cmd)
    {
        Control.Command = cmd;
        return this;
    }

    /// <summary>Wraps the action in a RelayCommand executed on click.</summary>
    public ButtonBuilder OnClick(Action action)
    {
        Control.Command = new RelayCommand(action);
        return this;
    }

    /// <summary>Overrides the theme colors with a custom set.</summary>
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
