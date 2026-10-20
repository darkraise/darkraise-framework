using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

[Collection("RealMouse")]
public sealed class UIElementFinderDesktopTests : IDisposable
{
    const string SavePath = @"window ""Save""/push button ""Save""";
    const string SecondSavePath = @"window ""Save""#2/push button ""Save""";
    const string QuotedPath = @"window ""Say \""hi\""\\now""/push button ""Say \""hi\""\\now""";
    const string EditPath = @"window ""File name:""#2/editable text ""File name:""";
    const string HiddenPath = @"window ""Hidden""/push button ""Hidden""";

    readonly MsaaTestWindow _window = new();

    public void Dispose() => _window.Dispose();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    UIElementFinder Finder() => new(new WindowHandle(_window.Handle));

    static (string? Path, nint Window)[] Read(UIElement[] elements)
    {
        var read = elements.Select(element => (Path: element.Path, Window: element.WndContainer.Handle)).ToArray();
        foreach (var element in elements)
            element.Dispose();
        return read;
    }

    [Fact]
    public void Find_ByRoleAndName_GivesTheFirstSaveButtonsPath()
    {
        using var save = Finder().WithRole(ElementRole.PushButton).WithName(MsaaTestWindow.SaveText).Find(Token);
        Assert.NotNull(save);
        Assert.Equal(SavePath, save.Path);
        Assert.Equal(_window.SaveButton, save.WndContainer.Handle);
    }

    [Fact]
    public void FindAll_PushButtons_TellsTheTwoSaveButtonsApart()
    {
        var buttons = Read(Finder().WithRole(ElementRole.PushButton).FindAll(Token));
        Assert.Equal([SavePath, SecondSavePath, QuotedPath], buttons.Select(button => button.Path));
        Assert.Equal(
            [_window.SaveButton, _window.SecondSaveButton, _window.QuotedButton],
            buttons.Select(button => button.Window)
        );
    }

    [Fact]
    public void TheEdit_IsFoundByRoleAndItsLabel()
    {
        using var edit = Finder().WithRole(ElementRole.Text).WithName(MsaaTestWindow.LabelText).Find(Token);
        Assert.NotNull(edit);
        Assert.Equal(EditPath, edit.Path);
        Assert.Equal(_window.Edit, edit.WndContainer.Handle);
    }

    [Fact]
    public void EveryPath_LeadsBackToItsElement()
    {
        var found = Read(Finder().WithRole(ElementRole.PushButton).FindAll(Token))
            .Concat(Read(Finder().WithRole(ElementRole.Text).FindAll(Token)))
            .ToArray();
        Assert.Equal(4, found.Length);
        foreach (var (path, window) in found)
        {
            using var again = Finder().WithPath(path!).Find(Token);
            Assert.NotNull(again);
            Assert.Equal(path, again.Path);
            Assert.Equal(window, again.WndContainer.Handle);
        }
    }

    [Fact]
    public void WithPath_ThenRole_SearchesBelowTheReachedElement()
    {
        using var edit = Finder().WithPath(@"window ""File name:""#2").WithRole(ElementRole.Text).Find(Token);
        Assert.NotNull(edit);
        Assert.Equal(EditPath, edit.Path);
    }

    [Fact]
    public void WithPath_ThatDoesNotResolve_FindsNothing()
    {
        using var none = Finder().WithPath(@"window ""Nope""/push button ""Save""").Find(Token);
        Assert.Null(none);
    }

    [Fact]
    public void VisibleOnly_SkipsTheHiddenButtonUnlessOff()
    {
        using var skipped = Finder().WithName(MsaaTestWindow.HiddenText).Find(Token);
        Assert.Null(skipped);
        using var hidden = Finder()
            .VisibleOnly(false)
            .WithRole(ElementRole.PushButton)
            .WithName(MsaaTestWindow.HiddenText)
            .Find(Token);
        Assert.NotNull(hidden);
        Assert.Equal(HiddenPath, hidden.Path);
        var all = Read(Finder().VisibleOnly(false).WithRole(ElementRole.PushButton).FindAll(Token));
        Assert.Equal(
            [SavePath, SecondSavePath, HiddenPath, QuotedPath],
            all.Select(button => button.Path).Where(path => path is not null && ElementPath.Parse(path)?.Count == 2)
        );
        Assert.Equal(_window.HiddenButton, all.Single(button => button.Path == HiddenPath).Window);
    }

    [Fact]
    public void TheClientRoot_HasTheEmptyPath()
    {
        using var root = Finder().WithRole(ElementRole.Client).Find(Token);
        Assert.NotNull(root);
        Assert.Equal("", root.Path);
        Assert.Equal(MsaaTestWindow.Title, root.Name);
    }
}
