using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Imaging;

// Minimal source-generated Windows Imaging Component surface (NFR-12: NativeAOT, zero runtime codegen),
// mirroring the DirectWrite interop in Graphics/Direct2D/DWrite*.cs. Every interface inherits IUnknown (slots 0-2,
// supplied by the generator) — the leaf interfaces here inherit IWICBitmapSource, whose five members hold
// slots 3-7 so a derived method lands at slot 8. Members are declared in EXACT wincodec.h vtable order up
// to the last method this stage calls; earlier uncalled methods are zero-parameter slot-holders, because
// an uncalled COM method still occupies exactly one slot and a skipped slot corrupts every later offset.
// All methods are [PreserveSig] returning the raw HRESULT so each call is checked explicitly (>= 0) and
// no by-copy return is mistaken for an error code. Interfaces handed out get a wrapper of their own, because
// ComObject.FinalRelease does nothing on the shared wrappers of the default marshaller, and a decoder kept until a
// finalizer runs keeps its whole copy of the file.
internal static partial class Wic
{
    internal const int ClsctxInprocServer = 0x1;
    internal const int CoinitMultithreaded = 0x0;
    internal const int WicDecodeMetadataCacheOnDemand = 0;
    internal const ushort VtR4 = 4;
    internal const ushort VtUi1 = 17;
    internal const ushort VtUi2 = 18;
    internal const ushort VtUnknown = 13;

    // WICBitmapEncoderNoCache — the frame streams straight into the output IStream (no scratch cache).
    internal const int WicBitmapEncoderNoCache = 2;
    internal const int StreamSeekSet = 0;
    internal const int StreamSeekEnd = 2;
    internal const uint PropBag2TypeData = 1;

    // WICTiffCompressionOption values for the TIFF encoder's TiffCompressionMethod property.
    internal const byte TiffCompressionNone = 1;
    internal const byte TiffCompressionLzw = 4;
    internal const byte TiffCompressionZip = 6;

    // WICJpegYCrCbSubsamplingOption values for the JPEG encoder's JpegYCrCbSubsampling property.
    internal const byte JpegSubsampling420 = 1;
    internal const byte JpegSubsampling422 = 2;
    internal const byte JpegSubsampling444 = 3;

    // WICImagingFactory2-safe classic CLSID (wincodec) creating a v1 IWICImagingFactory; supported on every
    // target Windows and used by WicNetCore-style interop. The Queried interface IID is the v1 factory.
    internal static readonly Guid ClsidWicImagingFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    internal static readonly Guid IidWicImagingFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");

    // Canonical ingest targets: 8bpc sources convert to 32bpp BGRA (engine tile order); >8bpc sources
    // convert to 64bpp RGBA and are swizzled R<->B into the BGRA16 tile order during ingest. The 64bpp
    // RGBA GUID is the classic wincodec value the default format converter actually supports as a target
    // (the later 161868a5 RGBA GUID returns WINCODEC_ERR_COMPONENTNOTFOUND from IWICFormatConverter).
    internal static readonly Guid PixelFormat32bppBGRA = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");
    internal static readonly Guid PixelFormat32bppPBGRA = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    internal static readonly Guid PixelFormat64bppRGBA = new("6fddc324-4e03-4bfe-b185-3d77768dc916");

    // 24bppBGR is the JPEG encoder's native RGB format (WIC's JPEG frame does not accept 32bppBGRA); the
    // BGRA8 tile buffer drops its alpha byte into this on encode.
    internal static readonly Guid PixelFormat24bppBGR = new("6fddc324-4e03-4bfe-b185-3d77768dc90c");

    // WIC container-format GUIDs (wincodec.h) selecting the encoder produced by CreateEncoder.
    internal static readonly Guid ContainerFormatPng = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    internal static readonly Guid ContainerFormatJpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    internal static readonly Guid ContainerFormatTiff = new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");
    internal static readonly Guid ContainerFormatBmp = new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");
    internal static readonly Guid ContainerFormatGif = new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");

    // HEIF is the container for both .heic (HEVC) and .avif (AV1) — WIC exposes no distinct AVIF
    // container GUID; the two are distinguished by the installed Store extension, not the container
    // (doc 10 §WIC codec layer). A CreateDecoder on this GUID succeeds only when a HEIF decoder is
    // registered (the HEVC Image Extensions / AV1 Video Extension), so it doubles as the installed probe.
    internal static readonly Guid ContainerFormatHeif = new("e1e62521-6787-405b-a339-500715b5763f");

    [LibraryImport("ole32.dll")]
    internal static partial int CoInitializeEx(nint reserved, int coInit);

    [LibraryImport("ole32.dll")]
    internal static partial int CoCreateInstance(in Guid clsid, nint outer, int context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    internal static partial int PropVariantClear(ref PropVariant pv);
}

// PROPBAG2 (x64, natural alignment = 40 bytes): dwType(4) + vt(2) + cfType(2) + dwHint(4) + pad(4) +
// pstrName LPOLESTR(8) + CLSID(16). Passed by pointer to IPropertyBag2.Write; the name string is
// caller-allocated CoTaskMem freed after the call.
[StructLayout(LayoutKind.Sequential)]
internal struct PropBag2
{
    public uint DwType;
    public ushort Vt;
    public ushort CfType;
    public uint DwHint;
    public nint Name;
    public Guid Clsid;
}

// WICRect — INT X/Y/Width/Height; passed by pointer to CopyPixels to select a band of the source.
[StructLayout(LayoutKind.Sequential)]
internal struct WicRect
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
}

// PROPVARIANT (x64 = 24 bytes): vt (2) + three reserved WORDs (6) + a 16-byte union. VT_UI2's uiVal occupies
// the low two bytes of the union and VT_UNKNOWN's punkVal its first pointer. PropVariantClear frees any union-owned allocation.
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort Vt;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public ulong ValueLow;
    public ulong ValueHigh;

    public readonly ushort AsU16 => (ushort)ValueLow;
}

// IWICImagingFactory (v1) — CreateDecoderFromStream (slot 4), CreateEncoder (slot 8), and
// CreateFormatConverter (slot 10) are used; slots 3, 5-7, 9 are holders. Full wincodec.h order:
// CreateDecoderFromFilename, CreateDecoderFromStream, CreateDecoderFromFileHandle, CreateComponentInfo,
// CreateDecoder, CreateEncoder, CreatePalette, CreateFormatConverter, ...
[GeneratedComInterface]
[Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70")]
internal partial interface IWICImagingFactory
{
    [PreserveSig]
    int CreateDecoderFromFilename(); // slot 3

    [PreserveSig]
    int CreateDecoderFromStream(
        nint stream,
        nint vendorGuid, // NULL => no vendor preference
        int metadataOptions,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICBitmapDecoder>))] out IWICBitmapDecoder decoder
    ); // slot 4

    [PreserveSig]
    int CreateDecoderFromFileHandle(); // slot 5

    [PreserveSig]
    int CreateComponentInfo(); // slot 6

    [PreserveSig]
    int CreateDecoder(
        in Guid containerFormat,
        nint vendorGuid, // NULL => no vendor preference
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICBitmapDecoder>))] out IWICBitmapDecoder decoder
    ); // slot 7

    [PreserveSig]
    int CreateEncoder(
        in Guid containerFormat,
        nint vendorGuid, // NULL => no vendor preference
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICBitmapEncoder>))] out IWICBitmapEncoder encoder
    ); // slot 8

    [PreserveSig]
    int CreatePalette(); // slot 9

    [PreserveSig]
    int CreateFormatConverter(
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICFormatConverter>))] out IWICFormatConverter converter
    ); // slot 10

    [PreserveSig]
    int CreateBitmapScaler(); // slot 11

    [PreserveSig]
    int CreateBitmapClipper(); // slot 12

    [PreserveSig]
    int CreateBitmapFlipRotator(); // slot 13

    [PreserveSig]
    int CreateStream(); // slot 14

    [PreserveSig]
    int CreateColorContext(out nint context); // slot 15

    // Slots 16-27 complete IWICImagingFactory's vtable in wincodec.h order. None is called; they exist
    // so IWICComponentFactory's own methods land at the right offsets below. A skipped slot here would
    // silently point CreateMetadataWriter at whatever sits next in the table.
    [PreserveSig]
    int CreateColorTransformer(); // slot 16

    [PreserveSig]
    int CreateBitmap(); // slot 17

    [PreserveSig]
    int CreateBitmapFromSource(); // slot 18

    [PreserveSig]
    int CreateBitmapFromSourceRect(); // slot 19

    [PreserveSig]
    int CreateBitmapFromMemory(); // slot 20

    [PreserveSig]
    int CreateBitmapFromHBITMAP(); // slot 21

    [PreserveSig]
    int CreateBitmapFromHICON(); // slot 22

    [PreserveSig]
    int CreateComponentEnumerator(); // slot 23

    [PreserveSig]
    int CreateFastMetadataEncoderFromDecoder(); // slot 24

    [PreserveSig]
    int CreateFastMetadataEncoderFromFrameDecode(); // slot 25

    [PreserveSig]
    int CreateQueryWriter(); // slot 26

    [PreserveSig]
    int CreateQueryWriterFromReader(); // slot 27
}

// IWICBitmapDecoder — GetFrameCount (slot 12) and GetFrame (slot 13) are used; slots 3-11 are holders.
[GeneratedComInterface]
[Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf")]
internal partial interface IWICBitmapDecoder
{
    [PreserveSig]
    int QueryCapability(); // slot 3

    [PreserveSig]
    int Initialize(); // slot 4

    [PreserveSig]
    int GetContainerFormat(); // slot 5

    [PreserveSig]
    int GetDecoderInfo(); // slot 6

    [PreserveSig]
    int CopyPalette(); // slot 7

    [PreserveSig]
    int GetMetadataQueryReader(); // slot 8

    [PreserveSig]
    int GetPreview(); // slot 9

    [PreserveSig]
    int GetColorContexts(); // slot 10

    [PreserveSig]
    int GetThumbnail(); // slot 11

    [PreserveSig]
    int GetFrameCount(out uint count); // slot 12

    [PreserveSig]
    int GetFrame(
        uint index,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICBitmapFrameDecode>))] out IWICBitmapFrameDecode frame
    ); // slot 13
}

// IWICBitmapSource — the shared base (slots 3-7). GetSize/GetPixelFormat/CopyPixels are used; GetResolution
// and CopyPalette are holders. Both leaf interfaces below inherit this so their own methods start at slot 8.
[GeneratedComInterface]
[Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94")]
internal partial interface IWICBitmapSource
{
    [PreserveSig]
    int GetSize(out uint width, out uint height); // slot 3

    [PreserveSig]
    int GetPixelFormat(out Guid pixelFormat); // slot 4

    [PreserveSig]
    int GetResolution(); // slot 5

    [PreserveSig]
    int CopyPalette(); // slot 6

    [PreserveSig]
    int CopyPixels(nint rect, uint stride, uint bufferSize, nint buffer); // slot 7
}

// IWICBitmapFrameDecode : IWICBitmapSource — GetMetadataQueryReader (slot 8) is the only own method used.
// The reader is returned as a raw pointer: containers without EXIF metadata can return a failure HRESULT,
// and a [PreserveSig] out-interface param is marshaled (QI-verified) unconditionally, so the caller wraps
// the pointer manually only after checking the HRESULT.
[GeneratedComInterface]
[Guid("3b16811b-6a43-4ec9-a813-3d930c13b940")]
internal partial interface IWICBitmapFrameDecode : IWICBitmapSource
{
    [PreserveSig]
    int GetMetadataQueryReader(out nint reader); // slot 8

    // Called twice: once with count 0 to learn the actual number, then with allocated contexts. A
    // frame with zero contexts is untagged, which is ordinary and not an error. The contexts arrive
    // as raw pointers for the same reason the reader above does.
    [PreserveSig]
    unsafe int GetColorContexts(uint count, nint* contexts, out uint actual); // slot 9
}

// IWICColorContext — GetType (slot 6) and GetProfileBytes (slot 7) are used; slots 3-5 and 8 are
// holders. A context is either an ICC profile or a bare EXIF colour-space number, and only the
// former has profile bytes to read.
[GeneratedComInterface]
[Guid("3c613a02-34b2-44ea-9a7c-45aea9c6fd6d")]
internal partial interface IWICColorContext
{
    [PreserveSig]
    int InitializeFromFilename(); // slot 3

    [PreserveSig]
    int InitializeFromMemory(); // slot 4

    [PreserveSig]
    int InitializeFromExifColorSpace(); // slot 5

    [PreserveSig]
    int GetType(out uint type); // slot 6

    [PreserveSig]
    unsafe int GetProfileBytes(uint count, byte* buffer, out uint actual); // slot 7

    [PreserveSig]
    int GetExifColorSpace(out uint value); // slot 8
}

// IWICFormatConverter : IWICBitmapSource — Initialize (slot 8) is the only own method used; it takes the
// source as an IWICBitmapSource (the frame is passed here and QI'd by the marshaller).
[GeneratedComInterface]
[Guid("00000301-a8f2-4877-ba0a-fd2b6645fb94")]
internal partial interface IWICFormatConverter : IWICBitmapSource
{
    [PreserveSig]
    int Initialize(
        IWICBitmapSource source,
        in Guid dstFormat,
        int dither,
        nint palette,
        double alphaThresholdPercent,
        int paletteTranslate
    ); // slot 8
}

// IWICMetadataQueryReader — GetMetadataByName (slot 5) reads EXIF orientation by container-specific path;
// GetContainerFormat and GetLocation are holders. Utf16 marshals the LPCWSTR query path.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("30989668-e1c9-4597-b395-458eedb808df")]
internal partial interface IWICMetadataQueryReader
{
    // Which container the metadata belongs to, which is what decides the query-path grammar for it
    // ("/app1/ifd/..." in a JPEG, "/ifd/..." in a TIFF). Bound for real rather than left a holder
    // because the cross-container rebuild has to address the SOURCE by its own grammar.
    [PreserveSig]
    int GetContainerFormat(out Guid container); // slot 3

    [PreserveSig]
    int GetLocation(); // slot 4

    [PreserveSig]
    int GetMetadataByName(string name, ref PropVariant value); // slot 5
}

// IWICMetadataQueryWriter : IWICMetadataQueryReader — SetMetadataByName (slot 7) writes the EXIF orientation
// tag or an opaque metadata block on the encode frame; RemoveMetadataByName (slot 8) strips one. The base
// declares three methods (slots 3-5), so the generator places this interface's first method at slot 6:
// GetEnumerator (slot 6, holder — it is the READER's fourth method in wincodecsdk.h) then SetMetadataByName
// (slot 7). The PROPVARIANT is const (in) — the writer copies it.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("a721791a-0def-4d06-bd91-2118bf1db10b")]
internal partial interface IWICMetadataQueryWriter : IWICMetadataQueryReader
{
    [PreserveSig]
    int GetEnumerator(); // slot 6

    [PreserveSig]
    int SetMetadataByName(string name, in PropVariant value); // slot 7

    [PreserveSig]
    int RemoveMetadataByName(string name); // slot 8
}

// IWICMetadataBlockReader — the per-frame metadata store as opaque blocks (wincodecsdk.h). Declared only as
// the source-side identity for InitializeFromBlockReader; all four methods are holders. Obtained by QI from
// a decode frame (the RCW cast performs the QI).
[GeneratedComInterface]
[Guid("feaa2a8d-b3f3-43e4-b25c-d1de990a1ae1")]
internal partial interface IWICMetadataBlockReader
{
    [PreserveSig]
    int GetContainerFormat(out Guid container); // slot 3

    // GetCount and GetReaderByIndex are bound for real so individual blocks can be pulled out as BYTES
    // (doc 10's metadata/exif.bin and metadata/xmp.xml entries). InitializeFromBlockReader only ever
    // moves a whole store frame-to-frame and cannot serialise one.
    [PreserveSig]
    int GetCount(out uint count); // slot 4

    [PreserveSig]
    int GetReaderByIndex(
        uint index,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICMetadataReader>))] out IWICMetadataReader reader
    ); // slot 5

    [PreserveSig]
    int GetEnumerator(); // slot 6
}

// IWICMetadataReader — one metadata block. Its FORMAT tells EXIF from XMP; the bytes come out through
// IWICPersistStream, which every WIC metadata handler also implements. GetCount and GetValueByIndex walk a
// block's items, where an embedded block (IPTC inside APP13's IRB, inside a TIFF IFD) is a VT_UNKNOWN value
// holding its own reader.
[GeneratedComInterface]
[Guid("9204fe99-d8fc-4fd5-a001-9536b067a899")]
internal partial interface IWICMetadataReader
{
    [PreserveSig]
    int GetMetadataFormat(out Guid format); // slot 3

    [PreserveSig]
    int GetMetadataHandlerInfo(); // slot 4

    [PreserveSig]
    int GetCount(out uint count); // slot 5

    [PreserveSig]
    int GetValueByIndex(uint index, nint schema, nint id, nint value); // slot 6: PROPVARIANT* each, null to skip

    [PreserveSig]
    int GetValue(); // slot 7

    [PreserveSig]
    int GetEnumerator(); // slot 8
}

// IWICPersistStream : IPersistStream : IPersist — the seam that turns a metadata block into bytes and
// back. IPersist contributes GetClassID (slot 3); IPersistStream contributes IsDirty, Load, Save and
// GetSizeMax (slots 4-7); this interface adds LoadEx and SaveEx (slots 8-9). Every slot before them is
// a holder, and the order is what makes the vtable line up.
[GeneratedComInterface]
[Guid("00675040-6908-45f8-86a3-49c7dfd6d9ad")]
internal partial interface IWICPersistStream
{
    [PreserveSig]
    int GetClassID(); // slot 3 (IPersist)

    [PreserveSig]
    int IsDirty(); // slot 4 (IPersistStream)

    [PreserveSig]
    int Load(); // slot 5

    [PreserveSig]
    int Save(); // slot 6

    [PreserveSig]
    int GetSizeMax(); // slot 7

    [PreserveSig]
    int LoadEx(nint stream, nint vendor, uint options); // slot 8

    [PreserveSig]
    int SaveEx(nint stream, uint options, [MarshalAs(UnmanagedType.Bool)] bool clearDirty); // slot 9
}

// IWICComponentFactory : IWICImagingFactory (wincodecsdk.h) — CreateMetadataWriter (slot 30) builds an
// empty handler for a metadata format, which IWICPersistStream.LoadEx then fills from stored bytes. It
// is the only way back IN: the query-writer grammar can copy a LIVE block between frames but cannot
// materialise one from bytes.
[GeneratedComInterface]
[Guid("412d0c3a-9650-44fa-af5b-dd2a06c8e8fb")]
internal partial interface IWICComponentFactory : IWICImagingFactory
{
    [PreserveSig]
    int CreateMetadataReader(); // slot 28

    [PreserveSig]
    int CreateMetadataReaderFromContainer(); // slot 29

    [PreserveSig]
    int CreateMetadataWriter(
        in Guid metadataFormat,
        nint vendorGuid, // NULL => no vendor preference
        uint options,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICMetadataWriter>))] out IWICMetadataWriter writer
    ); // slot 30
}

// IWICMetadataWriter : IWICMetadataReader — carried only as the identity CreateMetadataWriter returns
// and AddWriter consumes; its own four setters are never called.
[GeneratedComInterface]
[Guid("f7836e16-3be0-470b-86bb-160d0aecd7de")]
internal partial interface IWICMetadataWriter : IWICMetadataReader
{
    [PreserveSig]
    int SetValue(); // slot 9

    [PreserveSig]
    int SetValueByIndex(); // slot 10

    [PreserveSig]
    int RemoveValue(); // slot 11

    [PreserveSig]
    int RemoveValueByIndex(); // slot 12
}

// IWICMetadataBlockWriter : IWICMetadataBlockReader — InitializeFromBlockReader (slot 7) is WIC's canonical
// whole-store metadata block copy for re-encode: the encode frame's store is initialized from the decode
// frame's blocks in one opaque call. Obtained by QI from an encode frame.
[GeneratedComInterface]
[Guid("08fb9676-b444-41e8-8dbe-6a53a542bff1")]
internal partial interface IWICMetadataBlockWriter : IWICMetadataBlockReader
{
    [PreserveSig]
    int InitializeFromBlockReader(IWICMetadataBlockReader reader); // slot 7

    [PreserveSig]
    int GetWriterByIndex(); // slot 8

    // Appends a loaded handler to the frame's store — the injection half of doc 10's metadata carry.
    [PreserveSig]
    int AddWriter(IWICMetadataWriter writer); // slot 9
}

// IPropertyBag2 — Write (slot 4) sets encoder options (JPEG ImageQuality/JpegYCrCbSubsampling, TIFF
// TiffCompressionMethod) on the frame-options bag before the frame is initialized; Read (slot 3) is a
// holder. The PROPBAG2 and VARIANT arrays are passed as raw pointers built by the caller — for the VT_R4/
// VT_UI1 scalars written here, VARIANT and PROPVARIANT share layout (vt + reserved + union), so the
// PropVariant struct doubles as the VARIANT.
[GeneratedComInterface]
[Guid("22f55882-280b-11d0-a8a9-00a0c90c2004")]
internal partial interface IPropertyBag2
{
    [PreserveSig]
    int Read(); // slot 3

    [PreserveSig]
    int Write(uint count, nint propBag, nint values); // slot 4
}

// IWICBitmapEncoder — Initialize (slot 3), CreateNewFrame (slot 10), Commit (slot 11) are used; slots 4-9
// are holders. CreateNewFrame returns the frame plus the encoder-options property bag as a raw pointer
// (passed straight back to the frame's Initialize and released; no property is written, so WIC defaults
// apply — the JPEG quality / TIFF-compression knobs are deferred, doc 10 §WIC encode default quality).
[GeneratedComInterface]
[Guid("00000103-a8f2-4877-ba0a-fd2b6645fb94")]
internal partial interface IWICBitmapEncoder
{
    [PreserveSig]
    int Initialize(nint stream, int cacheOption); // slot 3

    [PreserveSig]
    int GetContainerFormat(); // slot 4

    [PreserveSig]
    int GetEncoderInfo(); // slot 5

    [PreserveSig]
    int SetColorContexts(); // slot 6

    [PreserveSig]
    int SetPalette(); // slot 7

    [PreserveSig]
    int SetThumbnail(); // slot 8

    [PreserveSig]
    int SetPreview(); // slot 9

    [PreserveSig]
    int CreateNewFrame(
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWICBitmapFrameEncode>))] out IWICBitmapFrameEncode frame,
        out nint encoderOptions
    ); // slot 10

    [PreserveSig]
    int Commit(); // slot 11
}

// IWICBitmapFrameEncode — Initialize (slot 3), SetSize (4), SetPixelFormat (6), WritePixels (10),
// Commit (12), GetMetadataQueryWriter (13) are used; SetResolution (5), color contexts/palette/thumbnail
// (7-9), and WriteSource (11) are holders. SetPixelFormat is in/out: the caller proposes a format and WIC
// writes back the nearest it supports.
[GeneratedComInterface]
[Guid("00000105-a8f2-4877-ba0a-fd2b6645fb94")]
internal partial interface IWICBitmapFrameEncode
{
    [PreserveSig]
    int Initialize(nint encoderOptions); // slot 3

    [PreserveSig]
    int SetSize(uint width, uint height); // slot 4

    [PreserveSig]
    int SetResolution(); // slot 5

    [PreserveSig]
    int SetPixelFormat(ref Guid pixelFormat); // slot 6

    [PreserveSig]
    int SetColorContexts(); // slot 7

    [PreserveSig]
    int SetPalette(); // slot 8

    [PreserveSig]
    int SetThumbnail(); // slot 9

    [PreserveSig]
    int WritePixels(uint lineCount, uint stride, uint bufferSize, nint buffer); // slot 10

    [PreserveSig]
    int WriteSource(); // slot 11

    [PreserveSig]
    int Commit(); // slot 12

    [PreserveSig]
    int GetMetadataQueryWriter(out nint writer); // slot 13
}

// IStream: the output of an encoder is one of SHCreateMemStream, and BoundedStream is one that WIC writes into. Every
// pointer a caller may leave null is an nint.
[GeneratedComInterface]
[Guid("0000000c-0000-0000-c000-000000000046")]
internal partial interface IStream
{
    [PreserveSig]
    int Read(nint buffer, uint count, nint read); // slot 3

    [PreserveSig]
    int Write(nint buffer, uint count, nint written); // slot 4

    [PreserveSig]
    int Seek(long move, uint origin, nint newPosition); // slot 5

    [PreserveSig]
    int SetSize(ulong size); // slot 6

    [PreserveSig]
    int CopyTo(nint stream, ulong count, nint read, nint written); // slot 7

    [PreserveSig]
    int Commit(uint flags); // slot 8

    [PreserveSig]
    int Revert(); // slot 9

    [PreserveSig]
    int LockRegion(ulong offset, ulong count, uint type); // slot 10

    [PreserveSig]
    int UnlockRegion(ulong offset, ulong count, uint type); // slot 11

    [PreserveSig]
    int Stat(nint stat, uint flags); // slot 12

    [PreserveSig]
    int Clone(nint stream); // slot 13
}
