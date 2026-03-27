using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class ButtonsViewModel : DarkraiseScreen
{
    public ButtonsViewModel() => DisplayName = "Buttons";
}
