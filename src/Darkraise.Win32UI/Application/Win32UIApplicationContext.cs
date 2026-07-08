namespace Darkraise.Win32UI.Application;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Core;

internal sealed class Win32UIApplicationContext(IServiceResolver resolver) : IApplicationContext
{
    public T Resolve<T>()
        where T : class => resolver.GetRequiredService<T>();

    public object Resolve(Type serviceType) => resolver.GetRequiredService(serviceType);

    public IUIDispatcher Dispatcher => resolver.GetRequiredService<IUIDispatcher>();
}

internal sealed class Win32UIDispatcher : IUIDispatcher
{
    public bool CheckAccess() => MessageLoop.CheckAccess();

    public void Invoke(Action action) => MessageLoop.Invoke(action);

    public void BeginInvoke(Action action) => MessageLoop.BeginInvoke(action);

    public Task InvokeAsync(Func<Task> action)
    {
        if (CheckAccess())
            return action();

        var tcs = new TaskCompletionSource();
        BeginInvoke(async () =>
        {
            try
            {
                await action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }
}
