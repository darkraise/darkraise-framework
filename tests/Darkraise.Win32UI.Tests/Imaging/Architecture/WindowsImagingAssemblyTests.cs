using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The Windows half of the engine lives in Darkraise.Win32UI, so the rule that it calls only Windows system
// libraries (D-IM2) is checked against that assembly: every native import, Win32UI's own included, names a
// library Windows ships, never a third-party one.
public sealed class WindowsImagingAssemblyTests
{
    private static readonly Assembly Win32UI = typeof(WindowsImaging).Assembly;

    private static readonly string[] AllowedNativeLibraries =
    [
        "advapi32",
        "combase", // the Windows Runtime functions; in System32 since Windows 8
        "comdlg32",
        "crypt32", // CryptProtectMemory, for the name of Pageant's pipe
        "d2d1",
        "d3d11", // Direct3DRenderer
        "d3dcompiler_47", // Direct3DRenderer's shaders; in System32 since Windows 8.1
        "dbghelp",
        "dwmapi",
        "dwrite",
        "gdi32",
        "gdiplus",
        "imm32",
        "kernel32",
        "mfplat", // MediaFoundationAudioDecoder
        "mfreadwrite", // MediaFoundationAudioDecoder's source reader
        "ole32",
        "oleacc",
        "oleaut32",
        "powrprof",
        "shcore",
        "shell32",
        "shlwapi",
        "uiautomationcore",
        "user32",
        "uxtheme",
        "winmm",
    ];

    [Fact]
    public void CallsOnlyWindowsSystemLibraries()
    {
        const BindingFlags all =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;
        var libraries = Win32UI
            .GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .OfType<string>()
            .Select(v => Path.GetFileNameWithoutExtension(v).ToUpperInvariant())
            .Distinct()
            .ToList();

        Assert.Contains("DWRITE", libraries); // the generated P/Invoke stubs are found, so the check is not vacuous
        Assert.All(libraries, library => Assert.Contains(library, AllowedNativeLibraries.Select(l => l.ToUpperInvariant())));
    }
}
