using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

public sealed class RecordTests
{
    private static readonly InvalidOperationException Thrown = new("thrown");

    [Fact]
    public void Exception_returns_what_was_thrown_or_null()
    {
        Action throwing = () => throw Thrown;
        Action quiet = () => { };
        Func<object?> throwingValue = () => throw Thrown;
        Func<object?> quietValue = () => 1;

        X.Same(Xunit.Record.Exception(throwing), Darkraise.Testing.Record.Exception(throwing));
        X.Same(Thrown, Darkraise.Testing.Record.Exception(throwing));
        X.Null(Xunit.Record.Exception(quiet));
        X.Null(Darkraise.Testing.Record.Exception(quiet));

        X.Same(Xunit.Record.Exception(throwingValue), Darkraise.Testing.Record.Exception(throwingValue));
        X.Same(Thrown, Darkraise.Testing.Record.Exception(throwingValue));
        X.Null(Xunit.Record.Exception(quietValue));
        X.Null(Darkraise.Testing.Record.Exception(quietValue));
    }

    [Fact]
    public async Task ExceptionAsync_returns_what_the_task_threw_or_null()
    {
        Func<Task> throwing = async () =>
        {
            await Task.Yield();
            throw Thrown;
        };
        Func<Task> quiet = () => Task.CompletedTask;

        X.Same(await Xunit.Record.ExceptionAsync(throwing), await Darkraise.Testing.Record.ExceptionAsync(throwing));
        X.Same(Thrown, await Darkraise.Testing.Record.ExceptionAsync(throwing));
        X.Null(await Xunit.Record.ExceptionAsync(quiet));
        X.Null(await Darkraise.Testing.Record.ExceptionAsync(quiet));
    }

    [Fact]
    public void Exception_over_a_value_rejects_a_returned_task_as_xunit_does()
    {
        Func<object?> task = () => Task.CompletedTask;
        Func<object?> valueTask = () => ValueTask.CompletedTask;

        X.Throws<InvalidOperationException>(() => Xunit.Record.Exception(task));
        X.Throws<InvalidOperationException>(() => Darkraise.Testing.Record.Exception(task));
        X.Throws<InvalidOperationException>(() => Xunit.Record.Exception(valueTask));
        X.Throws<InvalidOperationException>(() => Darkraise.Testing.Record.Exception(valueTask));
    }

    [Fact]
    public void A_skip_is_not_recorded()
    {
        X.Equal(DifferentialOutcome.Skip, Differential.Outcome(() => Xunit.Record.Exception(() => X.Skip("r"))));
        X.Equal(DifferentialOutcome.Skip, Differential.Outcome(() => Darkraise.Testing.Record.Exception(() => D.Skip("r"))));
        X.Equal(DifferentialOutcome.Skip, Differential.Outcome(() => X.Throws<Exception>(() => X.Skip("r"))));
        X.Equal(DifferentialOutcome.Skip, Differential.Outcome(() => D.ThrowsAny<Exception>(() => D.Skip("r"))));
    }

    [Fact]
    public void Throws_returns_the_exception()
    {
        ArgumentNullException exception = D.Throws<ArgumentNullException>(() =>
            ArgumentNullException.ThrowIfNull((object?)null, "p")
        );

        X.Equal("p", exception.ParamName);
    }
}
