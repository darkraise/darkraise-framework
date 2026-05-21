using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class UtilitiesViewModel : DarkraiseScreen
{
    public UtilitiesViewModel() => DisplayName = "Utilities";
}
