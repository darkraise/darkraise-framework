using System.Runtime.CompilerServices;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class ModelTableTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";
    private const int Threads = 16;
    private const int Callers = 8;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public sealed class Customer
    {
        public int Id { get; set; }
    }

    public sealed class NoKey
    {
        public string Name { get; set; } = "";
    }

    // Counts the builds of one context type and holds each build in OnModelCreating until it is released.
    public sealed class BuildGate
    {
        private int builds;

        public int Builds => Volatile.Read(ref builds);

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public void Enter()
        {
            Interlocked.Increment(ref builds);
            Entered.Set();
            Assert.True(Release.Wait(Limit));
        }
    }

    public sealed class SlowContext(DbContextOptions options) : DbContext(options)
    {
        private static int builds;

        public static int Builds => Volatile.Read(ref builds);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref builds);
            Thread.Sleep(50);
            modelBuilder.Entity<Customer>();
        }
    }

    public sealed class FailingContext(DbContextOptions options) : DbContext(options)
    {
        public static BuildGate Gate { get; } = new();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Gate.Enter();
            modelBuilder.Entity<NoKey>();
        }
    }

    public sealed class ThrowingContext(DbContextOptions options) : DbContext(options)
    {
        public static BuildGate Gate { get; } = new();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Gate.Enter();
            throw new FormatException("model");
        }
    }

    public sealed class InsideContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => GetModel();
    }

    public sealed class GetterContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers
        {
            get
            {
                GetModel();
                return Set<Customer>();
            }
        }
    }

    public sealed class SecondContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => new SecondContext(Options).GetModel();
    }

    public sealed class CycleA(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => new CycleB(Options<CycleB>()).GetModel();
    }

    public sealed class CycleB(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => new CycleA(Options<CycleA>()).GetModel();
    }

    // Starts a task during its build that asks for the model once the build has ended.
    public sealed class LaterContext(DbContextOptions options) : DbContext(options)
    {
        public static TaskCompletionSource Built { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal static Task<RuntimeModel>? Later { get; private set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            DbContextOptions options = Options;
            Later = Task.Run(async () =>
            {
                await Built.Task.ConfigureAwait(false);
                return new LaterContext(options).GetModel();
            });
        }
    }

    public class GateBase(DbContextOptions options) : DbContext(options);

    public sealed class GatedContext(DbContextOptions options) : GateBase(options)
    {
        public static BuildGate Gate { get; } = new();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Gate.Enter();
            modelBuilder.Entity<Customer>();
        }
    }

    public sealed class Unrelated(DbContextOptions options) : DbContext(options);

    [Fact]
    public void Concurrent_first_use_builds_once()
    {
        (RuntimeModel[] models, WeakReference[] contexts) = BuildConcurrently();

        Assert.Equal(1, SlowContext.Builds);
        Assert.All(models, model => Assert.Same(models[0], model));
        for (int round = 0; round < 2; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.All(contexts, context => Assert.False(context.IsAlive));
    }

    [Fact]
    public void Failed_builds_are_not_kept()
    {
        Exception[] failed = CallersOfOneBuild(() => new FailingContext(Options<FailingContext>()), FailingContext.Gate);
        Assert.Equal(1, FailingContext.Gate.Builds);
        Assert.All(failed, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Contains("NoKey", failed[0].Message);
        Assert.All(failed, error => Assert.Equal(failed[0].Message, error.Message));
        InvalidOperationException again = Assert.Throws<InvalidOperationException>(() =>
            new FailingContext(Options<FailingContext>()).GetModel()
        );
        Assert.Equal(2, FailingContext.Gate.Builds);
        Assert.Equal(failed[0].Message, again.Message);

        Exception[] thrown = CallersOfOneBuild(() => new ThrowingContext(Options<ThrowingContext>()), ThrowingContext.Gate);
        Assert.Equal(1, ThrowingContext.Gate.Builds);
        Assert.All(thrown, error => Assert.Equal("model", Assert.IsType<FormatException>(error).Message));
        Assert.Throws<FormatException>(() => new ThrowingContext(Options<ThrowingContext>()).GetModel());
        Assert.Equal(2, ThrowingContext.Gate.Builds);
    }

    [Fact]
    public async Task Reentrancy_throws()
    {
        DbContext[] contexts =
        [
            new InsideContext(Options<InsideContext>()),
            new GetterContext(Options<GetterContext>()),
            new SecondContext(Options<SecondContext>()),
            new CycleA(Options<CycleA>()),
        ];
        foreach (DbContext context in contexts)
        {
            InvalidOperationException error = await OwnThread(() =>
                    Assert.Throws<InvalidOperationException>(() => context.GetModel())
                )
                .WaitAsync(Limit, TestContext.Current.CancellationToken);
            Assert.Contains(context.GetType().Name, error.Message);
            Assert.Contains("being built", error.Message);
        }
    }

    [Fact]
    public async Task A_task_started_in_a_build_gets_the_built_model()
    {
        RuntimeModel model = await OwnThread(() => new LaterContext(Options<LaterContext>()).GetModel())
            .WaitAsync(Limit, TestContext.Current.CancellationToken);
        LaterContext.Built.SetResult();
        Assert.Same(model, await LaterContext.Later!.WaitAsync(Limit, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Context_checks_never_reach_a_waiter()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        try
        {
            Task<RuntimeModel> waiting = OwnThread(() => new GatedContext(Options<GatedContext>()).GetModel());
            Assert.True(GatedContext.Gate.Entered.Wait(Limit, cancellation));

            foreach (DbContextOptions other in new DbContextOptions[] { Options<Unrelated>(), Options<GateBase>() })
            {
                InvalidOperationException error = await OwnThread(() =>
                        Assert.Throws<InvalidOperationException>(() => new GatedContext(other).GetModel())
                    )
                    .WaitAsync(Limit, cancellation);
                Assert.Contains(nameof(GatedContext), error.Message);
            }

            Assert.False(waiting.IsCompleted);
            GatedContext.Gate.Release.Set();
            RuntimeModel model = await waiting.WaitAsync(Limit, cancellation);
            Assert.Equal([typeof(Customer)], model.EntityTypes.Select(entity => entity.ClrType));
            Assert.Equal(1, GatedContext.Gate.Builds);
        }
        finally
        {
            GatedContext.Gate.Release.Set();
        }
    }

    // A3: the contexts live only inside this method, whose locals a Debug build keeps reachable until it returns.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (RuntimeModel[] Models, WeakReference[] Contexts) BuildConcurrently()
    {
        DbContextOptions<SlowContext> options = Options<SlowContext>();
        RuntimeModel[] models = new RuntimeModel[Threads];
        WeakReference[] contexts = new WeakReference[Threads];
        using Barrier barrier = new(Threads);
        Thread[] threads =
        [
            .. Enumerable
                .Range(0, Threads)
                .Select(index => new Thread(() =>
                {
                    SlowContext context = new(options);
                    contexts[index] = new WeakReference(context);
                    barrier.SignalAndWait();
                    models[index] = context.GetModel();
                    context.Dispose();
                })),
        ];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();
        return (models, contexts);
    }

    // Starts one build, lets seven more callers join it while OnModelCreating holds, then releases it; each caller's
    // exception, in caller order.
    private static Exception[] CallersOfOneBuild(Func<DbContext> create, BuildGate gate)
    {
        Exception?[] errors = new Exception?[Callers];
        using CountdownEvent ready = new(Callers - 1);
        Thread Caller(int index) =>
            new(() =>
            {
                if (index > 0)
                    ready.Signal();
                try
                {
                    create().GetModel();
                }
                catch (Exception exception)
                {
                    errors[index] = exception;
                }
            });

        Thread[] threads = [.. Enumerable.Range(0, Callers).Select(Caller)];
        try
        {
            threads[0].Start();
            Assert.True(gate.Entered.Wait(Limit));
            foreach (Thread thread in threads[1..])
                thread.Start();
            Assert.True(ready.Wait(Limit));
            // The callers have passed their last step before GetModel; each must reach the build and wait on it.
            Assert.True(SpinWait.SpinUntil(() => threads[1..].All(t => t.ThreadState.HasFlag(ThreadState.WaitSleepJoin)), Limit));
        }
        finally
        {
            gate.Release.Set();
        }
        foreach (Thread thread in threads)
            Assert.True(thread.Join(Limit));
        return [.. errors.Select(error => Assert.IsAssignableFrom<Exception>(error))];
    }

    // A blocking call on a thread of its own: under a full run the thread pool can be slow to grow past the threads other
    // tests block, and a pool task could miss its limit before it starts.
    private static Task<T> OwnThread<T>(Func<T> call) =>
        Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
}
