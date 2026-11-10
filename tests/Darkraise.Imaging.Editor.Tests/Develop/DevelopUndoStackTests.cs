using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Develop;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Develop;

/// <summary>D137: Develop's undo and redo, a stack of finished gestures capped at a hundred.</summary>
public sealed class DevelopUndoStackTests
{
    private static DevelopUndoEntry Entry(double exposure) =>
        new(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = exposure } }, null);

    [Fact]
    public void TheStack_UndoesAndRedoes_AndANewPushClearsRedo()
    {
        var stack = new DevelopUndoStack();
        stack.Push(Entry(0));
        stack.Push(Entry(1));

        Assert.Equal(Entry(1), stack.Undo(Entry(2)));
        Assert.True(stack.CanRedo);
        Assert.Equal(Entry(2), stack.Redo(Entry(1)));
        stack.Undo(Entry(2));
        stack.Push(Entry(5));

        Assert.False(stack.CanRedo);
        Assert.Null(stack.Redo(Entry(5)));
    }

    [Fact]
    public void TheStack_KeepsTheNewestHundred()
    {
        var stack = new DevelopUndoStack();
        for (int i = 0; i <= DevelopUndoStack.Capacity; i++)
            stack.Push(Entry(i));

        int undone = 0;
        DevelopUndoEntry current = Entry(-1);
        while (stack.Undo(current) is { } previous)
        {
            current = previous;
            undone++;
        }

        Assert.Equal(DevelopUndoStack.Capacity, undone);
        Assert.Equal(Entry(1), current);
        stack.Clear();
        Assert.False(stack.CanUndo || stack.CanRedo);
    }
}
