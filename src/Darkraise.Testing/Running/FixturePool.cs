using System.ComponentModel;

namespace Darkraise.Testing.Running;

/// <summary>A generated constructor and scope. Instances belong to a run, never the static registry.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record FixtureRegistration(string Scope, Type Type, Func<object> Create);

internal sealed class FixturePool
{
    private readonly Dictionary<(string Scope, Type Type), Entry> entries = [];

    // Only during validation, before starting workers. Each selected test counts once per scope.
    public void Include(FixtureRegistration[] fixtures)
    {
        foreach (var fixture in fixtures)
        {
            var key = (fixture.Scope, fixture.Type);
            if (!entries.TryGetValue(key, out var entry))
                entries.Add(key, entry = new Entry(fixture));
            entry.Remaining++;
        }
    }

    public async ValueTask InvokeAsync(TestCase test, TestContext context)
    {
        var fixtures = test.Fixtures!;
        List<Exception>? failures = null;
        try
        {
            foreach (var fixture in fixtures)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var entry = entries[(fixture.Scope, fixture.Type)];
                context.AddFixture(fixture.Type, await entry.Instance.Value.ConfigureAwait(false));
            }
            context.CancellationToken.ThrowIfCancellationRequested();
            await test.Body(context).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            failures = [failure];
        }

        await ReleaseAsync(fixtures, failures).ConfigureAwait(false);
    }

    private async ValueTask ReleaseAsync(FixtureRegistration[] fixtures, List<Exception>? failures)
    {
        // Retain both body and teardown failures. The last consumer releases the innermost scope first.
        for (int i = fixtures.Length - 1; i >= 0; i--)
        {
            var fixture = fixtures[i];
            var entry = entries[(fixture.Scope, fixture.Type)];
            if (Interlocked.Decrement(ref entry.Remaining) != 0)
                continue;
            try
            {
                await entry.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }
        if (failures?.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failures[0]);
        if (failures is not null)
            throw new AggregateException(failures);
    }

    // Fail-fast or cancellation can remove consumers without invoking them.
    public async Task ReleaseRemainingAsync(List<FixtureRegistration[]> unstarted)
    {
        List<Exception>? failures = null;
        foreach (var fixtures in unstarted)
        {
            try
            {
                await ReleaseAsync(fixtures, null).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }
        if (failures is not null)
            throw new AggregateException(failures);
    }

    private sealed class Entry
    {
        private object? value;
        public int Remaining;
        public Lazy<Task<object>> Instance { get; }

        public Entry(FixtureRegistration registration)
        {
            Instance = new Lazy<Task<object>>(async () =>
            {
                value = registration.Create();
                if (value is IAsyncLifetime lifetime)
                    await lifetime.InitializeAsync().ConfigureAwait(false);
                return value;
            });
        }

        public async ValueTask DisposeAsync()
        {
            if (value is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else if (value is IDisposable disposable)
                disposable.Dispose();
        }
    }
}
