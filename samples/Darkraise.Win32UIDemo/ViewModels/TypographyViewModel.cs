using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class TypographyViewModel : DarkraiseScreen
{
    public TypographyViewModel() => DisplayName = "Typography";
}
