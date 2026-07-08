namespace Darkraise.Win32UI.Registration;

using Darkraise.DependencyInjection;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;

public static class Win32UIRegistration
{
    /// <summary>
    /// Registers Win32UI framework services: <see cref="IUIDispatcher"/>, <see cref="IApplicationContext"/>
    /// and a default <see cref="IDialogService"/>. Idempotent — existing registrations
    /// (e.g. a consumer-supplied <see cref="IDialogService"/>) are preserved.
    /// </summary>
    public static IServiceRegistry AddWin32UI(this IServiceRegistry registry)
    {
        if (!registry.IsRegistered(typeof(IUIDispatcher)))
            registry.AddSingleton<IUIDispatcher>(_ => new Win32UIDispatcher());

        if (!registry.IsRegistered(typeof(IApplicationContext)))
            registry.AddSingleton<IApplicationContext>(r => new Win32UIApplicationContext(r));

        if (!registry.IsRegistered(typeof(IDialogService)))
            registry.AddSingleton<IDialogService>(_ => new Dialogs.DialogService());

        return registry;
    }
}
