using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class IconsViewModel : DarkraiseScreen
{
    public IconsViewModel() => DisplayName = "Icons";
}
