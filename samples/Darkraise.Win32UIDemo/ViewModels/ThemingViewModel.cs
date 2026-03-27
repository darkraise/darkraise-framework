using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class ThemingViewModel : DarkraiseScreen
{
    public ThemingViewModel() => DisplayName = "Theming";
}
