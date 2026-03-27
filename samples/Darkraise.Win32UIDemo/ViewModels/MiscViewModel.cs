using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class MiscViewModel : DarkraiseScreen
{
    public MiscViewModel() => DisplayName = "Misc";
}
