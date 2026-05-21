using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class LayoutPrimitivesViewModel : DarkraiseScreen
{
    public LayoutPrimitivesViewModel() => DisplayName = "Layout Primitives";
}
