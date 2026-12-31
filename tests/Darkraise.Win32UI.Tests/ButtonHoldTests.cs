using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class ButtonHoldTests : IDisposable
{
    private readonly Button _button;
    private int _held;
    private int _clicks;

    public ButtonHoldTests()
    {
        ThemeManager.Initialize();
        _button = new Button();
        _button.Held += () => _held++;
        _button.Click += () => _clicks++;
    }

    public void Dispose() => _button.Dispose();

    private void Tick(float ms) => ((IFrameTickable)_button).OnFrameTick(ms);

    [Fact]
    public void AHeldPressIsNoClick()
    {
        _button.OnMouseDown(MouseButton.Left, 1, 1);
        Tick(10_000);
        Tick(499);
        Assert.Equal(0, _held);
        Tick(1);
        Tick(1000);
        Assert.Equal(1, _held);
        _button.OnMouseUp(MouseButton.Left, 1, 1);
        _button.OnClick();
        Assert.Equal(0, _clicks);

        _button.OnMouseDown(MouseButton.Left, 1, 1);
        Tick(16);
        Tick(100);
        _button.OnMouseUp(MouseButton.Left, 1, 1);
        _button.OnClick();
        Tick(1000);
        Assert.Equal((1, 1), (_held, _clicks));
    }

    [Fact]
    public void OnlyTheLeftButtonOnAnEnabledButtonHolds()
    {
        _button.OnMouseDown(MouseButton.Right, 1, 1);
        Tick(16);
        Tick(1000);
        _button.Enabled = false;
        _button.OnMouseDown(MouseButton.Left, 1, 1);
        Tick(16);
        Tick(1000);
        Assert.Equal(0, _held);
    }

    [Fact]
    public void ARightClickOpensTheMenuOfTheButton()
    {
        _button.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 40, 20));
        var menu = new ContextMenu { HwndFreeOpenForTest = true, PointerPositionForTest = () => (3, 4) };
        menu.Items.Add(new MenuItem { Text = "Earlier" });
        _button.ContextMenu = menu;

        _button.OnMouseDown(MouseButton.Right, 1, 1);
        _button.OnMouseUp(MouseButton.Right, 60, 1);
        Assert.Null(menu.PopupForTest);
        _button.OnMouseDown(MouseButton.Right, 1, 1);
        Assert.Null(menu.PopupForTest);
        _button.OnMouseUp(MouseButton.Right, 1, 1);

        Assert.NotNull(menu.PopupForTest);
        Assert.Equal(((3, 4), 0), (menu.OpenedAtForTest, _clicks));
    }
}
