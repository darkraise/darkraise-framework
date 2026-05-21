using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class ChartsDataViewModel : DarkraiseScreen
{
    public ChartsDataViewModel() => DisplayName = "Charts & Data Display";
}
