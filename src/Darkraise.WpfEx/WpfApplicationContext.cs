using System.Windows;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx;

/// <summary>
/// WPF implementation of <see cref="IApplicationContext"/> that resolves services
/// from the <see cref="ServiceContainer"/> and delegates to the WPF Dispatcher.
/// </summary>
internal sealed class WpfApplicationContext(ServiceContainer container) : IApplicationContext
{
    public T Resolve<T>()
        where T : class => container.GetRequiredService<T>();

    public object Resolve(Type serviceType) => container.GetRequiredService(serviceType);

    public IUIDispatcher Dispatcher { get; } = new WpfDispatcher();
}

/// <summary>
/// WPF implementation of <see cref="IUIDispatcher"/> backed by <see cref="System.Windows.Threading.Dispatcher"/>.
/// </summary>
internal sealed class WpfDispatcher : IUIDispatcher
{
    public bool CheckAccess() => Application.Current?.Dispatcher.CheckAccess() ?? true;

    public void Invoke(Action action) => Application.Current?.Dispatcher.Invoke(action);

    public void BeginInvoke(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    public async Task InvokeAsync(Func<Task> action)
    {
        if (Application.Current?.Dispatcher is { } disp)
        {
            // Awaiting InvokeAsync alone completes as soon as the delegate RETURNS its task,
            // not when that task finishes — so the caller resumed early and any later fault
            // went unobserved. Unwrap to await the work itself.
            await disp.InvokeAsync(action).Task.Unwrap();
        }
        else
        {
            await action();
        }
    }
}
