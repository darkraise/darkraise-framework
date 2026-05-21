using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class PickersViewModel : DarkraiseScreen
{
    public PickersViewModel() => DisplayName = "Pickers";
}
