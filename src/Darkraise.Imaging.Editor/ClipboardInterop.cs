using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The Win32 clipboard behind <see cref="IClipboardTransport"/>: it opens the clipboard, moves bytes and
/// closes it. The format preference order, the source-to-codec format mapping and the retry policy all
/// live in <see cref="ClipboardService"/> so they stay headless-testable, and none of them is repeated
/// here.
/// </summary>
/// <param name="ownerWindow">
/// The window <c>OpenClipboard</c> is given, read on every call rather than captured: <c>EmptyClipboard</c>
/// assigns clipboard ownership to whichever window has it open, so a stale handle would hand ownership to a
/// destroyed window. A provider that returns <see cref="IntPtr.Zero"/> still reads and writes, but another
/// program can take the clipboard away in the middle of either, and it stays unowned — no window then receives
/// <c>WM_DESTROYCLIPBOARD</c> and no consumer can attribute the content to darkfoto, so the shell threads its
/// real window in.
/// </param>
public sealed partial class ClipboardInterop(Func<IntPtr> ownerWindow) : IClipboardTransport
{
    private const uint CfBitmap = 2;
    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint CfHdrop = 15;
    private const uint CfDibV5 = 17;
    private const uint GmemMoveable = 0x0002;
    private const uint DibRgbColors = 0;
    private const uint BiRgb = 0;

    /// <summary>
    /// The registered name every browser and image editor agrees on for clipboard PNG; there is no
    /// predefined CF_* constant for it. Zero when the atom table is exhausted, which is treated as "this
    /// machine cannot carry PNG on its clipboard" rather than as a failure.
    /// </summary>
    private static readonly uint PngFormat = RegisterClipboardFormatW("PNG");

    private readonly Func<IntPtr> _ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));

    /// <summary>
    /// Answers from the format list alone, which needs no open — so a clipboard another process is holding
    /// reads as "nothing offered" instead of throwing, which is what lets this gate a menu item. Windows
    /// synthesizes CF_DIB, CF_DIBV5 and CF_BITMAP from one another, so more of them can be reported than any
    /// producer actually wrote.
    /// </summary>
    public IReadOnlyList<ClipboardSourceFormat> AvailableFormats()
    {
        var formats = new List<ClipboardSourceFormat>(5);
        if (PngFormat != 0 && IsClipboardFormatAvailable(PngFormat))
            formats.Add(ClipboardSourceFormat.Png);
        if (IsClipboardFormatAvailable(CfDibV5))
            formats.Add(ClipboardSourceFormat.DibV5);
        if (IsClipboardFormatAvailable(CfDib))
            formats.Add(ClipboardSourceFormat.Dib);
        if (IsClipboardFormatAvailable(CfBitmap))
            formats.Add(ClipboardSourceFormat.Bitmap);
        if (IsClipboardFormatAvailable(CfHdrop))
            formats.Add(ClipboardSourceFormat.HdropPaths);
        return formats;
    }

    public ReadOnlyMemory<byte> ReadBytes(ClipboardSourceFormat format)
    {
        if (format == ClipboardSourceFormat.HdropPaths)
            throw new ArgumentOutOfRangeException(nameof(format), format, "CF_HDROP carries paths, not bytes; use ReadPaths.");

        Open();
        try
        {
            return format == ClipboardSourceFormat.Bitmap ? ReadBitmapAsDibV5() : ReadGlobal(NativeFormat(format));
        }
        finally
        {
            CloseClipboard();
        }
    }

    public ImmutableArray<string> ReadPaths()
    {
        Open();
        try
        {
            IntPtr drop = GetClipboardData(CfHdrop);
            if (drop == IntPtr.Zero)
                throw Vanished("CF_HDROP");

            uint count = DragQueryFile(drop, 0xFFFFFFFF, IntPtr.Zero, 0);
            var paths = ImmutableArray.CreateBuilder<string>((int)count);
            for (uint i = 0; i < count; i++)
            {
                uint length = DragQueryFile(drop, i, IntPtr.Zero, 0);
                if (length == 0)
                    continue;
                var buffer = new char[length + 1]; // the reported length excludes the terminator
                uint written = QueryName(drop, i, buffer);
                if (written != 0)
                    paths.Add(new string(buffer, 0, (int)written));
            }
            return paths.ToImmutable();
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// One open/close around every format, which is the only atomicity Win32 offers: no other process can
    /// read the clipboard while it is held open, so nothing observes a half-written set.
    /// </summary>
    public void WriteTransaction(ClipboardPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Open();
        try
        {
            if (!EmptyClipboard())
                throw Refused("EmptyClipboard");
            Publish(PngFormat, payload.Png);
            Publish(CfDibV5, payload.DibV5);
            Publish(CfDib, payload.Dib);
        }
        finally
        {
            CloseClipboard();
        }
    }

    public string? ReadText()
    {
        if (!IsClipboardFormatAvailable(CfUnicodeText))
            return null;
        Open();
        try
        {
            // The handle belongs to the clipboard; it is read through and never freed here.
            IntPtr handle = GetClipboardData(CfUnicodeText);
            if (handle == IntPtr.Zero)
                return null;
            IntPtr locked = GlobalLock(handle);
            if (locked == IntPtr.Zero)
                throw Refused("GlobalLock");
            try
            {
                // Another program wrote this block and may have left off the terminator, so never scan past its size.
                int length = (int)Math.Min(GlobalSize(handle) / sizeof(char), int.MaxValue / sizeof(char));
                string text = Marshal.PtrToStringUni(locked, length);
                int end = text.IndexOf('\0');
                return end < 0 ? text : text[..end];
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public void WriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // The terminating NUL CF_UNICODETEXT requires is the array's last two bytes, left zero.
        var bytes = new byte[(text.Length + 1) * sizeof(char)];
        System.Text.Encoding.Unicode.GetBytes(text.AsSpan(), bytes);
        Open();
        try
        {
            if (!EmptyClipboard())
                throw Refused("EmptyClipboard");
            Publish(CfUnicodeText, bytes);
        }
        finally
        {
            CloseClipboard();
        }
    }

    private void Open()
    {
        if (!OpenClipboard(_ownerWindow()))
            throw Refused("OpenClipboard");
    }

    private static void Publish(uint format, ReadOnlyMemory<byte> bytes)
    {
        if (format == 0 || bytes.IsEmpty)
            return;

        IntPtr block = GlobalAlloc(GmemMoveable, (nuint)bytes.Length);
        if (block == IntPtr.Zero)
            throw new InsufficientMemoryException($"GlobalAlloc could not reserve {bytes.Length} bytes for the clipboard.");

        bool handedOver = false;
        try
        {
            IntPtr target = GlobalLock(block);
            if (target == IntPtr.Zero)
                throw Refused("GlobalLock");
            try
            {
                Copy(bytes.Span, target);
            }
            finally
            {
                GlobalUnlock(block);
            }

            if (SetClipboardData(format, block) == IntPtr.Zero)
                throw Refused("SetClipboardData");
            handedOver = true;
        }
        finally
        {
            // SetClipboardData transfers ownership to the system, so the block is freed only when it never
            // got there.
            if (!handedOver)
                GlobalFree(block);
        }
    }

    private static byte[] ReadGlobal(uint format)
    {
        if (format == 0)
            throw Vanished("PNG");

        // The handle belongs to the clipboard; it is read through and never freed here.
        IntPtr handle = GetClipboardData(format);
        if (handle == IntPtr.Zero)
            throw Vanished(format.ToString(System.Globalization.CultureInfo.InvariantCulture));

        nuint size = GlobalSize(handle);
        if (size == 0)
            throw Vanished(format.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (size > int.MaxValue)
            throw new MalformedFileException($"The clipboard payload of {size} bytes exceeds the addressable buffer size.");

        IntPtr locked = GlobalLock(handle);
        if (locked == IntPtr.Zero)
            throw Refused("GlobalLock");
        try
        {
            var bytes = new byte[(int)size];
            Marshal.Copy(locked, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    /// <summary>
    /// CF_BITMAP has no codec form: the handle is an HBITMAP, not memory, so it is read out with GetDIBits
    /// and re-encoded as the DIBV5 bytes <see cref="ClipboardService"/> hands the codec.
    /// </summary>
    private static byte[] ReadBitmapAsDibV5()
    {
        IntPtr bitmap = GetClipboardData(CfBitmap);
        if (bitmap == IntPtr.Zero)
            throw Vanished("CF_BITMAP");

        var shape = default(Bitmap);
        if (GetObjectW(bitmap, Marshal.SizeOf<Bitmap>(), ref shape) == 0)
            throw Refused("GetObject");
        int width = shape.Width;
        int height = shape.Height;
        if (width <= 0 || height <= 0)
            throw Vanished("CF_BITMAP");
        long bytes = (long)width * height * 4;
        if (bytes > int.MaxValue)
            throw new MalformedFileException($"The clipboard bitmap of {width}x{height} exceeds the addressable buffer size.");

        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
            throw Refused("GetDC");
        try
        {
            // Negative height asks for top-down rows, which is the order DibV5.Encode reads.
            var request = new BitmapInfoHeader
            {
                Size = 40,
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            };
            var pixels = new byte[(int)bytes];
            if (GetDIBits(screen, bitmap, 0, (uint)height, pixels, ref request, DibRgbColors) == 0)
                throw Refused("GetDIBits");

            // A device-dependent bitmap has no alpha channel and GetDIBits leaves that byte at zero, while
            // DIBV5 declares an alpha mask — passing the zeroes through would publish a fully transparent
            // image.
            for (int i = 3; i < pixels.Length; i += 4)
                pixels[i] = 0xFF;

            return DibV5.Encode(pixels, new SizeI(width, height));
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static unsafe uint QueryName(IntPtr drop, uint index, char[] buffer)
    {
        fixed (char* target = buffer)
            return DragQueryFile(drop, index, (IntPtr)target, (uint)buffer.Length);
    }

    private static unsafe void Copy(ReadOnlySpan<byte> source, IntPtr destination) =>
        source.CopyTo(new Span<byte>(destination.ToPointer(), source.Length));

    private static uint NativeFormat(ClipboardSourceFormat format) =>
        format switch
        {
            ClipboardSourceFormat.Png => PngFormat,
            ClipboardSourceFormat.DibV5 => CfDibV5,
            ClipboardSourceFormat.Dib => CfDib,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };

    private static ClipboardBusyException Refused(string call) =>
        new($"The Win32 clipboard refused {call}.", new Win32Exception(Marshal.GetLastPInvokeError()));

    /// <summary>
    /// The clipboard changed between the probe that offered a format and the read that wanted it. That is
    /// the same transient condition a locked clipboard is, so it travels as the same exception and
    /// <see cref="ClipboardService"/>'s retry answers both.
    /// </summary>
    private static ClipboardBusyException Vanished(string format) => new($"The clipboard no longer carries {format}.");

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr SetClipboardData(uint format, IntPtr handle);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr GetClipboardData(uint format);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint RegisterClipboardFormatW(string name);

    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")]
    private static partial uint DragQueryFile(IntPtr drop, uint index, IntPtr buffer, uint length);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int GetObjectW(IntPtr handle, int size, ref Bitmap target);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int GetDIBits(
        IntPtr hdc,
        IntPtr bitmap,
        uint start,
        uint lines,
        byte[] bits,
        ref BitmapInfoHeader header,
        uint usage
    );

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalFree(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalLock(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nuint GlobalSize(IntPtr handle);
}
