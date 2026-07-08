using Darkraise.Mvvm;

namespace Darkraise.Win32UIDemo.ViewModels;

public class DruiDemoViewModel : DarkraiseScreen
{
    private string _userName = string.Empty;
    private bool _rememberMe;

    public DruiDemoViewModel()
    {
        DisplayName = "Drui Demo";
        SignInCommand = new RelayCommand(() => DisplayName = $"Signed in as {UserName}");
    }

    public string UserName
    {
        get => _userName;
        set => Set(ref _userName, value);
    }

    public bool RememberMe
    {
        get => _rememberMe;
        set => Set(ref _rememberMe, value);
    }

    public RelayCommand SignInCommand { get; }
}
