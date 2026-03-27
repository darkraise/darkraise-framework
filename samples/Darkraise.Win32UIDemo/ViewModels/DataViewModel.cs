using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class DataViewModel : DarkraiseScreen
{
    public DataViewModel() => DisplayName = "Data";
}
