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

    [Fact]
    public void FindAll_StopsTheWalkAtTheLimit()
    {
        var visits = new List<string>();
        var root = new FakeAccessible("root", ElementRole.Client) { Visits = visits };
        for (var group = 0; group < 100; group++)
        {
            var parent = new FakeAccessible($"group{group}", ElementRole.Grouping) { Visits = visits };
            for (var button = 0; button < 99; button++)
                parent.Add(new FakeAccessible(MsaaTestWindow.SaveText) { Visits = visits });
            root.Add(parent);
        }
        const int ancestorsPassed = 2;

        var found = new UIElementFinder(WindowHandle.Null)
            .WithRole(ElementRole.PushButton)
            .WithName(MsaaTestWindow.SaveText)
            .FindAllFrom(root.ToElement(), CancellationToken.None, limit: 5);
        try
        {
            Assert.Equal(10_001, root.SelfAndDescendants.Count());
            Assert.Equal(5, found.Length);
            Assert.True(visits.Count <= 5 + ancestorsPassed, $"visited {visits.Count}: {string.Join(", ", visits)}");
        }
        finally
        {
            foreach (var element in found)
                element.Dispose();
        }
    }

    [Fact]
    public void FindAll_RejectsANonPositiveLimit() => Assert.Throws<ArgumentOutOfRangeException>(() => Saves().FindAll(0));
}
