namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[CollectionDefinition("AppActivation", DisableParallelization = true)]
public sealed class AppActivationCollectionDefinition;

/// <summary>WM_ACTIVATEAPP also reaches the process-wide popup arbiter, so these run alone and leave the app active.</summary>
[Collection("AppActivation")]
public class WindowAppActivationTests
{
    public WindowAppActivationTests() => ThemeManager.Initialize();

    [Fact]
    public void ActivateApp_RaisesAppActivationChangedWithTheMessagesState()
    {
        var window = new Window { Width = 800, Height = 600 };
        var seen = new List<bool>();
        window.AppActivationChanged += seen.Add;
        try
        {
            window.HandleMessageForTest(NativeConstants.WM_ACTIVATEAPP, IntPtr.Zero, IntPtr.Zero);
            window.HandleMessageForTest(NativeConstants.WM_ACTIVATEAPP, (nint)1, IntPtr.Zero);
        }
        finally
        {
            Window.NotifyAppActivationChanged(true);
        }

        Assert.Equal(new[] { false, true }, seen);
    }
}
