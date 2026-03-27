namespace Darkraise.Mvvm;

/// <summary>
/// Abstraction for UI thread marshaling. WPF provides Dispatcher-based impl,
/// Win32UI provides MessageLoop-based impl.
/// </summary>
public interface IUIDispatcher
{
    bool CheckAccess();
    void Invoke(Action action);
    void BeginInvoke(Action action);
    Task InvokeAsync(Func<Task> action);
}
