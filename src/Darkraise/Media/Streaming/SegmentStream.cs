namespace Darkraise.Media.Streaming;

/// <summary>Writes one file behind the other, and tells how much each has.</summary>
internal sealed class SegmentStream(Func<string, Stream> create) : Stream
{
    private Stream? _current;

    /// <summary>The bytes of the file that is open.</summary>
    internal long Written { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    internal void Open(string name)
    {
        End();
        _current = create(name) ?? throw new InvalidOperationException($"No stream was given for '{name}'.");
        Written = 0;
    }

    internal void End()
    {
        Stream? current = _current;
        _current = null;
        current?.Dispose();
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        (_current ?? throw new InvalidOperationException("No file is open.")).Write(buffer);
        Written += buffer.Length;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            End();
        base.Dispose(disposing);
    }
}
