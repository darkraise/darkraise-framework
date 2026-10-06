using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class BrushResizeTests
{
    private static (ToolManager Manager, CommandDispatcher Commands) Attached()
    {
        var commands = new CommandDispatcher();
        var manager = new ToolManager(commands, ToolContextTests.EmptyContext());
        manager.Attach();
        manager.Select(ToolId.Brush);
        return (manager, commands);
    }

    private static BrushOptionsViewModel BrushOf(ToolManager manager) =>
        (BrushOptionsViewModel)manager.Active.Options!;

    private static double SizeOf(ToolManager manager) => BrushOf(manager).Size;

    [Fact]
    public void TheResizeCommandsAreRegisteredAtAll()
    {
        var (_, commands) = Attached();

        Assert.True(commands.IsRegistered(CommandId.BrushLarger));
        Assert.True(commands.IsRegistered(CommandId.BrushSmaller));
    }

    [Fact]
    public async Task TheLargerCommandGrowsTheActiveBrush()
    {
        var (manager, commands) = Attached();
        var before = SizeOf(manager);

        await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.True(SizeOf(manager) > before);
    }

    [Fact]
    public async Task TheSmallerCommandShrinksTheActiveBrush()
    {
        var (manager, commands) = Attached();
        await commands.InvokeAsync(CommandId.BrushLarger);
        var before = SizeOf(manager);

        await commands.InvokeAsync(CommandId.BrushSmaller);

        Assert.True(SizeOf(manager) < before);
    }

    [Fact]
    public async Task ResizingNeverLeavesTheAllowedRange()
    {
        var (manager, commands) = Attached();
        for (var i = 0; i < 200; i++)
            await commands.InvokeAsync(CommandId.BrushSmaller);

        Assert.Equal(BrushOptionsViewModel.MinSize, SizeOf(manager));

        for (var i = 0; i < 400; i++)
            await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.Equal(BrushOptionsViewModel.MaxSize, SizeOf(manager));
    }

    [Fact]
    public async Task ResizingWithAToolThatHasNoBrushOptionsIsInert()
    {
        var (manager, commands) = Attached();
        manager.Select(ToolId.Hand);

        await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.Null(manager.Active.Options);
    }

    [Fact]
    public async Task TheLargerCommandStepsByExactlyOneQuarterAboveTheFloor()
    {
        var (manager, commands) = Attached();
        BrushOf(manager).Size = 20;

        await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.Equal(25.0, SizeOf(manager), 6);
    }

    [Fact]
    public async Task TheSmallerCommandStepsByExactlyOneFifthAboveTheFloor()
    {
        var (manager, commands) = Attached();
        BrushOf(manager).Size = 20;

        await commands.InvokeAsync(CommandId.BrushSmaller);

        Assert.Equal(16.0, SizeOf(manager), 6);
    }

    [Fact]
    public async Task GrowingThenShrinkingReturnsToTheStartingSize()
    {
        var (manager, commands) = Attached();
        BrushOf(manager).Size = 20;

        await commands.InvokeAsync(CommandId.BrushLarger);
        await commands.InvokeAsync(CommandId.BrushSmaller);

        Assert.Equal(20.0, SizeOf(manager), 6);
    }

    [Fact]
    public async Task TheLargerCommandNeverStepsByLessThanOneUnitNearTheFloor()
    {
        var (manager, commands) = Attached();
        BrushOf(manager).Size = 3;

        await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.Equal(4.0, SizeOf(manager), 6);
    }

    [Fact]
    public async Task TheSmallerCommandNeverStepsByLessThanOneUnitNearTheFloor()
    {
        var (manager, commands) = Attached();
        BrushOf(manager).Size = 3;

        await commands.InvokeAsync(CommandId.BrushSmaller);

        Assert.Equal(2.0, SizeOf(manager), 6);
    }

    [Fact]
    public void DetachingReleasesTheResizeCommandsToo()
    {
        var (manager, commands) = Attached();

        manager.Detach();

        Assert.False(commands.IsRegistered(CommandId.BrushLarger));
        Assert.False(commands.IsRegistered(CommandId.BrushSmaller));
    }

    [Fact]
    public async Task ResizingTheBrushRepaintsTheCanvasOverlay()
    {
        int invalidations = 0;
        var commands = new CommandDispatcher();
        var manager = new ToolManager(
            commands,
            ToolContextTests.EmptyContext() with
            {
                Invalidate = () => invalidations++,
            }
        );
        manager.Attach();
        manager.Select(ToolId.Brush);

        await commands.InvokeAsync(CommandId.BrushLarger);

        Assert.Equal(1, invalidations);
    }
}
