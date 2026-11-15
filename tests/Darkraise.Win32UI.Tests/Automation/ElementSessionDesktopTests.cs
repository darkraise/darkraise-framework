using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Elements;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection("RealMouse")]
public sealed class ElementSessionDesktopTests : IDisposable
{
    const string HiddenSaveWindow = @"window ""Save""";
    const string SecondSaveWindow = @"window ""Save""#3";
    const string SecondSave = @"window ""Save""#3/push button ""Save""";

    readonly MsaaTestWindow _window = new(hiddenSaveFirst: true);

    public void Dispose() => _window.Dispose();

    [Fact]
    public async Task EveryCall_AnswersThePathThatWithPathReaches()
    {
        AutoPoint point = default;
        PerMonitorV2.Run(() =>
        {
            _ = NativeMethods.GetWindowRect(_window.SecondSaveButton, out var rect);
            point = new AutoRect(rect.Left, rect.Top, rect.Right, rect.Bottom).Center;
        });
        using var session = new ElementSession();

        var found = (await session.LookupAtAsync(point)).Element!;
        var branch = (await session.BranchToAsync(found.Handle))!;
        var children = (await session.ChildrenOfAsync(branch[0].Handle))!;
        var described = (await session.DescribeAsync(found.Handle))!;
        var byPath = (await session.FindAllAsync(_window.Handle, new ElementFindQuery(null, null, false, SecondSave), 1))!;

        Assert.Equal("push button", found.Role);
        Assert.Equal(SecondSave, found.Path);
        Assert.Equal(_window.Handle, found.Window);
        Assert.Equal(["", SecondSaveWindow, SecondSave], branch.Select(element => element.Path));
        Assert.Equal(found.Handle, branch[^1].Handle);
        Assert.Contains(children, element => element.Path == HiddenSaveWindow);
        Assert.Contains(children, element => element.Path == SecondSaveWindow);
        Assert.All(children, element => Assert.Equal(default, element.Rect));
        Assert.Equal(SecondSave, described.Path);
        Assert.Equal(found.Rect, described.Rect);
        Assert.Equal(found.Rect, Assert.Single(byPath).Rect);
    }

    [Fact]
    public async Task EachElement_SaysWhetherItHasChildren()
    {
        using var session = new ElementSession();

        var query = new ElementFindQuery(null, null, false, SecondSave);
        var button = Assert.Single((await session.FindAllAsync(_window.Handle, query, 1))!);
        var branch = (await session.BranchToAsync(button.Handle))!;
        var children = (await session.ChildrenOfAsync(branch[0].Handle))!;

        Assert.False(button.HasChildren);
        Assert.Equal([true, true, false], branch.Select(element => element.HasChildren));
        Assert.True(children.Single(element => element.Path == SecondSaveWindow).HasChildren);
    }

    [Fact]
    public async Task BranchTo_AnElementWhoseWindowIsGone_AnswersNull()
    {
        using var session = new ElementSession();
        var query = new ElementFindQuery(null, null, false, SecondSave);
        var button = Assert.Single((await session.FindAllAsync(_window.Handle, query, 1))!);

        _window.Dispose();

        Assert.Null(await session.BranchToAsync(button.Handle));
    }
}
