using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Win32UI.Mvvm;

internal static class LoadableTypes
{
    /// <summary>
    /// Returns the loadable types of the assembly, skipping types that failed to load
    /// instead of letting <see cref="Assembly.GetTypes"/>'s partial failure kill startup.
    /// </summary>
    [RequiresUnreferencedCode("Scans assembly types via reflection.")]
    public static Type[] GetLoadableTypes(this Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).ToArray()!;
        }
    }
}
