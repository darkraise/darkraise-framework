namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;

/// <summary>
/// The pure half of the OLE drop target: the four <c>IDropTarget</c> callbacks driven directly, with no
/// window and no <c>RegisterDragDrop</c>. Effect values and key-state bits are the literal
/// <c>DROPEFFECT_*</c> / <c>MK_*</c> numbers from <c>oleidl.h</c> and <c>winuser.h</c>, spelled out here
/// rather than taken from the production enum so a wrong constant cannot agree with itself.
/// </summary>
public class DropTargetStateMachineTests
{
    private const uint DropeffectNone = 0;
    private const uint DropeffectCopy = 1;
    private const uint DropeffectMove = 2;
    private const uint DropeffectLink = 4;
    private const uint DropeffectScroll = 0x80000000;
    private const uint MkShift = 0x0004;
    private const uint MkControl = 0x0008;
    private const uint MkAlt = 0x0020;

    private static readonly string[] TwoFiles = [@"C:\a.png", @"C:\b.jpg"];

    [Fact]
    public void DragEnter_WithFiles_ProposesCopy()
    {
        var machine = new DropTargetStateMachine();

        var effect = machine.DragEnter(TwoFiles, 0, 10, 20, (DropEffect)(DropeffectCopy | DropeffectMove));

        Assert.Equal(DropeffectCopy, (uint)effect);
        Assert.True(machine.IsDragging);
    }

    [Fact]
    public void DragEnter_WithNoAcceptableFormat_NarrowsToNone()
    {
        var machine = new DropTargetStateMachine();
        var entered = 0;
        machine.DragEntered += (_, _) => entered++;

        var effect = machine.DragEnter([], 0, 10, 20, (DropEffect)(DropeffectCopy | DropeffectMove));

        Assert.Equal(DropeffectNone, (uint)effect);
        Assert.False(machine.IsDragging);
        Assert.Equal(0, entered);
    }

    [Fact]
    public void DragEnter_WhenThePolicyRejectsTheFiles_NarrowsToNone()
    {
        var machine = new DropTargetStateMachine(files => files.Any(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));

        Assert.Equal(DropeffectNone, (uint)machine.DragEnter([@"C:\notes.txt"], 0, 0, 0, (DropEffect)DropeffectCopy));
        Assert.False(machine.IsDragging);
        Assert.Equal(DropeffectCopy, (uint)machine.DragEnter([@"C:\shot.png"], 0, 0, 0, (DropEffect)DropeffectCopy));
        Assert.True(machine.IsDragging);
    }

    // pdwEffect is [in, out]: the source proposes, the target narrows. Every expected value below is
    // derived from the proposal, not from what the target would like — a target that always answers COPY
    // fails rows 4, 5, 9 and 10.
    [Theory]
    [InlineData(DropeffectCopy, 0u, DropeffectCopy)]
    [InlineData(DropeffectCopy | DropeffectMove, 0u, DropeffectCopy)]
    [InlineData(DropeffectCopy | DropeffectMove, MkShift, DropeffectMove)]
    [InlineData(DropeffectCopy, MkShift, DropeffectCopy)]
    [InlineData(DropeffectMove, 0u, DropeffectMove)]
    [InlineData(DropeffectMove, MkControl, DropeffectMove)]
    [InlineData(DropeffectCopy | DropeffectMove | DropeffectLink, MkShift | MkControl, DropeffectLink)]
    [InlineData(DropeffectCopy | DropeffectLink, MkAlt, DropeffectLink)]
    [InlineData(DropeffectCopy | DropeffectMove, MkShift | MkControl, DropeffectCopy)]
    [InlineData(DropeffectNone, 0u, DropeffectNone)]
    [InlineData(DropeffectNone, MkShift, DropeffectNone)]
    [InlineData(DropeffectCopy | DropeffectScroll, 0u, DropeffectCopy)]
    [InlineData(DropeffectLink, 0u, DropeffectLink)]
    public void Effect_IsNarrowedToTheProposal_NeverWidened(uint allowed, uint keyState, uint expected)
    {
        var machine = new DropTargetStateMachine();

        var onEnter = (uint)machine.DragEnter(TwoFiles, keyState, 1, 2, (DropEffect)allowed);
        var onOver = (uint)machine.DragOver(keyState, 3, 4, (DropEffect)allowed);

        Assert.Equal(expected, onEnter);
        Assert.Equal(expected, onOver);
        Assert.Equal(onEnter, onEnter & allowed);
    }

    [Fact]
    public void DragOver_WithoutAPrecedingDragEnter_IsIgnored()
    {
        var machine = new DropTargetStateMachine();
        var entered = 0;
        var moved = 0;
        machine.DragEntered += (_, _) => entered++;
        machine.DragMoved += (_, _) => moved++;

        var effect = machine.DragOver(0, 5, 6, (DropEffect)DropeffectCopy);

        Assert.Equal(DropeffectNone, (uint)effect);
        Assert.Equal(0, entered);
        Assert.Equal(0, moved);
        Assert.False(machine.IsDragging);
    }

    [Fact]
    public void DragLeave_ClearsState_SoTheNextDragEnterStartsClean()
    {
        var machine = new DropTargetStateMachine();
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        machine.DragLeave();

        Assert.False(machine.IsDragging);
        Assert.Empty(machine.Files);
        // A stray DragOver after the leave must not find a live session to report on.
        Assert.Equal(DropeffectNone, (uint)machine.DragOver(0, 1, 1, (DropEffect)DropeffectCopy));

        var left = 0;
        machine.DragLeft += (_, _) => left++;
        machine.DragEnter([@"C:\second.png"], 0, 1, 1, (DropEffect)DropeffectCopy);

        Assert.Equal([@"C:\second.png"], machine.Files);
        Assert.Equal(0, left);
    }

    [Fact]
    public void Drop_EmitsTheFileListOnce_AndReturnsToIdle()
    {
        var machine = new DropTargetStateMachine();
        var drops = new List<IReadOnlyList<string>>();
        machine.FilesDropped += (_, e) => drops.Add(e.Files);
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        var effect = machine.Drop(TwoFiles, 0, 7, 8, (DropEffect)DropeffectCopy);

        Assert.Equal(DropeffectCopy, (uint)effect);
        Assert.Equal(TwoFiles, Assert.Single(drops));
        Assert.False(machine.IsDragging);

        var second = machine.Drop(TwoFiles, 0, 7, 8, (DropEffect)DropeffectCopy);

        Assert.Equal(DropeffectNone, (uint)second);
        Assert.Single(drops);
    }

    [Fact]
    public void DragLeave_AfterDrop_IsToleratedAndEmitsNothing()
    {
        var machine = new DropTargetStateMachine();
        var left = 0;
        machine.DragLeft += (_, _) => left++;
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);
        machine.Drop(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        machine.DragLeave();

        Assert.Equal(0, left);
        Assert.False(machine.IsDragging);
    }

    [Fact]
    public void DragLeave_DuringALiveSession_EmitsExactlyOnce()
    {
        var machine = new DropTargetStateMachine();
        var left = 0;
        machine.DragLeft += (_, _) => left++;
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        machine.DragLeave();
        machine.DragLeave();

        Assert.Equal(1, left);
    }

    [Fact]
    public void DragMoved_CarriesTheSessionFilesAndTheCurrentPoint()
    {
        var machine = new DropTargetStateMachine();
        FileDragEventArgs? seen = null;
        machine.DragMoved += (_, e) => seen = e;
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        machine.DragOver(MkShift, 42, 43, (DropEffect)(DropeffectCopy | DropeffectMove));

        Assert.NotNull(seen);
        Assert.Equal(TwoFiles, seen.Files);
        Assert.Equal(42, seen.X);
        Assert.Equal(43, seen.Y);
        Assert.Equal(MkShift, seen.KeyState);
        Assert.Equal(DropeffectMove, (uint)seen.Effect);
    }

    [Fact]
    public void Drop_WithoutADragEnter_DoesNothing()
    {
        var machine = new DropTargetStateMachine();
        var drops = 0;
        machine.FilesDropped += (_, _) => drops++;

        var effect = machine.Drop(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        Assert.Equal(DropeffectNone, (uint)effect);
        Assert.Equal(0, drops);
    }

    [Fact]
    public void Drop_WhenTheSourceAllowsNothing_EndsTheSessionWithoutEmitting()
    {
        var machine = new DropTargetStateMachine();
        var drops = 0;
        machine.FilesDropped += (_, _) => drops++;
        machine.DragEnter(TwoFiles, 0, 1, 1, (DropEffect)DropeffectCopy);

        var effect = machine.Drop(TwoFiles, 0, 1, 1, (DropEffect)DropeffectNone);

        Assert.Equal(DropeffectNone, (uint)effect);
        Assert.Equal(0, drops);
        Assert.False(machine.IsDragging);
    }

    [Fact]
    public void Drop_ReportsTheFilesThatArrivedWithTheDrop_NotTheEnterTimeList()
    {
        var machine = new DropTargetStateMachine();
        IReadOnlyList<string>? dropped = null;
        machine.FilesDropped += (_, e) => dropped = e.Files;
        machine.DragEnter([@"C:\stale.png"], 0, 1, 1, (DropEffect)DropeffectCopy);

        machine.Drop([@"C:\fresh.png"], 0, 1, 1, (DropEffect)DropeffectCopy);

        Assert.Equal([@"C:\fresh.png"], dropped);
    }
}
