namespace Darkraise.Mvvm;

/// <summary>
/// Abstraction for application-level service resolution.
/// Replaces direct dependency on WPF Application.Current.
/// </summary>
public interface IApplicationContext
{
    T Resolve<T>()
        where T : class;
    object Resolve(Type serviceType);
    IUIDispatcher Dispatcher { get; }
}
