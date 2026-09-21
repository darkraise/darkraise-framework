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
    public bool IsOpen => !_disposed && (_array is not null || _handle is not null);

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
                handle.Dispose();
                return HaiOpenOutcome.NotHai;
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
            return HaiOpenOutcome.NotHai;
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

    public void Dispose()
    {
        _disposed = true;
        _handle?.Dispose();
        _handle = null;
    }
}
