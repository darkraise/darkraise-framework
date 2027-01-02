using Darkraise.Archives.Compression;
using Darkraise.Imaging;

namespace Darkraise.Archives.Reading;

/// <summary>The content of an entry as its reader sees it: no longer than told, and tested at its end.</summary>
internal sealed class EntryStream(OpenedEntry entry, ArchiveOptions options, CancellationToken cancellationToken) : DecodingStream
{
    private long _length;
    private bool _isEnded;
    private bool _isClosed;

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_isClosed, this);
        if (_isEnded || buffer.IsEmpty)
            return 0;
        cancellationToken.ThrowIfCancellationRequested();
        int read;
        try
        {
            if (entry.Length - _length is { } left && left < buffer.Length)
                buffer = buffer[..(int)left];
            read = buffer.IsEmpty ? 0 : entry.Content.Read(buffer);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or MalformedFileException)
        {
            throw entry.IsEncrypted
                ? ArchivePasswordException.Of("")
                : error as MalformedFileException ?? new MalformedFileException("The entry is damaged.", error);
        }

        _length += read;
        if (_length > options.MaxExpandedBytes)
            throw ArchiveFile.TooLarge(options);
        entry.Checksum?.Append(buffer[..read]);
        if (read == 0 || _length == entry.Length)
            Finish();
        return read;
    }

    internal void End()
    {
        _isClosed = true;
        if (!entry.IsShared)
            entry.Content.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            End();
        base.Dispose(disposing);
    }

    private void Finish()
    {
        _isEnded = true;
        if (_length == entry.Length && HasMore())
            throw new MalformedFileException("The entry is damaged: it has more bytes than the archive says.");
        if (_length == (entry.Length ?? _length) && entry.Checksum?.Matches() != false)
            return;
        throw entry.IsEncrypted
            ? ArchivePasswordException.Of("")
            : new MalformedFileException("The entry is damaged: its length or its checksum is wrong.");
    }

    private bool HasMore()
    {
        try
        {
            return entry.Content.ReadByte() >= 0;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or MalformedFileException)
        {
            // All bytes were there; what is wrong behind them does not matter.
            return false;
        }
    }
}
