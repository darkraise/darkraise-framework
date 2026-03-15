using System.Windows;

namespace Darkraise.WpfEx;

/// <summary>
/// Extension methods for DarkraisePropertyChangedBase to resolve services.
/// </summary>
public static class PropertyChangedBaseExtensions
{
    /// <summary>
    /// Resolves a service of type T from the current application's service provider.
    /// </summary>
    /// <typeparam name="T">The service type to resolve.</typeparam>
    /// <param name="_">The property changed base instance (not used).</param>
    /// <returns>The resolved service instance.</returns>
    public static T Resolve<T>(this DarkraisePropertyChangedBase _)
        where T : class
    {
        return Application.Current.Resolve<T>();
    }

    /// <summary>
    /// Resolves a service of the specified type from the current application's service provider.
    /// </summary>
    /// <param name="_">The property changed base instance (not used).</param>
    /// <param name="serviceType">The service type to resolve.</param>
    /// <returns>The resolved service instance.</returns>
    public static object Resolve(this DarkraisePropertyChangedBase _, Type serviceType)
    {
        return Application.Current.Resolve(serviceType);
    }
}
