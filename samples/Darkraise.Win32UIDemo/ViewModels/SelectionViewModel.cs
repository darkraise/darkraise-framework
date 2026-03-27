using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class SelectionViewModel : DarkraiseScreen
{
    public SelectionViewModel() => DisplayName = "Selection";
}
