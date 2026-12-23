namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// The fonts a web page's symbols come from where the page's own font lacks them, as Chromium chooses them on Windows
// (font_fallback_win.cc and font_cache_skia_win.cc). DirectWrite alone draws a warning sign or a check mark as an emoji.
internal static unsafe class SymbolFallback
{
    private const string EmojiFont = "Segoe UI Emoji";

    // Unicode's Emoji_Presentation property: the characters that are pictures unless the text says otherwise.
    internal const string Pictures =
        "231A-231B 23E9-23EC 23F0 23F3 25FD-25FE 2614-2615 2648-2653 267F 2693 26A1 26AA-26AB 26BD-26BE 26C4-26C5 "
        + "26CE 26D4 26EA 26F2-26F3 26F5 26FA 26FD 2705 270A-270B 2728 274C 274E 2753-2755 2757 2795-2797 27B0 27BF "
        + "2B1B-2B1C 2B50 2B55 1F004 1F0CF 1F18E 1F191-1F19A 1F1E6-1F1FF 1F201 1F21A 1F22F 1F232-1F236 1F238-1F23A "
        + "1F250-1F251 1F300-1F320 1F32D-1F335 1F337-1F37C 1F37E-1F393 1F3A0-1F3CA 1F3CF-1F3D3 1F3E0-1F3F0 1F3F4 "
        + "1F3F8-1F43E 1F440 1F442-1F4FC 1F4FF-1F53D 1F54B-1F54E 1F550-1F567 1F57A 1F595-1F596 1F5A4 1F5FB-1F64F "
        + "1F680-1F6C5 1F6CC 1F6D0-1F6D2 1F6D5-1F6D7 1F6DC-1F6DF 1F6EB-1F6EC 1F6F4-1F6FC 1F7E0-1F7EB 1F7F0 1F90C-1F93A "
        + "1F93C-1F945 1F947-1F9FF 1FA70-1FA7C 1FA80-1FA89 1FA8F-1FAC6 1FACE-1FADC 1FADF-1FAE9 1FAF0-1FAF8";

    // Blocks: arrows of all kinds, mathematics, technical signs and geometric shapes; then the other symbols.
    private const string Mathematics = "2190-23FF 25A0-25FF 27C0-27FF 2900-2AFF 1D400-1D7FF 1EE00-1EEFF 1F780-1F7FF";
    private const string Symbols = "2600-27BF 2B00-2BFF 10330-1034F 1F0A0-1F0FF 1F100-1F1FF 1F202 1F237 1F300-1F64F 1F680-1F77F";

    // Punctuation, currency signs, letterlike and enclosed characters, box drawing. The gaps hold spaces, characters without a
    // shape and marks that combine.
    private const string Common = "2010-2027 2030-205E 2070-20CF 2100-218F 2460-259F";

    private static readonly string[] Broad =
    [
        "Tahoma",
        "Arial Unicode MS",
        "Lucida Sans Unicode",
        "Microsoft Sans Serif",
        "Palatino Linotype",
        "MS PGothic",
        "SimSun",
        "Gulim",
        "PMingLiU",
    ];

    private static readonly Lock Gate = new();

    // Kept for the process's life, as the font collections are.
    private static IntPtr _fallback;

    // Has a web page's format take these fonts. The format's own font still comes first.
    internal static void Use(IDWriteTextFormat format, int fontStyle)
    {
        if ((fontStyle & FontStyleBits.PageText) != 0)
            Use(format);
    }

    internal static void Use(IDWriteTextFormat format)
    {
        void* unknown = ComInterfaceMarshaller<IDWriteTextFormat>.ConvertToUnmanaged(format);
        IntPtr format1 = IntPtr.Zero;
        try
        {
            var iid = new Guid("5f174b49-0d8b-4cfb-8bca-f1cce9d06c67");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface((IntPtr)unknown, in iid, out format1));
            // dwrite_2.h: IDWriteTextFormat1::SetFontFallback, after IDWriteTextFormat's slots (3-27) and six of its own.
            var setFontFallback = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)(*(void***)format1)[34];
            Marshal.ThrowExceptionForHR(setFontFallback(format1, Get()));
        }
        finally
        {
            if (format1 != IntPtr.Zero)
                Marshal.Release(format1);
            ComInterfaceMarshaller<IDWriteTextFormat>.Free(unknown);
        }
    }

    private static IntPtr Get()
    {
        lock (Gate)
        {
            if (_fallback == IntPtr.Zero)
                _fallback = Create();
            return _fallback;
        }
    }

    private static IntPtr Create()
    {
        void* factory = ComInterfaceMarshaller<IDWriteFactory>.ConvertToUnmanaged(D2DFactoryManager.DWriteFactory);
        IntPtr factory2 = IntPtr.Zero;
        IntPtr system = IntPtr.Zero;
        IntPtr builder = IntPtr.Zero;
        try
        {
            var iid = new Guid("0439fc60-ca44-4994-8dee-3a9af7b732ec");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface((IntPtr)factory, in iid, out factory2));
            // dwrite_2.h: IDWriteFactory2's GetSystemFontFallback (26) and CreateFontFallbackBuilder (27); the builder's
            // AddMapping (3), AddMappings (4) and CreateFontFallback (5).
            void** make = *(void***)factory2;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)make[26])(factory2, &system));
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)make[27])(factory2, &builder));
            // The first mapping that holds a character and has a font with it wins.
            Add(builder, Parse(Pictures), [EmojiFont]);
            Add(builder, EmojiSequences.Symbols.Concat(Parse(Symbols)), ["Segoe UI Symbol", .. Broad]);
            Add(builder, Parse(Mathematics), ["Cambria Math", .. Broad]);
            Add(builder, Parse(Common), ["Lucida Sans Unicode", .. Broad]);
            void** table = *(void***)builder;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)table[4])(builder, system));
            IntPtr fallback;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)table[5])(builder, &fallback));
            return fallback;
        }
        finally
        {
            foreach (IntPtr held in (ReadOnlySpan<IntPtr>)[builder, system, factory2])
                if (held != IntPtr.Zero)
                    Marshal.Release(held);
            ComInterfaceMarshaller<IDWriteFactory>.Free(factory);
        }
    }

    private static void Add(IntPtr builder, IEnumerable<(uint First, uint Last)> characters, string[] families)
    {
        DWRITE_UNICODE_RANGE[] ranges = [.. characters.Select(range => new DWRITE_UNICODE_RANGE(range.First, range.Last))];
        IntPtr[] names = [.. families.Select(Marshal.StringToHGlobalUni)];
        try
        {
            fixed (DWRITE_UNICODE_RANGE* first = ranges)
            fixed (IntPtr* name = names)
            {
                var addMapping = (delegate* unmanaged[Stdcall]<
                    IntPtr,
                    DWRITE_UNICODE_RANGE*,
                    uint,
                    IntPtr*,
                    uint,
                    IntPtr,
                    IntPtr,
                    IntPtr,
                    float,
                    int>)
                    (*(void***)builder)[3];
                Marshal.ThrowExceptionForHR(
                    addMapping(builder, first, (uint)ranges.Length, name, (uint)names.Length, 0, 0, 0, 1)
                );
            }
        }
        finally
        {
            foreach (IntPtr name in names)
                Marshal.FreeHGlobal(name);
        }
    }

    // Reads "2190-23FF 25A0": code points or ranges of them, in hexadecimal.
    internal static IEnumerable<(uint First, uint Last)> Parse(string ranges) =>
        ranges
            .Split(' ')
            .Select(range =>
                Array.ConvertAll(range.Split('-'), end => uint.Parse(end, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            )
            .Select(ends => (ends[0], ends[^1]));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct DWRITE_UNICODE_RANGE(uint First, uint Last);
}
