// CA1051: a field that others see is one of the faults. CS0067: the events exist for their types, and nothing raises them.
#pragma warning disable CA1051, CS0067

using Darkraise.Remote;

namespace Darkraise.Tests.Remote.Surface.Fixtures;

// Public types that break the rules S1 to S10. The test lists every fault in here.
public class OpenClass;

public static class Tasks
{
    public static Task Wait(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public static int CountAsync() => 0;

    public static IAsyncEnumerable<int> List(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public static Task SendAsync(int count) => Task.CompletedTask;

    public static ValueTask WriteAsync(CancellationToken token = default) => ValueTask.CompletedTask;

    public static Task<int> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(0);
}

public static class Secrets
{
    public static string? ClientSecret { get; }

    public static void LogIn(string userName, string password) { }

    public static void Unlock(ReadOnlyMemory<byte>? keyPassphrase) { }

    public static void Import(byte[] privateKey) { }

    public static void Ask(Func<Found, CancellationToken, ValueTask<string?>> askPassword) { }
}

public abstract class Shapes
{
    protected Shapes(List<int> sizes) { }

    public static object? Tag => null;

    public static IReadOnlyCollection<int> Keys => [];

    public static void Add(IEnumerable<string> names) { }

    public static void Fill(Span<byte> target) { }

    public static bool TryFind(out IList<int>? found)
    {
        found = null;
        return false;
    }

    public static Task<IReadOnlyList<int[]>> CountAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    protected abstract Dictionary<int, int> Map();
}

public sealed class ForeignException : Exception
{
    public int Code { get; init; }
}

public sealed class SilentException(string message) : RemoteException(message, isTransient: false);

public class OpenException(string message) : RemoteException(message, isTransient: false)
{
    public int Code { get; init; }
}

public abstract class Report
{
    public int Length { get; set; }

    public int Depth { get; protected set; }
}

public sealed class FixedOptions
{
    public int Depth { get; init; }

    public string Name { get; } = "";
}

public enum LinkState
{
    Open,
    Stopped,
}

public enum LookupStatus
{
    Known = 1,
}

public sealed class Exposed
{
    public int Count;

    public sealed class Inner;
}

public class OpenEventArgs : EventArgs;

public sealed class SealedEventArgs : EventArgs;

public sealed class Notifier : IDisposable
{
    public event Action<int>? Changed;

    public event EventHandler<OpenEventArgs>? Opened;

    public void Dispose() { }
}

public sealed class Snapshot
{
    public event EventHandler<SealedEventArgs>? Failed;
}

public sealed class BothWays : IDisposable, IAsyncDisposable
{
    public void Dispose() { }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public delegate void Notice(int count);

public static class Callbacks
{
    public static void Confirm(Func<string, ValueTask<bool>> confirm) { }

    public static void Choose(Func<CancellationToken, Task<bool>> choose) { }

    public static void Filter(Predicate<string> filter) { }

    public static void Close(Action closed) { }

    public static void Copy(Action<long> progress) { }
}

public static class Questions
{
    public static void Retry(Func<CancellationToken, ValueTask<bool>> retry) { }

    public static void Rename(Func<string, CancellationToken, ValueTask<bool>> rename) { }

    public static void Replace(Func<Found, Found, CancellationToken, ValueTask<bool>> replace) { }
}
