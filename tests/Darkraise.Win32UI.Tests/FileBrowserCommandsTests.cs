using System.Diagnostics;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.Win32UI.Dialogs;

namespace Darkraise.Win32UI.Tests;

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
        GC.SuppressFinalize(this);
    }

    private string File_(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Creates a real NTFS directory junction at <paramref name="link"/> pointing at
    /// <paramref name="target"/> — junctions (unlike symbolic links) need no elevation or Developer
    /// Mode, so this runs unattended in any environment. <c>mklink /J</c> is cmd's own builtin; there
    /// is no .NET API for junctions specifically (<see cref="Directory.CreateSymbolicLink(string, string)"/>
    /// creates a different reparse point kind).</summary>
    private static void CreateJunction(string link, string target)
    {
        using var proc = Process.Start(
            new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }
        )!;
        proc.WaitForExit();
        if (proc.ExitCode != 0 || !Directory.Exists(link))
            throw new InvalidOperationException($"mklink /J failed (exit {proc.ExitCode}): {proc.StandardError.ReadToEnd()}");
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
    public void Rename_ChangingOnlyCase_ActuallyChangesTheOnDiskCasing()
    {
        // File.Move/Directory.Move silently no-op for a pure case change on Windows — the OS treats
        // the two paths as the same entry and skips the rename without erroring or updating the
        // stored casing. GetFileSystemEntries reports the actual on-disk casing, unlike File.Exists
        // (case-insensitive), so it is the only reliable way to observe whether the rename really ran.
        var path = File_("readme.txt");

        var result = FileBrowserCommands.Rename(path, "README.txt");

        Assert.True(result.Success);
        var onDiskName = Directory.GetFileSystemEntries(_dir).Select(Path.GetFileName).Single();
        Assert.Equal("README.txt", onDiskName);
    }

    [Fact]
    public void Rename_ChangingOnlyCaseOfADirectory_ActuallyChangesTheOnDiskCasing()
    {
        var sub = Path.Combine(_dir, "notes");
        Directory.CreateDirectory(sub);

        var result = FileBrowserCommands.Rename(sub, "Notes");

        Assert.True(result.Success);
        var onDiskName = Directory.GetFileSystemEntries(_dir).Select(Path.GetFileName).Single();
        Assert.Equal("Notes", onDiskName);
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

    [Fact]
    public void Paste_ADirectoryIntoItsOwnSubfolder_IsRejected()
    {
        // Pasting "parent" into "parent\child" would make CopyDirectory recurse into the very
        // destination it is creating, live inside the source it is still walking.
        var parent = Path.Combine(_dir, "parent");
        Directory.CreateDirectory(parent);
        var child = Path.Combine(parent, "child");
        Directory.CreateDirectory(child);
        File.WriteAllText(Path.Combine(parent, "note.txt"), "x");

        var result = FileBrowserCommands.Paste(child, [parent], move: false);

        Assert.False(result.Success);
        Assert.True(Directory.Exists(parent));
        Assert.Empty(Directory.GetFileSystemEntries(child));
    }

    /// <summary>
    /// Regression test for a defect where <c>CopyDirectory</c> followed reparse points with no check
    /// and no depth limit: a directory junction inside the source that points back at an ancestor
    /// makes the lexical <c>IsSameOrDescendant</c> guard above blind, causing unbounded recursion —
    /// verified elsewhere to produce a tree .NET's own recursive delete could not remove. This test
    /// uses a junction that points at an unrelated, non-cyclic sibling folder instead: finite either
    /// way, so it is safe to run even against the pre-fix code, while still proving the skip — before
    /// the fix, the buggy copy walks through the junction and recreates the sibling's file on the far
    /// side; after the fix, the junction itself is never recreated in the copy at all.
    /// </summary>
    [Fact]
    public void Paste_CopyingADirectoryContainingAJunction_SkipsTheJunctionInsteadOfFollowingIt()
    {
        var source = Path.Combine(_dir, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "file.txt"), "x");

        var elsewhere = Path.Combine(_dir, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "other.txt"), "y");

        var junction = Path.Combine(source, "link");
        CreateJunction(junction, elsewhere);

        try
        {
            var destParent = Path.Combine(_dir, "dest");
            Directory.CreateDirectory(destParent);

            var result = FileBrowserCommands.Paste(destParent, [source], move: false);

            Assert.True(result.Success);
            var copiedRoot = Path.Combine(destParent, "source");
            Assert.True(File.Exists(Path.Combine(copiedRoot, "file.txt"))); // the real file still copies
            Assert.False(Directory.Exists(Path.Combine(copiedRoot, "link"))); // the junction is not recreated
        }
        finally
        {
            // Non-recursive: removes only the junction/reparse-point entry, never touching `elsewhere`'s
            // real contents on the far side — verified separately against the real filesystem.
            Directory.Delete(junction, recursive: false);
        }
    }

    [Fact]
    public void Paste_ADirectoryIntoItself_IsRejected()
    {
        var parent = Path.Combine(_dir, "parent");
        Directory.CreateDirectory(parent);

        var result = FileBrowserCommands.Paste(parent, [parent], move: false);

        Assert.False(result.Success);
        Assert.True(Directory.Exists(parent));
    }

    /// <summary>Invokes the private <c>RenameCaseOnly</c> directly, bypassing <see cref="FileBrowserCommands.Rename"/>'s
    /// case-only detection: unlike a real case-only rename, <c>path</c> and <c>target</c> here point at
    /// unrelated locations, chosen so the commit move and the restore move fail for two different,
    /// independently reproducible reasons instead of one shared one.</summary>
    private static void InvokeRenameCaseOnly(string path, string target, string directory, bool isDir)
    {
        var method = typeof(FileBrowserCommands).GetMethod("RenameCaseOnly", BindingFlags.NonPublic | BindingFlags.Static)!;
        try
        {
            method.Invoke(null, [path, target, directory, isDir]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    [Fact]
    public void RenameCaseOnly_WhenTheRestoreAlsoFails_PropagatesTheOriginalExceptionNotTheRestoreFailure()
    {
        // The commit move (temp -> target) fails with DirectoryNotFoundException (target's parent
        // folder never exists). The restore move (temp -> path) fails for an unrelated reason —
        // CreateFiles/Write denied on path's own folder — so the two failures are distinguishable by
        // type. Without the fix, the restore's UnauthorizedAccessException escapes in place of the
        // original; with it, the original DirectoryNotFoundException propagates.
        var blockedRestore = Path.Combine(_dir, "blockedRestore");
        var free = Path.Combine(_dir, "free");
        Directory.CreateDirectory(blockedRestore);
        Directory.CreateDirectory(free);
        var path = Path.Combine(blockedRestore, "original.txt");
        File.WriteAllText(path, "content");
        var target = Path.Combine(_dir, "missingDir", "renamed.txt"); // parent never created

        var user = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(user, FileSystemRights.CreateFiles | FileSystemRights.Write, AccessControlType.Deny);
        var dirInfo = new DirectoryInfo(blockedRestore);
        var security = dirInfo.GetAccessControl();
        security.AddAccessRule(deny);
        dirInfo.SetAccessControl(security);

        try
        {
            var ex = Record.Exception(() => InvokeRenameCaseOnly(path, target, free, isDir: false));

            Assert.IsType<DirectoryNotFoundException>(ex);
        }
        finally
        {
            var cleanup = new DirectoryInfo(blockedRestore);
            var cleanupSecurity = cleanup.GetAccessControl();
            cleanupSecurity.RemoveAccessRule(deny);
            cleanup.SetAccessControl(cleanupSecurity);
        }
    }
}
