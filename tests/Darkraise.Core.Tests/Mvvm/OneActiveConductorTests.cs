using Darkraise.Mvvm;

namespace Darkraise.Tests.Mvvm;

public class OneActiveConductorTests
{
    private sealed class TestConductor : OneActiveConductor<TestItem> { }

    private sealed class TestItem : DarkraiseScreen
    {
        public bool WasActivated { get; private set; }
        public bool WasDeactivated { get; private set; }

        protected override Task OnActivatedAsync(CancellationToken ct)
        {
            WasActivated = true;
            return Task.CompletedTask;
        }

        protected override Task OnDeactivatedAsync(bool close, CancellationToken ct)
        {
            WasDeactivated = true;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task ActivateItem_SetsActiveItem()
    {
        var conductor = new TestConductor();
        await conductor.ActivateAsync();
        var item = new TestItem();
        await conductor.ActivateItemAsync(item);
        Assert.Equal(item, conductor.ActiveItem);
        Assert.True(item.WasActivated);
    }

    [Fact]
    public async Task ActivateItem_DeactivatesPrevious()
    {
        var conductor = new TestConductor();
        await conductor.ActivateAsync();
        var item1 = new TestItem();
        var item2 = new TestItem();
        await conductor.ActivateItemAsync(item1);
        await conductor.ActivateItemAsync(item2);
        Assert.True(item1.WasDeactivated);
        Assert.Equal(item2, conductor.ActiveItem);
    }

    [Fact]
    public async Task ActivateItem_AddsToItems()
    {
        var conductor = new TestConductor();
        await conductor.ActivateAsync();
        var item = new TestItem();
        await conductor.ActivateItemAsync(item);
        Assert.Contains(item, conductor.Items);
    }
}
