using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Kf8;

/// <summary>Puts the fragments of a document into its skeleton, mostly each one behind the one before.</summary>
internal sealed class PageBuilder(ReadOnlyMemory<byte> skeleton) : IDisposable
{
    // How many bytes may be moved to put fragments into others.
    private const long MaxMoved = 1L << 28;

    private readonly MemoryStream _done = new();
    private ReadOnlyMemory<byte> _rest = skeleton;
    private long _moved;

    public void Dispose() => _done.Dispose();

    /// <summary>Puts a fragment at a place of what is there already, and gives the place.</summary>
    internal int Insert(int at, ReadOnlySpan<byte> fragment)
    {
        int done = (int)_done.Length;
        if (at >= done)
        {
            int count = Math.Min(at - done, _rest.Length);
            _done.Write(_rest.Span[..count]);
            _rest = _rest[count..];
            at = (int)_done.Length;
            _done.Write(fragment);
            return at;
        }

        _moved += done - at;
        if (_moved > MaxMoved)
            throw new ImageLimitExceededException("The parts of the book's text are put into each other too often.");
        byte[] behind = _done.GetBuffer().AsSpan(at, done - at).ToArray();
        _done.Position = at;
        _done.Write(fragment);
        _done.Write(behind);
        return at;
    }

    /// <summary>The document, with a letter for each byte.</summary>
    internal string Finish()
    {
        _done.Write(_rest.Span);
        return Encoding.Latin1.GetString(_done.GetBuffer(), 0, (int)_done.Length);
    }
}
