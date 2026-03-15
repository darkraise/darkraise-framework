using System.Windows;
using Darkraise.DependencyInjection;

namespace Darkraise.WpfEx;

/// <summary>
/// Extension methods for WPF Application to resolve services from DI.
/// </summary>
public static class ApplicationExtensions
{
    /// <summary>
    /// Resolves a required service of type T from the application's service container.
    /// </summary>
    /// <typeparam name="T">The service type to resolve.</typeparam>
    /// <param name="application">The WPF application.</param>
    /// <returns>The resolved service instance.</returns>
    public static T Resolve<T>(this Application application)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(application);

        return application is DarkraiseApplication darkraiseApp
            ? darkraiseApp.Container.GetRequiredService<T>()
            : throw new NotSupportedException(
                "Application must be a DarkraiseApplication in order to resolve services"
            );
    }

    /// <summary>
    /// Resolves a required service of the specified type from the application's service container.
    /// </summary>
    /// <param name="application">The WPF application.</param>
    /// <param name="serviceType">The service type to resolve.</param>
    /// <returns>The resolved service instance.</returns>
    public static object Resolve(this Application application, Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(application);

        return application is DarkraiseApplication darkraiseApp
            ? darkraiseApp.Container.GetRequiredService(serviceType)
            : throw new NotSupportedException(
                "Application must be a DarkraiseApplication in order to resolve services"
            );
    }

    /// <summary>
    /// Resolves a keyed service of type T from the application's service container.
    /// </summary>
    /// <remarks>
    /// Note: Core DI does not support keyed services. This method always throws NotSupportedException.
    /// </remarks>
    /// <typeparam name="T">The service type to resolve.</typeparam>
    /// <param name="application">The WPF application.</param>
    /// <param name="key">The service key.</param>
    /// <returns>Never returns - always throws.</returns>
    public static T Resolve<T>(this Application application, string key)
        where T : class
    {
        throw new NotSupportedException("Keyed/named services are not supported in core DI");
    }

    /// <summary>
    /// Resolves a keyed service of the specified type from the application's service container.
    /// </summary>
    /// <remarks>
    /// Note: Core DI does not support keyed services. This method always throws NotSupportedException.
    /// </remarks>
    /// <param name="application">The WPF application.</param>
    /// <param name="serviceType">The service type to resolve.</param>
    /// <param name="key">The service key.</param>
    /// <returns>Never returns - always throws.</returns>
    public static object Resolve(this Application application, Type serviceType, string key)
    {
        throw new NotSupportedException("Keyed/named services are not supported in core DI");
    }
}
