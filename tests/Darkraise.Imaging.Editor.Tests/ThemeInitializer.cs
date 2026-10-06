using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Testing;

namespace Darkraise.Imaging.Editor.Tests;

internal static class ThemeInitializer
{
    [ModuleInitializer]
    internal static void Initialize() => EditorTestTheme.Initialize();
}
