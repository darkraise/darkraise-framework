using System.Runtime.InteropServices;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class InvokePatternTests : IDisposable
{
    const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);
    const int ButtonControlType = 50000;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;
    Button _button = null!;
    int _clicks;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaElement Open(bool enabled)
    {
        _window = new UiaTestWindow(
            "Invoke probe",
            window =>
            {
                _button = View.Button("Count").AutomationId("count").Enabled(enabled).Width(80).Height(28).Build();
                _button.Click += () => _clicks++;
                window.Add(_button);
            }
        );
        return _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "count")!;
    }

    [Fact]
    public void Invoke_RunsClickOnce()
    {
        var button = Open(enabled: true);

        Assert.Equal(ButtonControlType, button.CurrentControlType);
        Assert.True(button.Supports(UiaIds.InvokePattern));
        button.Invoke();

        // The click is queued on the window's thread, so a call that runs there afterwards sees it.
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _clicks) > 0, TimeSpan.FromSeconds(5)));
        Assert.Equal(1, _window!.Run(() => _clicks));
    }

    [Fact]
    public void DisabledButton_InvokeRefused()
    {
        var button = Open(enabled: false);

        var exception = Assert.Throws<COMException>(button.Invoke);

        Assert.Equal(UIA_E_ELEMENTNOTENABLED, exception.HResult);
        Assert.Equal(0, _window!.Run(() => _clicks));
    }
}
