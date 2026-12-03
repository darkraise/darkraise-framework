using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class WindowProviderTests : IDisposable
{
    const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    const int RPC_E_SERVER_DIED_DNE = unchecked((int)0x80010012);

    readonly UiaTestClient _client = new();
    readonly UiaTestWindow _window = new("Provider probe");

    public void Dispose()
    {
        _window.Dispose();
        _client.Dispose();
    }

    [Fact]
    public void Root_ReportsDarkraiseFramework()
    {
        var root = _client.ElementFromHandle(_window.Handle);

        Assert.Equal("Darkraise", root.CurrentFrameworkId);
        Assert.Equal("Provider probe", root.CurrentName);
    }

    [Fact]
    public void OtherObjectIds_StillReachDefWindowProc()
    {
        _ = _client.ElementFromHandle(_window.Handle).CurrentName;

        var hr = NativeMethods.AccessibleObjectFromWindow(
            _window.Handle,
            unchecked((uint)NativeConstants.OBJID_CLIENT),
            NativeMethods.IID_IAccessible,
            out var accessible
        );

        Assert.True(hr >= 0, $"AccessibleObjectFromWindow returned 0x{hr:X8}.");
        Assert.NotEqual(0, accessible);
        Marshal.Release(accessible);
    }

    [Fact]
    public void ProviderCalls_RunOnUiThread()
    {
        var threads = new ConcurrentQueue<uint>();
        UiThreadInvoker.CallObservedForTest = threads.Enqueue;
        try
        {
            var root = _client.ElementFromHandle(_window.Handle);
            Assert.Equal("Darkraise", root.CurrentFrameworkId);
            Assert.Equal("Provider probe", root.CurrentName);
        }
        finally
        {
            UiThreadInvoker.CallObservedForTest = null;
        }

        Assert.NotEmpty(threads);
        Assert.All(threads, thread => Assert.Equal(_window.UiThreadId, thread));
    }

    [Fact]
    public void DestroyedWindow_ElementNotAvailable()
    {
        var root = _client.ElementFromHandle(_window.Handle);
        Assert.Equal("Provider probe", root.CurrentName);
        var provider = _window.Window.AutomationRootForTest!;

        _window.Destroy();

        var direct = Assert.ThrowsAny<Exception>(() => provider.GetPropertyValue(UiaProviderIds.NameProperty));
        Assert.Equal(UIA_E_ELEMENTNOTAVAILABLE, direct.HResult);
        // An in-process client reaches UI Automation's server side for the window first, and with the window gone that
        // answers RPC_E_SERVER_DIED_DNE before the provider is asked; out of process the provider's answer comes back.
        var exception = Assert.Throws<COMException>(() => root.CurrentName);
        Assert.Contains(exception.HResult, new[] { UIA_E_ELEMENTNOTAVAILABLE, RPC_E_SERVER_DIED_DNE });
    }
}
