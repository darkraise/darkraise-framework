namespace Darkraise.Win32UI.Mvvm;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;

internal static class AppShellRegistration
{
    [RequiresUnreferencedCode("Scans the app assembly for AppShellViewModel subclasses.")]
    public static void RegisterFrameworkShellViews(params Assembly[] appAssemblies)
    {
        DataTemplateBinder.Register(typeof(ShellContentPage), typeof(ShellContentPageView));

        foreach (var assembly in appAssemblies)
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

            foreach (var t in types)
            {
                if (t.IsAbstract || t.IsInterface)
                    continue;
                if (typeof(AppShellViewModel).IsAssignableFrom(t) && DataTemplateBinder.GetViewType(t) is null)
                    DataTemplateBinder.Register(t, typeof(AppShellView));
            }
        }
    }
}
