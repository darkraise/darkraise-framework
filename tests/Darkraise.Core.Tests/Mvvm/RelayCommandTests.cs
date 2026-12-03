using Darkraise.Mvvm;

namespace Darkraise.Tests.Mvvm;

public class RelayCommandTests
{
    [Fact]
    public void Execute_InvokesAction()
    {
        var invoked = false;
        var cmd = new RelayCommand(() => invoked = true);
        cmd.Execute(null);
        Assert.True(invoked);
    }

    [Fact]
    public void CanExecute_WhenNoPredicate_ReturnsTrue()
    {
        var cmd = new RelayCommand(() => { });
        Assert.True(cmd.CanExecute(null));
    }

    [Fact]
    public void CanExecute_WhenPredicateReturnsFalse_ReturnsFalse()
    {
        var cmd = new RelayCommand(() => { }, () => false);
        Assert.False(cmd.CanExecute(null));
    }

    [Fact]
    public void RaiseCanExecuteChanged_FiresEvent()
    {
        var cmd = new RelayCommand(() => { });
        var fired = false;
        cmd.CanExecuteChanged += (_, _) => fired = true;
        cmd.RaiseCanExecuteChanged();
        Assert.True(fired);
    }
}

public class RelayCommandGenericTests
{
    [Fact]
    public void Execute_PassesParameter()
    {
        string? received = null;
        var cmd = new RelayCommand<string>(s => received = s);
        cmd.Execute("hello");
        Assert.Equal("hello", received);
    }

    [Fact]
    public void CanExecute_WithPredicate_EvaluatesParameter()
    {
        var cmd = new RelayCommand<int>(_ => { }, i => i > 0);
        Assert.False(cmd.CanExecute(0));
        Assert.True(cmd.CanExecute(1));
    }
}
