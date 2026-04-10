using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class TabsViewModel : DarkraiseScreen
{
    public TabsViewModel() => DisplayName = "Tabs";
}
