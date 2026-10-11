using System.Runtime.CompilerServices;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Editor.Tests;

internal static class WindowsTestBackends
{
    [ModuleInitializer]
    internal static void Register() => TestEngines.Use(WindowsImaging.Codecs, WindowsImaging.Text, WindowsImaging.Fonts);
}
