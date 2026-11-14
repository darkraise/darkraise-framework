using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Elements;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection("RealMouse")]
public sealed class UIElementFinderLimitTests : IDisposable
{
    readonly MsaaTestWindow _window = new(hiddenSaveFirst: true);

    public void Dispose() => _window.Dispose();

    UIElementFinder Saves() =>
        new UIElementFinder(new WindowHandle(_window.Handle))
            .VisibleOnly(false)
            .WithRole(ElementRole.PushButton)
            .WithName(MsaaTestWindow.SaveText);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(50, 3)]
    public void FindAll_StopsAtTheLimit(int limit, int expected) =>
        PerMonitorV2.Run(() =>
        {
            var found = Saves().FindAll(limit);
            try
            {
                Assert.Equal(expected, found.Length);
            }
            finally
            {
                foreach (var element in found)
                    element.Dispose();
            }
        });

    [Fact]
    public void FindAll_RejectsANonPositiveLimit() => Assert.Throws<ArgumentOutOfRangeException>(() => Saves().FindAll(0));
}
