using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class StatusIndicatorsViewModel : DarkraiseScreen
{
    public StatusIndicatorsViewModel() => DisplayName = "Status & Indicators";
}
