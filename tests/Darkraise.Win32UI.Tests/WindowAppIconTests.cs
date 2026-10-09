namespace Darkraise.Win32UI.Tests;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WindowAppIconTests
{
    public WindowAppIconTests() => ThemeManager.Initialize();

    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    [Fact]
    public void SetAppIcon_FromFile_BuildsHandles_AndClearDestroysThem()
    {
        var path = Path.Combine(Path.GetTempPath(), "winicon-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, OnePixelPng);
        var window = new Window(); // not shown — Handle is zero; handles still build
        try
        {
            window.SetAppIcon(AppIcon.FromFile(path));
            Assert.NotEqual(IntPtr.Zero, window.AppIconBigHandle);
            Assert.NotEqual(IntPtr.Zero, window.AppIconSmallHandle);

            window.SetAppIcon(null); // clears + destroys
            Assert.Equal(IntPtr.Zero, window.AppIconBigHandle);
            Assert.Equal(IntPtr.Zero, window.AppIconSmallHandle);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
