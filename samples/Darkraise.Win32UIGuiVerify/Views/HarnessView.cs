namespace Darkraise.Win32UIGuiVerify.Views;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIGuiVerify.ViewModels;

/// <summary>
/// An intentionally empty root view: a bare host surface painted in the theme background. Checks
/// mount the control under test into the window themselves, so any decoration here would only add
/// pixels that could be mistaken for the control's own.
/// </summary>
public sealed class HarnessView : ViewBase<HarnessViewModel>
{
    protected override Control BuildView(HarnessViewModel vm) => new Panel();
}
