using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class TogglesViewModel : DarkraiseScreen
{
    public TogglesViewModel() => DisplayName = "Toggles";
}
