using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Formats;

namespace Darkraise.Win32UI.Imaging;

internal static class WicMetadataBlocks
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    // WIC metadata-format GUIDs (wincodecsdk.h). A JPEG's EXIF arrives as the App1 wrapper while a TIFF's
    // is the bare IFD, so both are accepted as "the EXIF block" — what lands in exif.bin is whichever the
    // source actually had, and WIC re-wraps it for the destination on the way back in.
    private static readonly Guid FormatApp1 = new("8fd3dfc3-f951-492b-817f-69c2e6d9a5b0");
    private static readonly Guid FormatIfd = new("537396c6-2d8a-4bb6-9bf8-2f0a8e2a3adf");
    private static readonly Guid FormatExif = new("1c3c4f9d-b84a-467d-9493-36cfbd59ea57");
    private static readonly Guid FormatXmp = new("bb5acc38-f216-4cec-a6c5-5f6e739763a9");
    private static readonly Guid FormatIptc = new("4fab0914-e129-4087-a1d1-bc812d45a7b5");
    private static readonly Guid FormatApp13 = new("326556a2-f502-4354-9cc0-8e3f48eaf6b5");

    /// <summary>Pulls the EXIF and XMP blocks out of a decoded frame. Best-effort: anything unreadable
    /// simply comes back null, because metadata must never fail an open; only passing the allowance does.</summary>
    public static MetadataBlocks Read(IWICBitmapFrameDecode frame, WicMetadataAllowance allowance)
    {
        if (frame is not IWICMetadataBlockReader blocks)
        {
            return default; // a container with no block store (BMP)
        }

        byte[]? exif = null;
        byte[]? xmp = null;
        try
        {
            if (blocks.GetCount(out uint count) < 0)
            {
                return default;
            }
            for (uint i = 0; i < count; i++)
            {
                if (blocks.GetReaderByIndex(i, out var reader) < 0 || reader is null)
                {
                    continue;
                }
                try
                {
                    if (reader.GetMetadataFormat(out var format) < 0)
                    {
                        continue;
                    }
                    if (format == FormatXmp)
                    {
                        xmp ??= Serialize(reader, allowance);
                    }
                    else if (format == FormatApp1 || format == FormatIfd || format == FormatExif)
                    {
                        exif ??= Serialize(reader, allowance);
                    }
                }
                finally
                {
                    ((ComObject)(object)reader).FinalRelease();
                }
            }
        }
        catch (COMException)
        {
            return new MetadataBlocks(exif, xmp); // keep whatever was already read
        }
        catch (InvalidCastException)
        {
            return new MetadataBlocks(exif, xmp);
        }
        return new MetadataBlocks(exif, xmp);
    }

    /// <summary>The frame's IPTC-IIM block as raw bytes, or null. Best-effort, like <see cref="Read"/>.</summary>
    public static byte[]? ReadIptc(IWICBitmapFrameDecode frame, WicMetadataAllowance allowance)
    {
        if (frame is not IWICMetadataBlockReader blocks)
        {
            return null;
        }
        try
        {
            if (blocks.GetCount(out uint count) < 0)
            {
                return null;
            }
            for (uint i = 0; i < count; i++)
            {
                if (blocks.GetReaderByIndex(i, out var reader) < 0 || reader is null)
                {
                    continue;
                }
                try
                {
                    if (FindIptc(reader, 0, allowance) is { } iptc)
                    {
                        return iptc;
                    }
                }
                finally
                {
                    ((ComObject)(object)reader).FinalRelease();
                }
            }
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        return null;
    }

    // IPTC is never a top-level block: a JPEG nests it as /app13/irb/8bimiptc/iptc and a TIFF as /ifd/iptc, each
    // level an embedded reader held as a VT_UNKNOWN item value. Four levels reach both.
    private const int MaxIptcDepth = 4;

    private static unsafe byte[]? FindIptc(IWICMetadataReader reader, int depth, WicMetadataAllowance allowance)
    {
        if (reader.GetMetadataFormat(out var format) >= 0 && format == FormatIptc)
        {
            return Serialize(reader, allowance);
        }
        if (depth == MaxIptcDepth || reader.GetCount(out uint count) < 0)
        {
            return null;
        }
        for (uint i = 0; i < count; i++)
        {
            var value = default(PropVariant);
            try
            {
                if (reader.GetValueByIndex(i, 0, 0, (nint)(&value)) < 0 || value.Vt != Wic.VtUnknown || value.ValueLow == 0)
                {
                    continue;
                }
                object wrapped = ComWrappers.GetOrCreateObjectForComInstance(
                    (nint)value.ValueLow,
                    CreateObjectFlags.UniqueInstance
                );
                try
                {
                    if (wrapped is IWICMetadataReader nested && FindIptc(nested, depth + 1, allowance) is { } iptc)
                    {
                        return iptc;
                    }
                }
                finally
                {
                    ((ComObject)wrapped).FinalRelease();
                }
            }
            finally
            {
                Wic.PropVariantClear(ref value);
            }
        }
        return null;
    }

    /// <summary>
    /// Puts stored EXIF and XMP blocks onto an encode frame. Best-effort per block: one that will not
    /// load is skipped rather than failing the export.
    /// </summary>
    /// <remarks>
    /// ⚠ The EXIF handler format is CONTAINER-SPECIFIC — a JPEG wraps it in App1 while a TIFF stores the
    /// bare IFD — and the stored bytes are whichever the SOURCE used. Rather than recording which, both
    /// are tried: LoadEx rejects bytes that do not match the handler, so the wrong one simply fails and
    /// the right one takes it. That also means a JPEG's EXIF lands correctly in a TIFF export and back.
    /// </remarks>
    public static void Write(WicFactory factory, IWICBitmapFrameEncode frame, MetadataBlocks blocks, Guid container)
    {
        if (blocks.IsEmpty || frame is not IWICMetadataBlockWriter store)
        {
            return;
        }
        IWICComponentFactory components;
        try
        {
            components = (IWICComponentFactory)factory.Factory;
        }
        catch (InvalidCastException)
        {
            return; // no component factory: the frame keeps whatever the encoder gave it
        }

        if (blocks.Exif is { } exif)
        {
            bool jpegFirst = container == Wic.ContainerFormatJpeg;
            _ =
                TryAdd(components, store, jpegFirst ? FormatApp1 : FormatIfd, exif)
                || TryAdd(components, store, jpegFirst ? FormatIfd : FormatApp1, exif);
        }
        if (blocks.Xmp is { } xmp)
        {
            _ = TryAdd(components, store, FormatXmp, xmp);
        }
    }

    /// <summary>
    /// Puts an IPTC-IIM block onto an encode frame. Best-effort, like <see cref="Write"/>: a JPEG takes it as an APP13
    /// Photoshop resource block (8BIM 0x0404) built here, a TIFF as an IPTC handler loaded with the bare IIM bytes.
    /// </summary>
    public static void WriteIptc(WicFactory factory, IWICBitmapFrameEncode frame, byte[] iim, Guid container)
    {
        if (frame is not IWICMetadataBlockWriter store)
        {
            return;
        }
        IWICComponentFactory components;
        try
        {
            components = (IWICComponentFactory)factory.Factory;
        }
        catch (InvalidCastException)
        {
            return;
        }
        _ =
            container == Wic.ContainerFormatJpeg
                ? TryAdd(components, store, FormatApp13, PhotoshopIptcResource(iim))
                : TryAdd(components, store, FormatIptc, iim);
    }

    // "Photoshop 3.0\0", then one 8BIM resource 0x0404 with an empty, even-padded name and the IIM bytes padded to
    // an even length: the APP13 payload every IPTC-aware JPEG reader looks for.
    private static byte[] PhotoshopIptcResource(byte[] iim)
    {
        ReadOnlySpan<byte> signature = "Photoshop 3.0\0"u8;
        int padded = iim.Length + (iim.Length & 1);
        var payload = new byte[signature.Length + 4 + 2 + 2 + 4 + padded];
        signature.CopyTo(payload);
        int at = signature.Length;
        "8BIM"u8.CopyTo(payload.AsSpan(at));
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(at + 4), 0x0404);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(at + 8), (uint)iim.Length);
        iim.CopyTo(payload, at + 12);
        return payload;
    }

    private static bool TryAdd(IWICComponentFactory components, IWICMetadataBlockWriter store, Guid format, byte[] bytes)
    {
        IWICMetadataWriter? writer = null;
        nint stream = 0;
        try
        {
            if (components.CreateMetadataWriter(format, 0, 0, out writer) < 0 || writer is null)
            {
                return false;
            }
            if (writer is not IWICPersistStream persist)
            {
                return false;
            }
            stream = CreateStream(bytes);
            if (stream == 0 || persist.LoadEx(stream, 0, 0) < 0)
            {
                return false;
            }
            return store.AddWriter(writer) >= 0;
        }
        catch (COMException)
        {
            return false;
        }
        catch (InvalidCastException)
        {
            return false;
        }
        finally
        {
            if (stream != 0)
            {
                Marshal.Release(stream);
            }
            if (writer is not null)
            {
                ((ComObject)(object)writer).FinalRelease();
            }
        }
    }

    private static unsafe nint CreateStream(byte[] bytes)
    {
        fixed (byte* p = bytes)
        {
            return Core.NativeMethods.SHCreateMemStream((nint)p, (uint)bytes.Length);
        }
    }

    // Writes one block into a fresh memory stream and reads the bytes back out. The handler implements
    // IWICPersistStream, so the QI is the whole trick; SaveEx with no options writes the block exactly as
    // it would appear in a file.
    private static byte[]? Serialize(IWICMetadataReader reader, WicMetadataAllowance allowance)
    {
        if (reader is not IWICPersistStream persist)
        {
            return null;
        }
        nint stream = Core.NativeMethods.SHCreateMemStream(0, 0);
        if (stream == 0)
        {
            return null;
        }
        try
        {
            if (persist.SaveEx(stream, 0, false) < 0)
            {
                return null;
            }
            return ReadAll(stream, allowance);
        }
        finally
        {
            Marshal.Release(stream);
        }
    }

    private static unsafe byte[]? ReadAll(nint stream, WicMetadataAllowance allowance)
    {
        var s = (IStream)ComWrappers.GetOrCreateObjectForComInstance(stream, CreateObjectFlags.UniqueInstance);
        try
        {
            if (s.Seek(0, Wic.StreamSeekEnd, out ulong length) < 0 || length == 0)
            {
                return null;
            }
            if (s.Seek(0, Wic.StreamSeekSet, out _) < 0)
            {
                return null;
            }
            byte[] buffer = allowance.Allocate(length, "metadata block");
            unsafe
            {
                fixed (byte* p = buffer)
                {
                    return s.Read((nint)p, (uint)buffer.Length, out uint read) >= 0 && read == buffer.Length ? buffer : null;
                }
            }
        }
        finally
        {
            ((ComObject)(object)s).FinalRelease();
        }
    }
}
