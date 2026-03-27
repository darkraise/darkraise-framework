namespace Darkraise.Win32UI.Registration;

using Darkraise.DependencyInjection;

public static class Win32UIRegistration
{
    /// <summary>
    /// Registers Win32UI framework services.
    /// </summary>
    public static IServiceRegistry AddWin32UI(this IServiceRegistry registry)
    {
        // Future: register framework-level services
        return registry;
    }
}
