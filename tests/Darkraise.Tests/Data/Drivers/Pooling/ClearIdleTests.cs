using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Tests.Data.Drivers.Pooling;

public sealed class ClearIdleTests
{
    private const string PoolName = "host:5432/db";

    [Fact]
    public async Task Closes_idle_below_minimum()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(
            new ConnectionPoolOptions(PoolName, MinimumSize: 2, MaximumSize: 3),
            driver
        );
        FakeConnection first = await pool.RentAsync(CancellationToken.None);
        FakeConnection second = await pool.RentAsync(CancellationToken.None);
        FakeConnection rented = await pool.RentAsync(CancellationToken.None);
        pool.Return(first);
        pool.Return(second);
        Assert.Equal(2, pool.Idle);

        Assert.Equal(2, pool.ClearIdle());

        await WaitForAsync(() => first.Closed && second.Closed);
        Assert.False(rented.Closed);
        Assert.Equal(0, pool.Idle);
        Assert.Equal(1, pool.Open);
        Assert.Equal(1, driver.Open);

        pool.Return(rented);
        Assert.False(rented.Closed);
        Assert.Equal(1, pool.Idle);
    }

    [Fact]
    public async Task Closes_connection_returned_during_reset()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2), driver);
        FakeConnection connection = await pool.RentAsync(CancellationToken.None);
        driver.ResetGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Idle = false;
        pool.Return(connection);

        Assert.Equal(0, pool.ClearIdle());
        Assert.False(connection.Closed);

        driver.ResetGate.SetResult();
        await WaitForAsync(() => connection.Closed);
        Assert.Equal(0, pool.Idle);
        Assert.Equal(0, pool.Open);
        Assert.Equal(0, pool.InUse);
    }

    [Fact]
    public async Task Reset_started_after_clear_returns_to_idle()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2), driver);
        FakeConnection connection = await pool.RentAsync(CancellationToken.None);
        Assert.Equal(0, pool.ClearIdle());

        driver.ResetGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Idle = false;
        pool.Return(connection);
        driver.ResetGate.SetResult();

        await WaitForAsync(() => pool.Idle == 1);
        Assert.False(connection.Closed);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }
}
