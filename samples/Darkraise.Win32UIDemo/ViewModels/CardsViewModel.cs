using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class CardsViewModel : DarkraiseScreen
{
    public CardsViewModel() => DisplayName = "Cards";
}
