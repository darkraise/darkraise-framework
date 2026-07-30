using Darkraise.Win32UI.Dialogs;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The file dialog's context-menu operations, isolated from the dialog. Minimal and synchronous by
/// design: no batching, no undo, and a part-way failure reports what completed rather than rolling back.
/// </summary>
public class FileBrowserCommandsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drk-fb-" + Guid.NewGuid().ToString("N"));

    public FileBrowserCommandsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // a locked temp file must not fail the run
        }
    }

    private string File_(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Rename_MovesTheFileToTheNewName()
    {
        var path = File_("before.txt");

        var result = FileBrowserCommands.Rename(path, "after.txt");

        Assert.True(result.Success);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(Path.Combine(_dir, "after.txt")));
    }

    [Fact]
    public void Rename_ToAnExistingName_FailsWithoutTouchingEither()
    {
        var source = File_("a.txt", "A");
        File_("b.txt", "B");

        var result = FileBrowserCommands.Rename(source, "b.txt");

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Equal("A", File.ReadAllText(source));
        Assert.Equal("B", File.ReadAllText(Path.Combine(_dir, "b.txt")));
    }

    [Fact]
    public void Rename_WithAnInvalidName_Fails()
    {
        var path = File_("ok.txt");

        var result = FileBrowserCommands.Rename(path, "bad<>name.txt");

        Assert.False(result.Success);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Delete_RemovesEveryPathAndReportsThem()
    {
        var a = File_("a.txt");
        var b = File_("b.txt");

        var result = FileBrowserCommands.Delete([a, b]);

        Assert.True(result.Success);
        Assert.Equal(2, result.Completed.Count);
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
    }

    [Fact]
    public void Delete_RemovesADirectoryAndItsContents()
    {
        var sub = Path.Combine(_dir, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "inner.txt"), "x");

        var result = FileBrowserCommands.Delete([sub]);

        Assert.True(result.Success);
        Assert.False(Directory.Exists(sub));
    }

    [Fact]
    public void Paste_Copy_LeavesTheSourceInPlace()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        var source = File_("doc.txt", "hello");

        var result = FileBrowserCommands.Paste(target, [source], move: false);

        Assert.True(result.Success);
        Assert.True(File.Exists(source));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(target, "doc.txt")));
    }

    [Fact]
    public void Paste_Move_RemovesTheSource()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        var source = File_("doc.txt", "hello");

        var result = FileBrowserCommands.Paste(target, [source], move: true);

        Assert.True(result.Success);
        Assert.False(File.Exists(source));
        Assert.True(File.Exists(Path.Combine(target, "doc.txt")));
    }

    [Fact]
    public void Paste_OntoAnExistingName_FailsAndReportsWhatCompleted()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "clash.txt"), "existing");
        var first = File_("fine.txt", "1");
        var second = File_("clash.txt", "2");

        var result = FileBrowserCommands.Paste(target, [first, second], move: false);

        Assert.False(result.Success);
        Assert.Single(result.Completed); // "fine.txt" landed; the clash stopped the run
        Assert.Equal("existing", File.ReadAllText(Path.Combine(target, "clash.txt")));
    }

    [Fact]
    public void Paste_IntoItsOwnSourceDirectory_IsRejected()
    {
        var source = File_("doc.txt");

        var result = FileBrowserCommands.Paste(_dir, [source], move: true);

        Assert.False(result.Success);
        Assert.True(File.Exists(source));
    }
}
