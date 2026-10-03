using System;
using System.Buffers.Binary;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

/// <summary>
/// A HAI animation read one frame at a time, either from an open file handle or from a caller's byte
/// array. The file-backed form keeps only the handle resident, so the working set tracks the frames
/// actually viewed rather than the file size — the same shape as the PKG byte source.
///
/// <para>NOT thread-safe. One instance per viewer tab, owned by the UI thread; a background decode opens
/// its own short-lived instance.</para>
/// </summary>
public sealed class HaiSource : IDisposable
{
    internal const uint Magic = 0x04210420u;
    internal const int HeaderSize = 52;

    private readonly string? _path;
    private readonly byte[]? _array;
    private readonly HaiLimits _limits;
    private SafeFileHandle? _handle;
    private bool _disposed;
    private bool _closedArray;

    private HaiSource(string? path, byte[]? array, SafeFileHandle? handle, HaiHeader header, long length, HaiLimits limits)
    {
        _path = path;
        _array = array;
        _handle = handle;
        _limits = limits;
        Header = header;
        Length = length;
    }

    public HaiHeader Header { get; private set; }

    public int FrameCount => Header.Count;

    /// <summary>Total bytes of the underlying file or array.</summary>
    public long Length { get; private set; }

    public long TrailingOffset => HeaderSize + (long)Header.Count * Header.FrameSize;

    public long TrailingLength => Math.Max(0, Length - TrailingOffset);

    /// <summary>False once <see cref="Close"/> or <see cref="Dispose"/> has run. Metadata stays readable.</summary>
    public bool IsOpen => !_disposed && !_closedArray && (_array is not null || _handle is not null);

    private int PixelBytes => checked(Header.Width * Header.Height);

    public static HaiOpenOutcome TryOpen(byte[] bytes, HaiLimits limits, out HaiSource? source)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        source = null;
        var outcome = ReadHeader(bytes.AsSpan(), bytes.LongLength, limits, out var header);
        if (outcome != HaiOpenOutcome.Ok)
            return outcome;
        source = new HaiSource(path: null, array: bytes, handle: null, header, bytes.LongLength, limits);
        return HaiOpenOutcome.Ok;
    }

    public static HaiOpenOutcome TryOpen(string path, HaiLimits limits, out HaiSource? source)
    {
        ArgumentNullException.ThrowIfNull(path);
        source = null;
        SafeFileHandle? handle = null;
        try
        {
            // FileShare.Delete matters as much as Read: the editor replaces the file it is reading, and a
            // thumbnail decode may hold its own handle on the same path at that moment.
            handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                FileOptions.RandomAccess
            );
            long length = RandomAccess.GetLength(handle);
            if (length < HeaderSize)
            {
                Span<byte> prefix = stackalloc byte[(int)length];
                ReadExactlyAt(handle, prefix, 0);
                handle.Dispose();
                return ShortSourceOutcome(prefix);
            }
            Span<byte> head = stackalloc byte[HeaderSize];
            ReadExactlyAt(handle, head, 0);
            var outcome = ReadHeader(head, length, limits, out var header);
            if (outcome != HaiOpenOutcome.Ok)
            {
                handle.Dispose();
                return outcome;
            }
            source = new HaiSource(path, array: null, handle, header, length, limits);
            return HaiOpenOutcome.Ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            handle?.Dispose();
            return HaiOpenOutcome.Io;
        }
    }

    private static HaiOpenOutcome ReadHeader(ReadOnlySpan<byte> head, long length, HaiLimits limits, out HaiHeader header)
    {
        header = null!;
        if (head.Length < HeaderSize || length < HeaderSize)
            return ShortSourceOutcome(head[..(int)Math.Min(head.Length, length)]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(head) != Magic)
            return HaiOpenOutcome.NotHai;

        int width = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(head[8..]);
        int rowBytes = BinaryPrimitives.ReadInt32LittleEndian(head[12..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(head[16..]);
        int frameSize = BinaryPrimitives.ReadInt32LittleEndian(head[20..]);
        uint r1 = BinaryPrimitives.ReadUInt32LittleEndian(head[24..]);
        uint r2 = BinaryPrimitives.ReadUInt32LittleEndian(head[28..]);
        uint r3 = BinaryPrimitives.ReadUInt32LittleEndian(head[32..]);
        uint r4 = BinaryPrimitives.ReadUInt32LittleEndian(head[36..]);
        uint r5 = BinaryPrimitives.ReadUInt32LittleEndian(head[40..]);
        uint r6 = BinaryPrimitives.ReadUInt32LittleEndian(head[44..]);
        int palSize = BinaryPrimitives.ReadInt32LittleEndian(head[48..]);

        // Zero frames is rejected here although HaiReader accepts it: every consumer of this type shows a
        // frame, and an animation with none of them has nothing to show.
        if (width <= 0 || height <= 0 || count <= 0 || frameSize <= 0 || palSize <= 0)
            return HaiOpenOutcome.MalformedHeader;
        if (count > limits.MaxFrames)
            return HaiOpenOutcome.TooManyFrames;
        if (palSize > limits.MaxPaletteBytes)
            return HaiOpenOutcome.PaletteTooLarge;

        long pixels = (long)width * height;
        if (pixels > limits.MaxPixelsPerFrame)
            return HaiOpenOutcome.FrameTooLarge;
        if (frameSize < pixels + palSize)
            return HaiOpenOutcome.MalformedHeader;
        if (HeaderSize + (long)count * frameSize > length)
            return HaiOpenOutcome.MalformedHeader;

        header = new HaiHeader(width, height, rowBytes, count, frameSize, r1, r2, r3, r4, r5, r6, palSize);
        return HaiOpenOutcome.Ok;
    }

    // A source too short for the header is still a HAI when it starts with the magic: truncated, not foreign.
    private static HaiOpenOutcome ShortSourceOutcome(ReadOnlySpan<byte> prefix) =>
        prefix.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(prefix) == Magic
            ? HaiOpenOutcome.MalformedHeader
            : HaiOpenOutcome.NotHai;

    /// <summary>Fills <paramref name="destination"/> completely. A single positioned read may legitimately
    /// return fewer bytes than asked for, so this loops and fails only on premature EOF.</summary>
    private static void ReadExactlyAt(SafeFileHandle handle, Span<byte> destination, long offset)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int n = RandomAccess.Read(handle, destination[total..], offset + total);
            if (n == 0)
                throw new EndOfStreamException(
                    $"HAI source ended {destination.Length - total} bytes early at offset {offset + total}."
                );
            total += n;
        }
    }

    private long FrameOffset(int index) => HeaderSize + (long)index * Header.FrameSize;

    /// <summary>Reads one frame's indices and palette. False for an out-of-range index or a closed source;
    /// throws only when the underlying file is truncated or unreadable.</summary>
    public bool TryReadFrame(int index, out HaiFrame? frame)
    {
        frame = null;
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (index < 0 || index >= Header.Count || !IsOpen)
            return false;

        int pixels = PixelBytes;
        var indices = new byte[pixels];
        var palette = new byte[Header.PalSize];
        long at = FrameOffset(index);
        ReadInto(indices, at);
        ReadInto(palette, at + pixels);
        frame = new HaiFrame(indices, palette);
        return true;
    }

    /// <summary>Copies one frame's payload — indices then palette, without the slot's trailing slack —
    /// straight to <paramref name="destination"/>, in chunks, so no whole-frame buffer is needed.</summary>
    public void CopyFrameTo(int index, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Header.Count);
        if (!IsOpen)
            throw new InvalidOperationException("The HAI source is closed.");

        CopyRange(FrameOffset(index), PixelBytes + (long)Header.PalSize, destination);
    }

    /// <summary>Copies the bytes past the counted frames verbatim. Some HAI files carry them and their
    /// meaning is unknown, so they are preserved rather than interpreted.</summary>
    public void CopyTrailingTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (TrailingLength <= 0)
            return;
        if (!IsOpen)
            throw new InvalidOperationException("The HAI source is closed.");

        CopyRange(TrailingOffset, TrailingLength, destination);
    }

    private void CopyRange(long offset, long length, Stream destination)
    {
        var buffer = new byte[Math.Min(length, 81_920)];
        long copied = 0;
        while (copied < length)
        {
            int take = (int)Math.Min(buffer.Length, length - copied);
            ReadInto(buffer.AsSpan(0, take), offset + copied);
            destination.Write(buffer, 0, take);
            copied += take;
        }
    }

    private void ReadInto(Span<byte> destination, long offset)
    {
        if (_array is not null)
        {
            if (offset + destination.Length > _array.LongLength)
                throw new EndOfStreamException("HAI source ended early.");
            _array.AsSpan((int)offset, destination.Length).CopyTo(destination);
            return;
        }
        ReadExactlyAt(_handle ?? throw new InvalidOperationException("The HAI source is closed."), destination, offset);
    }

    /// <summary>Releases the file handle while keeping this instance usable as a metadata carrier. The save
    /// transaction closes before replacing the file it is reading, then reopens.</summary>
    public void Close()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _handle?.Dispose();
        _handle = null;
        _closedArray = _array is not null;
    }

    /// <summary>
    /// Re-acquires the handle and re-validates the header. Returns <see cref="HaiOpenOutcome.Changed"/> when
    /// the file on disk no longer matches the metadata captured at open — width, height, palette size, frame
    /// size, frame count or length — leaving this source CLOSED with the original metadata intact so the
    /// caller can report exactly what it expected. A failed reopen never mutates metadata.
    ///
    /// <para>A file replaced by another process between reopens is not detected: the handle keeps serving the
    /// old contents until the next call. Validating on every frame read would cost a stat per paint.</para>
    /// </summary>
    public HaiOpenOutcome Reopen()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_array is not null)
        {
            _closedArray = false;
            return HaiOpenOutcome.Ok;
        }
        if (_handle is not null)
            return HaiOpenOutcome.Ok;
        if (_path is null)
            return HaiOpenOutcome.Io;

        var outcome = TryOpen(_path, _limits, out var fresh);
        if (outcome != HaiOpenOutcome.Ok || fresh is null)
            return outcome;

        using (fresh)
        {
            var a = Header;
            var b = fresh.Header;
            if (
                a.Width != b.Width
                || a.Height != b.Height
                || a.PalSize != b.PalSize
                || a.FrameSize != b.FrameSize
                || a.Count != b.Count
                || Length != fresh.Length
            )
                return HaiOpenOutcome.Changed;

            // Adopt the handle whose header was validated: a second open could land on a file another
            // process replaced in between, and its header would never be checked.
            _handle = fresh.DetachHandle();
        }

        return HaiOpenOutcome.Ok;
    }

    /// <summary>Hands this instance's handle to another and leaves this one closed. Only <see cref="Reopen"/>
    /// uses it, on a probe instance it created and owns.</summary>
    private SafeFileHandle? DetachHandle()
    {
        var handle = _handle;
        _handle = null;
        return handle;
    }

    public void Dispose()
    {
        _disposed = true;
        _handle?.Dispose();
        _handle = null;
    }
}
