using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UIDemo.ViewModels;

/// <summary>
/// Generic host ViewModel for a per-component demo page. The Shell registers
/// one entry per component, and each entry's factory constructs a fresh
/// instance with a populated <see cref="Body"/>.
/// </summary>
[TransientViewModel]
public class ComponentPageViewModel : DarkraiseScreen
{
    public Control? Body { get; set; }
}
