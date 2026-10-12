using Darkraise.Mvvm;

namespace Darkraise.Tests.Mvvm;

public class DarkraiseScreenTests
{
    private sealed class TestScreen : DarkraiseScreen
    {
        public bool InitCalled { get; set; }
        public bool ActivateCalled { get; set; }
        public bool DeactivateCalled { get; set; }
        public bool DeactivateClosing { get; set; }

        protected override Task OnInitializedAsync(CancellationToken cancellationToken)
        {
            InitCalled = true;
            return Task.CompletedTask;
        }

        protected override Task OnActivatedAsync(CancellationToken cancellationToken)
        {
            ActivateCalled = true;
            return Task.CompletedTask;
        }

        protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
        {
            DeactivateCalled = true;
            DeactivateClosing = close;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task ActivateAsync_FirstTime_CallsInitAndActivate()
    {
        var screen = new TestScreen();
        await screen.ActivateAsync();
        Assert.True(screen.IsInitialized);
        Assert.True(screen.IsActive);
        Assert.True(screen.InitCalled);
        Assert.True(screen.ActivateCalled);
    }

    [Fact]
    public async Task ActivateAsync_SecondTime_SkipsInit()
    {
        var screen = new TestScreen();
        await screen.ActivateAsync();
        screen.InitCalled = false;
        screen.ActivateCalled = false;
        await screen.DeactivateAsync(false);
        await screen.ActivateAsync();
        Assert.True(screen.ActivateCalled);
        Assert.False(screen.InitCalled);
    }

    [Fact]
    public async Task DeactivateAsync_SetsInactive()
    {
        var screen = new TestScreen();
        await screen.ActivateAsync();
        await screen.DeactivateAsync(false);
        Assert.False(screen.IsActive);
        Assert.True(screen.DeactivateCalled);
        Assert.False(screen.DeactivateClosing);
    }

    [Fact]
    public async Task DeactivateAsync_WithClose_PassesCloseFlag()
    {
        var screen = new TestScreen();
        await screen.ActivateAsync();
        await screen.DeactivateAsync(true);
        Assert.True(screen.DeactivateClosing);
    }

    [Fact]
    public void Set_ChangesValue_RaisesPropertyChanged()
    {
        var screen = new TestScreen();
        var raised = new List<string>();
        screen.PropertyChanged += (_, e) => raised.Add(e.PropertyName!);
        screen.DisplayName = "Test";
        Assert.Contains("DisplayName", raised);
    }

    [Fact]
    public void IsBusy_Default_IsFalse()
    {
        var screen = new TestScreen();
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task ActivateAsync_WhenAlreadyActive_IsNoOp()
    {
        var screen = new TestScreen();
        await screen.ActivateAsync();
        screen.ActivateCalled = false;
        screen.InitCalled = false;
        await screen.ActivateAsync();
        Assert.False(screen.ActivateCalled);
        Assert.False(screen.InitCalled);
    }

    [Fact]
    public async Task DeactivateAsync_WhenNotActive_IsNoOp()
    {
        var screen = new TestScreen();
        await screen.DeactivateAsync(false);
        Assert.False(screen.DeactivateCalled);
    }

    [Fact]
    public async Task TryCloseAsync_InvokesCloseAction()
    {
        var screen = new TestScreen();
        bool? receivedResult = null;
        screen.CloseAction = r => receivedResult = r;
        await screen.TryCloseAsync(true);
        Assert.True(receivedResult);
    }

    [Fact]
    public async Task TryCloseAsync_WithoutCloseAction_DoesNotThrow()
    {
        var screen = new TestScreen();
        await screen.TryCloseAsync();
    }
}
