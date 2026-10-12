namespace Darkraise.Win32UI.Tests.Generators;

using Darkraise.Mvvm;

public sealed class CompiledLoginViewModel : DarkraiseScreen
{
    private string _userName = "";
    private bool _remember;

    public object? Received { get; set; }

    public string UserName
    {
        get => _userName;
        set => Set(ref _userName, value);
    }

    public bool Remember
    {
        get => _remember;
        set => Set(ref _remember, value);
    }

    public bool CanSignIn { get; set; } = true;

    private RelayCommand<object?>? _signIn;
    public RelayCommand<object?> SignInCommand => _signIn ??= new RelayCommand<object?>(p => Received = p, _ => CanSignIn);
}
