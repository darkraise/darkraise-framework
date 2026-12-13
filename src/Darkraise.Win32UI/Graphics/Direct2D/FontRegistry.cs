using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace Darkraise.Win32UI.Graphics.Direct2D;

// IDWriteFontCollectionLoader / IDWriteFontFileEnumerator, implemented in managed code
// (source-generated COM) so a font file can be loaded into a private DirectWrite
// collection without installing it on the system.

[GeneratedComInterface]
[Guid("cca920e4-52f5-46ba-b457-0468d4654a1c")]
internal partial interface IDWriteFontCollectionLoader
{
    [PreserveSig]
    int CreateEnumeratorFromKey(
        IntPtr factory,
        IntPtr collectionKey,
        uint collectionKeySize,
        out IDWriteFontFileEnumerator enumerator
    );
}

[GeneratedComInterface]
[Guid("72755049-5ff7-435d-8348-4be97cfa6c7c")]
internal partial interface IDWriteFontFileEnumerator
{
    [PreserveSig]
    int MoveNext([MarshalAs(UnmanagedType.Bool)] out bool hasCurrentFile);

    [PreserveSig]
    int GetCurrentFontFile(out IntPtr fontFile);
}

[GeneratedComClass]
internal sealed partial class FontFileEnumerator(string path) : IDWriteFontFileEnumerator
{
    private int _index = -1;

    public int MoveNext(out bool hasCurrentFile)
    {
        _index++;
        hasCurrentFile = _index == 0;
        return 0;
    }

    public int GetCurrentFontFile(out IntPtr fontFile)
    {
        fontFile = IntPtr.Zero;
        if (_index != 0)
            return unchecked((int)0x80004005); // E_FAIL
        return D2DFactoryManager.DWriteFactory.CreateFontFileReference(path, IntPtr.Zero, out fontFile);
    }
}

[GeneratedComClass]
internal sealed partial class FontCollectionLoader : IDWriteFontCollectionLoader
{
    public int CreateEnumeratorFromKey(
        IntPtr factory,
        IntPtr collectionKey,
        uint collectionKeySize,
        out IDWriteFontFileEnumerator enumerator
    )
    {
        // The collection key is the UTF-16 font file path (set in RegisterFontFile).
        var path = collectionKeySize >= 2 ? Marshal.PtrToStringUni(collectionKey, (int)(collectionKeySize / 2)) ?? "" : "";
        enumerator = new FontFileEnumerator(path);
        return 0;
    }
}

/// <summary>
/// Loads fonts from files into private DirectWrite font collections so they can be used
/// for rendering WITHOUT installing them on the system. Register a file with
/// <see cref="RegisterFontFile"/> and use the returned family name as a control's font
/// family; the text pipeline resolves such families through <see cref="CollectionFor"/>.
/// </summary>
public static class FontRegistry
{
    private static readonly Dictionary<string, IntPtr> s_collections = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object s_lock = new();
    private static FontCollectionLoader? s_loader;
    private static IntPtr s_loaderPtr;
    private static bool? s_cascadiaMonoInstalled;

    /// <summary>The native IDWriteFontCollection for a registered family, or IntPtr.Zero (use the system collection).</summary>
    internal static IntPtr CollectionFor(string? family)
    {
        if (string.IsNullOrEmpty(family))
            return IntPtr.Zero;
        lock (s_lock)
            return s_collections.TryGetValue(family, out var c) ? c : IntPtr.Zero;
    }

    /// <summary>
    /// Test seam: maps <paramref name="family"/> to <paramref name="collection"/> as
    /// <see cref="RegisterFontFile"/> does, or removes the mapping for <see cref="IntPtr.Zero"/>. The
    /// caller keeps its reference to the collection.
    /// </summary>
    internal static void SetCollectionForTest(string family, IntPtr collection)
    {
        lock (s_lock)
        {
            if (collection == IntPtr.Zero)
                s_collections.Remove(family);
            else
                s_collections[family] = collection;
        }
    }

    /// <summary>
    /// Resolves the framework's mono font token (design-system.md §4: <c>FontFamilyMono</c>, "Cascadia
    /// Mono" — fallback Consolas) to the family DirectWrite should actually be asked to create a text
    /// format for. Checked once against the system font collection and cached — installed fonts don't
    /// change during process lifetime. Every other family name passes through unchanged; the token
    /// itself (<see cref="Theming.ThemeTokens.FontFamilyMono"/>) never changes at runtime.
    /// </summary>
    internal static string ResolveMonoFallback(string family)
    {
        if (family != "Cascadia Mono")
            return family;
        s_cascadiaMonoInstalled ??= IsFamilyInstalled(family);
        return s_cascadiaMonoInstalled.Value ? family : "Consolas";
    }

    /// <summary>Whether DirectWrite's system font collection resolves <paramref name="family"/>. Best
    /// effort: any interop failure reads as not installed, which routes callers to their fallback rather
    /// than throwing.</summary>
    public static bool IsFamilyInstalled(string family)
    {
        IDWriteFontCollection? collection = null;
        try
        {
            int hr = D2DFactoryManager.DWriteFactory.GetSystemFontCollection(out IntPtr collectionPtr, checkForUpdates: 0);
            collection = WrapCollection(collectionPtr);
            if (hr < 0 || collection is null)
                return false;
            hr = collection.FindFamilyName(family, out _, out int exists);
            return hr >= 0 && exists != 0;
        }
        catch
        {
            // Best-effort probe — any interop failure just means "not confirmed installed", which
            // routes to the guaranteed-present Consolas fallback rather than throwing.
            return false;
        }
        finally
        {
            ComHelper.Release(ref collection);
        }
    }

    // GetSystemFontCollection is declared raw because the imaging font catalog wraps the collection itself. The
    // default marshaller wraps the pointer, and the reference the call handed back is released afterwards.
    private static unsafe IDWriteFontCollection? WrapCollection(IntPtr collectionPtr)
    {
        try
        {
            return ComInterfaceMarshaller<IDWriteFontCollection>.ConvertToManaged((void*)collectionPtr);
        }
        finally
        {
            ComInterfaceMarshaller<IDWriteFontCollection>.Free((void*)collectionPtr);
        }
    }

    /// <summary>
    /// Loads <paramref name="path"/> (a .ttf/.otf/.ttc file) into a private collection and
    /// returns its font family name (use it as a font family for rendering), or null on failure.
    /// Idempotent — registering the same family again is a no-op.
    /// </summary>
    public static string? RegisterFontFile(string? path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;
            var family = ReadFamilyName(path);
            if (string.IsNullOrEmpty(family))
                return null;

            lock (s_lock)
            {
                if (s_collections.ContainsKey(family))
                    return family;

                var factory = D2DFactoryManager.DWriteFactory;
                if (s_loader is null)
                {
                    s_loader = new FontCollectionLoader();
                    unsafe
                    {
                        s_loaderPtr = (IntPtr)ComInterfaceMarshaller<IDWriteFontCollectionLoader>.ConvertToUnmanaged(s_loader);
                    }
                    if (s_loaderPtr == IntPtr.Zero || factory.RegisterFontCollectionLoader(s_loaderPtr) < 0)
                    {
                        s_loader = null;
                        return null;
                    }
                }

                var key = Encoding.Unicode.GetBytes(path);
                IntPtr collection;
                int hr;
                unsafe
                {
                    fixed (byte* kp = key)
                        hr = factory.CreateCustomFontCollection(s_loaderPtr, (IntPtr)kp, (uint)key.Length, out collection);
                }
                if (hr < 0 || collection == IntPtr.Zero)
                    return null;

                s_collections[family] = collection;
                return family;
            }
        }
        catch
        {
            return null;
        }
    }

    // ── Minimal sfnt 'name' table parser. A legacy DirectWrite collection keys families
    //    by the weight-stretch-style family (name id 1), so prefer that. ──

    private static string? ReadFamilyName(string path)
    {
        var d = File.ReadAllBytes(path);
        if (d.Length < 12)
            return null;

        var sfnt = U32(d, 0);
        var basis = sfnt == 0x74746366u ? (int)U32(d, 12) : 0; // 'ttcf' collection -> first font
        if (basis + 12 > d.Length)
            return null;

        int numTables = U16(d, basis + 4);
        int nameOffset = -1;
        for (var i = 0; i < numTables; i++)
        {
            var rec = basis + 12 + i * 16;
            if (rec + 16 > d.Length)
                break;
            if (U32(d, rec) == 0x6E616D65u) // 'name'
            {
                nameOffset = (int)U32(d, rec + 8);
                break;
            }
        }
        if (nameOffset < 0 || nameOffset + 6 > d.Length)
            return null;

        int count = U16(d, nameOffset + 2);
        int storage = nameOffset + U16(d, nameOffset + 4);

        string? family = null,
            typographic = null,
            familyMac = null;
        for (var i = 0; i < count; i++)
        {
            var rec = nameOffset + 6 + i * 12;
            if (rec + 12 > d.Length)
                break;
            int platform = U16(d, rec);
            int nameId = U16(d, rec + 6);
            int len = U16(d, rec + 8);
            int off = U16(d, rec + 10);
            if (nameId is not (1 or 16) || len <= 0)
                continue;
            var pos = storage + off;
            if (pos + len > d.Length)
                continue;

            string value;
            if (platform is 3 or 0)
                value = Encoding.BigEndianUnicode.GetString(d, pos, len);
            else if (platform == 1)
                value = Encoding.ASCII.GetString(d, pos, len);
            else
                continue;

            value = value.Trim();
            if (value.Length == 0)
                continue;

            if (nameId == 1 && platform is 3 or 0)
                family ??= value;
            else if (nameId == 16)
                typographic ??= value;
            else
                familyMac ??= value;
        }

        return family ?? typographic ?? familyMac;
    }

    private static uint U32(byte[] d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

    private static ushort U16(byte[] d, int o) => (ushort)((d[o] << 8) | d[o + 1]);
}
