namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class MsaaTestWindowTests
{
    [Fact]
    public void NotCreated_KeepsTheCreationFailure_WhenTheThreadThenDoesNotStop()
    {
        var stuck = new InvalidOperationException("The MSAA test window's thread did not stop; its window may still be shown.");
        var error = MsaaTestWindow.NotCreated(() => throw stuck);
        Assert.Equal("The MSAA test window was not created.", error.Message);
        Assert.Same(stuck, error.InnerException);
    }

    [Fact]
    public void NotCreated_DisposesOnce_AndHasNoInnerException_WhenDisposingWorks()
    {
        var disposals = 0;
        var error = MsaaTestWindow.NotCreated(() => disposals++);
        Assert.Equal(1, disposals);
        Assert.Equal("The MSAA test window was not created.", error.Message);
        Assert.Null(error.InnerException);
    }
}
