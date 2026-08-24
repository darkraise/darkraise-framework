using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Extensions;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.WpfEx;

/// <summary>
/// Detects and scans ViewModels from assemblies.
/// </summary>
internal static class ViewModelDetector
{
    /// <summary>
    /// Scans assemblies for classes ending in "ViewModel" and creates registrations.
    /// </summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <returns>Enumerable of ViewModel registrations.</returns>
    public static IEnumerable<ViewModelRegistration> ScanViewModels(IEnumerable<Assembly> assemblies)
    {
        var allViewModels = assemblies
            .SelectMany(assembly =>
                assembly
                    .GetLoadableTypes()
                    .Where(type => type.Name.EndsWith("ViewModel") && !type.IsAbstract && !type.IsInterface)
            )
            .Select(CreateRegistrationModel);

        return allViewModels;
    }

    private static ViewModelRegistration CreateRegistrationModel(Type viewModelType)
    {
        var attribute = viewModelType.GetCustomAttribute<ViewModelAttribute>();

        return new ViewModelRegistration(viewModelType)
        {
            ServiceLifetime = attribute?.Lifetime ?? ServiceLifetime.Transient,
            IsRoot = attribute?.IsRoot ?? false,
        };
    }
}
