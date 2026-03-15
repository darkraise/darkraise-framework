using System.Reflection;
using System.Windows;

namespace Darkraise.WpfEx;

/// <summary>
/// Generates DataTemplates for ViewModel-View pairs and adds them to Application resources.
/// This enables WPF's built-in ContentControl DataTemplate resolution, so
/// <c>&lt;ContentControl Content="{Binding ActiveItem}" /&gt;</c> automatically displays
/// the correct View for any ViewModel.
/// </summary>
internal static class DataTemplateBinder
{
    /// <summary>
    /// Scans the specified assemblies for ViewModel types and generates DataTemplates
    /// for each one that has a matching View type via <see cref="ViewLocator"/>.
    /// </summary>
    public static void GenerateDataTemplates(IEnumerable<Assembly> assemblies)
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
            return;

        foreach (var assembly in assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).ToArray()!;
            }

            foreach (var vmType in types)
            {
                if (vmType.IsAbstract || vmType.IsInterface || !vmType.Name.EndsWith("ViewModel", StringComparison.Ordinal))
                    continue;

                var viewType = ViewLocator.LocateViewType(vmType);
                if (viewType is null)
                    continue;

                var key = new DataTemplateKey(vmType);
                if (resources.Contains(key))
                    continue;

                var template = new DataTemplate(vmType)
                {
                    VisualTree = new FrameworkElementFactory(viewType)
                };
                template.Seal();
                resources.Add(key, template);
            }
        }
    }
}
