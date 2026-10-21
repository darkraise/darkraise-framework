using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

// Lazily bound to the system font collection: no DirectWrite call happens until the first Resolve or
// GetFamiliesAsync (NFR-02 startup). The shared factory and system collection are process-wide singletons,
// so each catalog wraps them with CreateObjectFlags.UniqueInstance to own an independent, disposable
// reference; disposing one catalog never invalidates another's wrapper. Transient family/font/string
// objects are freshly created per DirectWrite call and released deterministically at the end of that call.
/// <summary>The system's fonts through DirectWrite.</summary>
public sealed class WindowsFontCatalog : IFontCatalog, IDisposable
{
    private const string DefaultUiFamily = "Segoe UI";
    private const string PreferredLocale = "en-us";

    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private readonly Lazy<CatalogHandles> _handles;

    /// <summary>Creates a catalog; nothing is bound to DirectWrite until the first call.</summary>
    public WindowsFontCatalog()
    {
        _handles = new Lazy<CatalogHandles>(CreateHandles, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public FontResolution Resolve(string family, FontWeight weight, FontStyle style)
    {
        ArgumentNullException.ThrowIfNull(family);
        try
        {
            var collection = _handles.Value.Collection;
            int hr = collection.FindFamilyName(family, out uint index, out int exists);
            if (hr >= 0 && exists != 0)
            {
                int ghr = collection.GetFontFamily(index, out var matched);
                if (ghr >= 0 && matched is not null)
                {
                    try
                    {
                        // Nearest weight/style within the family; confirms a real font backs the request.
                        int mhr = matched.GetFirstMatchingFont(
                            weight.Value,
                            (int)DWRITE_FONT_STRETCH.Normal,
                            ToNativeStyle(style),
                            out nint fontPtr
                        );
                        if (mhr >= 0 && fontPtr != 0)
                        {
                            Marshal.Release(fontPtr);
                        }
                        return new FontResolution(FamilyName(matched, family), IsSubstitute: false);
                    }
                    finally
                    {
                        Release(matched);
                    }
                }
            }
            return Substitute(collection);
        }
        catch (COMException)
        {
            return new FontResolution(DefaultUiFamily, IsSubstitute: true);
        }
    }

    /// <inheritdoc />
    public Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() => Enumerate(cancellationToken), cancellationToken);
    }

    private ImmutableArray<FontFamilyInfo> Enumerate(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var collection = _handles.Value.Collection;
        uint count = collection.GetFontFamilyCount();
        var builder = ImmutableArray.CreateBuilder<FontFamilyInfo>((int)count);
        for (uint i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int hr = collection.GetFontFamily(i, out var family);
            if (hr < 0 || family is null)
            {
                continue;
            }
            try
            {
                builder.Add(new FontFamilyInfo(FamilyName(family, string.Empty)));
            }
            finally
            {
                Release(family);
            }
        }
        return builder.ToImmutable();
    }

    private static FontResolution Substitute(IDWriteFontCollection collection)
    {
        uint subIndex = 0;
        int hr = collection.FindFamilyName(DefaultUiFamily, out uint index, out int exists);
        if (hr >= 0 && exists != 0)
        {
            subIndex = index;
        }
        else if (collection.GetFontFamilyCount() == 0)
        {
            return new FontResolution(DefaultUiFamily, IsSubstitute: true);
        }

        int ghr = collection.GetFontFamily(subIndex, out var family);
        if (ghr < 0 || family is null)
        {
            return new FontResolution(DefaultUiFamily, IsSubstitute: true);
        }
        try
        {
            return new FontResolution(FamilyName(family, DefaultUiFamily), IsSubstitute: true);
        }
        finally
        {
            Release(family);
        }
    }

    private static string FamilyName(IDWriteFontFamily family, string fallback)
    {
        int hr = family.GetFamilyNames(out var names);
        if (hr < 0 || names is null)
        {
            return fallback;
        }
        try
        {
            uint index = 0;
            int fhr = names.FindLocaleName(PreferredLocale, out uint found, out int exists);
            if (fhr >= 0 && exists != 0)
            {
                index = found;
            }
            int lhr = names.GetStringLength(index, out uint length);
            if (lhr < 0 || length == 0)
            {
                return fallback;
            }
            return ReadString(names, index, length) ?? fallback;
        }
        finally
        {
            Release(names);
        }
    }

    private static unsafe string? ReadString(IDWriteLocalizedStrings names, uint index, uint length)
    {
        int size = checked((int)length + 1); // DirectWrite writes the string plus a null terminator.
        char[]? rented = size > 128 ? new char[size] : null;
        Span<char> buffer = rented ?? stackalloc char[128];
        fixed (char* pointer = buffer)
        {
            int hr = names.GetString(index, pointer, (uint)size);
            if (hr < 0)
            {
                return null;
            }
        }
        return new string(buffer[..(int)length]);
    }

    // Source-generated COM RCWs are System.Runtime.InteropServices.Marshalling.ComObject instances that are
    // NOT IDisposable; FinalRelease() is their deterministic release (release + finalizer suppression). The
    // interface-to-ComObject conversion has no static path, so it must route through object.
    private static void Release(object comObject) => ((ComObject)comObject).FinalRelease();

    private static int ToNativeStyle(FontStyle style) =>
        style switch
        {
            FontStyle.Italic => 2, // DWRITE_FONT_STYLE_ITALIC
            FontStyle.Oblique => 1, // DWRITE_FONT_STYLE_OBLIQUE
            _ => 0, // DWRITE_FONT_STYLE_NORMAL
        };

    private static CatalogHandles CreateHandles()
    {
        int hr = NativeMethods.DWriteCreateFactory(
            (int)DWRITE_FACTORY_TYPE.Shared,
            typeof(IDWriteFactory).GUID,
            out nint factoryPtr
        );
        Marshal.ThrowExceptionForHR(hr);

        var factory = (IDWriteFactory)ComWrappers.GetOrCreateObjectForComInstance(factoryPtr, CreateObjectFlags.UniqueInstance);
        Marshal.Release(factoryPtr);

        bool bound = false;
        try
        {
            int chr = factory.GetSystemFontCollection(out nint collectionPtr, 0);
            Marshal.ThrowExceptionForHR(chr);
            var collection = (IDWriteFontCollection)
                ComWrappers.GetOrCreateObjectForComInstance(collectionPtr, CreateObjectFlags.UniqueInstance);
            Marshal.Release(collectionPtr);
            var handles = new CatalogHandles(factory, collection);
            bound = true;
            return handles;
        }
        finally
        {
            if (!bound)
            {
                Release(factory);
            }
        }
    }

    /// <summary>Releases the catalog's DirectWrite references.</summary>
    public void Dispose()
    {
        if (!_handles.IsValueCreated)
        {
            return;
        }
        var handles = _handles.Value;
        Release(handles.Collection);
        Release(handles.Factory);
    }

    private sealed record CatalogHandles(IDWriteFactory Factory, IDWriteFontCollection Collection);
}
