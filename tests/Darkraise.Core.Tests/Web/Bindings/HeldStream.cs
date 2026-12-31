using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Bindings;

// The body of an answer: some text at once, then nothing until a test goes on, ends or breaks it.
internal sealed class HeldStream(string first) : Stream
{
    private readonly Queue<byte[]> _parts = new([Encoding.UTF8.GetBytes(first)]);
    private TaskCompletionSource _more = new();
    private bool _hasEnded;
    private bool _isBroken;

    internal long ReadBytes { get; private set; }

    internal void Give(byte[] part) => Change(() => _parts.Enqueue(part));

    internal void End() => Change(() => _hasEnded = true);

    internal void Break() => Change(() => _isBroken = true);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_parts.Count == 0)
        {
            if (_isBroken)
                throw new NetworkBodyException(NetworkFailure.ConnectionLost, "the connection broke.");
            if (_hasEnded)
                return 0;
            await _more.Task.WaitAsync(cancellationToken);
        }
        byte[] part = _parts.Dequeue();
        int length = Math.Min(part.Length, buffer.Length);
        part.AsSpan(0, length).CopyTo(buffer.Span);
        if (length < part.Length)
            _parts.Enqueue(part[length..]);
        ReadBytes += length;
        return length;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private void Change(Action change)
    {
        change();
        TaskCompletionSource more = _more;
        _more = new TaskCompletionSource();
        more.SetResult();
    }
}
