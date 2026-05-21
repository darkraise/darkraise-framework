using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class PageChromeViewModel : DarkraiseScreen
{
    public PageChromeViewModel() => DisplayName = "Page Chrome";
}
