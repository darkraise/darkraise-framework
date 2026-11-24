using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Editor.Tests;

internal static class WindowsTestBackends
{
    [ModuleInitializer]
    internal static void Register() =>
        TestEngines.Use(
            WindowsImaging.Codecs,
            CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build(),
            WindowsImaging.Text,
            WindowsImaging.Fonts
        );
}
