// CS0067: the event exists for its type, and nothing raises it.
#pragma warning disable CS0067

using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Surface.Fixtures;

// Public types that come close to a fault and keep the rules S1 to S10: none of these may be reported.
public abstract class AbstractClass;

public static class Logins
{
    public static bool HasPassword => false;

    public static void LogIn(
        RemoteSecret password,
        int maxPasswordLength,
        Func<Found, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null
    ) { }
}

public interface ITree
{
    IReadOnlyList<int> Children { get; }

    IReadOnlyDictionary<string, uint> Modes { get; }

    void Remove(IReadOnlyCollection<string> names);

    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> ListAsync(CancellationToken cancellationToken = default);
}

public sealed record Found(string Path, IReadOnlyList<int> Sizes)
{
    public int Depth { get; init; }
}

public readonly record struct Extent(int Columns, int Rows);

// The equality contract of a record that is open to derived ones is a protected property without a setter.
public abstract record TransferOptions
{
    public int Count { get; set; }
}

public sealed class ListOptions(string path)
{
    public string Path { get; set; } = path;

    public IProgress<long>? Progress { get; set; }

    public Action<string>? Skipped { get; set; }

    public Func<Found, CancellationToken, ValueTask<bool>>? Confirm { get; set; }
}

public sealed class LookupException(string name) : RemoteException("Nothing was found.", isTransient: false)
{
    public string Name { get; } = name;
}

public enum Direction
{
    In = 1,
    Out = 2,
}

public enum LookupOutcome : byte
{
    NotTried,
    Known,
}

public sealed class FailedEventArgs(int code) : EventArgs
{
    public int Code { get; } = code;
}

public sealed class Forward : IAsyncDisposable
{
    public event EventHandler<FailedEventArgs>? Failed;

    public Task Completion { get; } = Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// Only the module calls a verifier, so a token without its default is no fault here.
public sealed class AcceptingVerifier : IHostKeyVerifier
{
    public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
        ValueTask.FromResult(HostKeyDecision.Accept);

    public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<string>>([]);
}

// The interface is .NET's, and so is the result.
public sealed class Copy : ICloneable
{
    public object Clone() => new Copy();
}

// A stream has what its base class has: arrays, a position to set, tokens without a default and both ways to dispose it.
public sealed class ChannelStream : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get; set; }

    public override int Read(byte[] buffer, int offset, int count) => 0;

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(0);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(0);

    public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
