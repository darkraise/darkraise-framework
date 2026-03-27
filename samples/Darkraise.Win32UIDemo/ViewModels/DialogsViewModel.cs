using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class DialogsViewModel : DarkraiseScreen
{
    public DialogsViewModel() => DisplayName = "Dialogs";

    public IDialogService DialogService => Resolve<IDialogService>();
}
