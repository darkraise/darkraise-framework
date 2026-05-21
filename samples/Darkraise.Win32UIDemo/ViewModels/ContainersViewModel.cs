using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class ContainersViewModel : DarkraiseScreen
{
    public ContainersViewModel() => DisplayName = "Containers";
}
