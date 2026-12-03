using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class TogglePatternTests : IDisposable
{
    const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);
    const int UIA_E_INVALIDOPERATION = unchecked((int)0x80131509);
    const int CheckBoxControlType = 50002;
    const int EditControlType = 50004;
    const int ToggleStateOff = 0;
    const int ToggleStateOn = 1;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaElement Open(Control control, string automationId)
    {
        control.AutomationId = automationId;
        _window = new UiaTestWindow("Pattern probe", window => window.Add(control));
        return _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), automationId)!;
    }

    [Fact]
    public void Toggle_FlipsCheckBox()
    {
        var checkBox = new CheckBox
        {
            Text = "Include copies",
            Width = 160,
            Height = 24,
        };
        var changes = new List<bool>();
        checkBox.CheckedChanged += changes.Add;
        var element = Open(checkBox, "copies");

        Assert.Equal(CheckBoxControlType, element.CurrentControlType);
        Assert.Equal(ToggleStateOff, element.ToggleState);

        element.Toggle();

        Assert.True(_window!.Run(() => checkBox.IsChecked));
        Assert.Equal(ToggleStateOn, element.ToggleState);
        Assert.Equal([true], _window.Run(() => changes.ToList()));
    }

    [Fact]
    public void SetValue_ReplacesText()
    {
        var textBox = new TextBox { Width = 200, Height = 28 };
        var changes = new List<string>();
        textBox.TextChanged += changes.Add;
        var element = Open(textBox, "genre");

        Assert.Equal(EditControlType, element.CurrentControlType);
        Assert.False(element.IsValueReadOnly);

        element.SetValue("Tiểu thuyết");

        Assert.Equal("Tiểu thuyết", _window!.Run(() => textBox.Text));
        Assert.Equal("Tiểu thuyết", element.Value);
        Assert.Equal(["Tiểu thuyết"], _window.Run(() => changes.ToList()));
    }

    [Fact]
    public void ReadOnlyTextBox_RefusesSetValue()
    {
        var textBox = new TextBox
        {
            Text = "Fixed",
            IsReadOnly = true,
            Width = 200,
            Height = 28,
        };
        var element = Open(textBox, "fixed");

        Assert.True(element.IsValueReadOnly);
        // UI Automation reads IsReadOnly itself and refuses before it calls the provider.
        var refused = Assert.ThrowsAny<Exception>(() => element.SetValue("Other"));
        Assert.Equal(UIA_E_INVALIDOPERATION, refused.HResult);
        var direct = Assert.ThrowsAny<Exception>(() => ((IValueProvider)textBox.AutomationProvider).SetValue("Other"));

        Assert.Equal(UIA_E_ELEMENTNOTENABLED, direct.HResult);
        Assert.Equal("Fixed", _window!.Run(() => textBox.Text));
    }
}
