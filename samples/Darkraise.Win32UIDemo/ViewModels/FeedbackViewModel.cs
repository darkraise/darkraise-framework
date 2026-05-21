using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class FeedbackViewModel : DarkraiseScreen
{
    public FeedbackViewModel() => DisplayName = "Feedback";
}
