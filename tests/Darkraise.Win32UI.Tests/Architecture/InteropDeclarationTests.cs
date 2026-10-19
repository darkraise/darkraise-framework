using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Win32UI.Tests.Architecture;

// Spec docs/superpowers/specs/2026-10-19-win32-interop-dedupe-design.md section 7. Each allowlist holds exactly the
// offenders that remain, and a listed entry that is no longer an offender fails as well, so the commit that removes
// a duplicate must also remove its line: the lists are the dedupe's progress record.
public sealed class InteropDeclarationTests
{
    private const BindingFlags All =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private const string DirectWriteHome = "Darkraise.Win32UI.Graphics.Direct2D";

    private static readonly Assembly Win32UI = typeof(WindowsImaging).Assembly;

    private static readonly Lazy<IReadOnlyList<Declaration>> Declarations = new(ScanDeclarations);

    private static readonly string[] KnownEntryPoints =
    [
        "USER32!CreateWindowEx",
        "GDI32!BitBlt",
        "GDIPLUS!GdiplusStartup",
        "KERNEL32!OpenProcess",
        "DWRITE!DWriteCreateFactory",
        "D2D1!D2D1CreateFactory",
        "OLEACC!AccessibleObjectFromWindow",
    ];

    // csharpier-ignore
    private static readonly string[] DuplicateEntryPointAllowlist =
    [
        "DWRITE!DWriteCreateFactory",
        "GDI32!BitBlt",
        "GDI32!CreateCompatibleBitmap",
        "GDI32!CreateCompatibleDC",
        "GDI32!CreateDIBSection",
        "GDI32!CreateFont",
        "GDI32!CreatePen",
        "GDI32!CreateSolidBrush",
        "GDI32!DeleteDC",
        "GDI32!DeleteObject",
        "GDI32!SelectObject",
        "GDI32!SetBkMode",
        "GDI32!SetTextColor",
        "GDIPLUS!GdipBitmapLockBits",
        "GDIPLUS!GdipBitmapUnlockBits",
        "GDIPLUS!GdipDisposeImage",
        "GDIPLUS!GdipGetImageHeight",
        "GDIPLUS!GdipGetImageWidth",
        "GDIPLUS!GdiplusStartup",
        "KERNEL32!GetCurrentThreadId",
        "KERNEL32!GetModuleHandle",
        "KERNEL32!GlobalAlloc",
        "KERNEL32!GlobalFree",
        "KERNEL32!GlobalLock",
        "KERNEL32!GlobalUnlock",
        "KERNEL32!OpenProcess",
        "SHELL32!DragQueryFile",
        "SHELL32!Shell_NotifyIcon",
        "SHLWAPI!SHCreateMemStream",
        "USER32!AllowSetForegroundWindow",
        "USER32!BeginPaint",
        "USER32!ClientToScreen",
        "USER32!CloseClipboard",
        "USER32!CreateWindowEx",
        "USER32!DefWindowProc",
        "USER32!DestroyIcon",
        "USER32!DestroyWindow",
        "USER32!DispatchMessage",
        "USER32!EmptyClipboard",
        "USER32!EnableWindow",
        "USER32!EndPaint",
        "USER32!FillRect",
        "USER32!FlashWindowEx",
        "USER32!GetAncestor",
        "USER32!GetClassName",
        "USER32!GetClientRect",
        "USER32!GetClipboardData",
        "USER32!GetCursorPos",
        "USER32!GetDC",
        "USER32!GetDlgItem",
        "USER32!GetDpiForWindow",
        "USER32!GetForegroundWindow",
        "USER32!GetKeyState",
        "USER32!GetKeyboardLayout",
        "USER32!GetKeyboardState",
        "USER32!GetMessage",
        "USER32!GetMonitorInfo",
        "USER32!GetParent",
        "USER32!GetSystemMetrics",
        "USER32!GetWindowLongPtr",
        "USER32!GetWindowRect",
        "USER32!GetWindowText",
        "USER32!GetWindowTextLength",
        "USER32!InvalidateRect",
        "USER32!IsClipboardFormatAvailable",
        "USER32!IsIconic",
        "USER32!IsWindow",
        "USER32!IsWindowEnabled",
        "USER32!IsWindowVisible",
        "USER32!IsZoomed",
        "USER32!KillTimer",
        "USER32!LoadCursor",
        "USER32!MessageBox",
        "USER32!MonitorFromPoint",
        "USER32!MonitorFromWindow",
        "USER32!MoveWindow",
        "USER32!OpenClipboard",
        "USER32!PostMessage",
        "USER32!PostQuitMessage",
        "USER32!RegisterClassEx",
        "USER32!ReleaseDC",
        "USER32!ScreenToClient",
        "USER32!SendMessage",
        "USER32!SendMessageTimeout",
        "USER32!SetClipboardData",
        "USER32!SetFocus",
        "USER32!SetForegroundWindow",
        "USER32!SetLayeredWindowAttributes",
        "USER32!SetTimer",
        "USER32!SetWindowLongPtr",
        "USER32!SetWindowPos",
        "USER32!ShowWindow",
        "USER32!SystemParametersInfo",
        "USER32!ToUnicodeEx",
        "USER32!TranslateMessage",
        "USER32!UpdateWindow",
    ];

    // csharpier-ignore
    private static readonly string[] NameOrLastErrorSplitAllowlist =
    [
        "USER32!GetMonitorInfo",
        "USER32!SendMessage",
    ];

    // csharpier-ignore
    private static readonly string[] DuplicateIidAllowlist =
    [
        "53737037-6d14-410b-9bfe-0b182bb70961",
        "9c906818-31d7-4fd3-a151-7c5e225db55a",
        "a84cee02-3eea-4eee-a827-87c1a02a0fcc",
        "b859ee5a-d838-4b5b-a2e8-1adc7d93db48",
        "eaf3a2da-ecf4-4d24-b644-b34f6842024b",
        "ef8a8135-5cc6-45fe-8825-c5a0724eb819",
    ];

    // csharpier-ignore
    private static readonly string[] SharedTypeNameAllowlist =
    [
        "BITMAPINFOHEADER",
        "FLASHWINFO",
        "GdiplusStartupInput",
        "ICONINFO",
        "IDWriteFactory",
        "IDWriteFontCollection",
        "IDWritePixelSnapping",
        "IDWriteTextFormat",
        "IDWriteTextLayout",
        "IDWriteTextRenderer",
        "MONITORINFO",
        "MSG",
        "NativeConstants",
        "NativeMethods",
        "PAINTSTRUCT",
        "POINT",
        "RECT",
        "SIZE",
    ];

    // csharpier-ignore
    private static readonly string[] DirectWriteOutsideHomeAllowlist =
    [
        "Darkraise.Win32UI.Imaging.DWrite",
        "Darkraise.Win32UI.Imaging.DWriteClusterMetrics",
        "Darkraise.Win32UI.Imaging.DWriteGlyphOffset",
        "Darkraise.Win32UI.Imaging.DWriteGlyphRun",
        "Darkraise.Win32UI.Imaging.DWriteHitTestMetrics",
        "Darkraise.Win32UI.Imaging.DWriteMatrix",
        "Darkraise.Win32UI.Imaging.DWriteTextMetrics",
        "Darkraise.Win32UI.Imaging.DWriteTextRange",
        "Darkraise.Win32UI.Imaging.IDWriteFactory",
        "Darkraise.Win32UI.Imaging.IDWriteFontCollection",
        "Darkraise.Win32UI.Imaging.IDWriteFontFamily",
        "Darkraise.Win32UI.Imaging.IDWriteGlyphRunAnalysis",
        "Darkraise.Win32UI.Imaging.IDWriteLocalizedStrings",
        "Darkraise.Win32UI.Imaging.IDWritePixelSnapping",
        "Darkraise.Win32UI.Imaging.IDWriteTextFormat",
        "Darkraise.Win32UI.Imaging.IDWriteTextLayout",
        "Darkraise.Win32UI.Imaging.IDWriteTextRenderer",
    ];

    [Fact]
    public void EachNativeEntryPointHasOneDeclaringType()
    {
        var offenders = Declarations
            .Value.GroupBy(d => d.Key, StringComparer.Ordinal)
            .Where(g => g.Select(d => d.DeclaringType).Distinct().Count() > 1)
            .Select(g => g.Key);

        AssertMatchesAllowlist("fact 1, one declaring type per entry point", offenders, DuplicateEntryPointAllowlist);
    }

    [Fact]
    public void EachEntryPointHasOneNameAndOneLastErrorSetting()
    {
        var offenders = Declarations
            .Value.GroupBy(d => (d.DeclaringType, d.Key))
            .Where(g =>
                g.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count() > 1
                || g.Select(d => d.SetLastError).Distinct().Count() > 1
            )
            .Select(g => g.Key.Key)
            .Distinct(StringComparer.Ordinal);

        AssertMatchesAllowlist(
            "fact 2, one method name and one SetLastError setting per entry point",
            offenders,
            NameOrLastErrorSplitAllowlist
        );
    }

    [Fact]
    public void EachComInterfaceIidIsDeclaredOnce()
    {
        var offenders = ComInterfaces()
            .GroupBy(t => Guid.Parse(t.GetCustomAttribute<GuidAttribute>()!.Value).ToString("D"), StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        AssertMatchesAllowlist("fact 3, one interface per COM IID", offenders, DuplicateIidAllowlist);
    }

    [Fact]
    public void NoTwoInteropTypesShareAName()
    {
        var offenders = InteropTypes()
            .Where(t => !t.IsVisible && !t.Name.Contains('<', StringComparison.Ordinal))
            .GroupBy(t => t.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        AssertMatchesAllowlist("fact 4, one interop type per simple name", offenders, SharedTypeNameAllowlist);
    }

    [Fact]
    public void DirectWriteDeclarationsHaveOneHome()
    {
        var offenders = Win32UI
            .GetTypes()
            .Where(t => !t.Name.Contains('<', StringComparison.Ordinal))
            .Where(t =>
                t.Name.StartsWith("IDWrite", StringComparison.Ordinal)
                || t.Name.StartsWith("DWRITE_", StringComparison.Ordinal)
                || t.Name.StartsWith("DWrite", StringComparison.Ordinal)
            )
            .Where(t => t.Namespace != DirectWriteHome)
            .Select(t => t.FullName!);

        AssertMatchesAllowlist(
            $"fact 5, every DirectWrite type in {DirectWriteHome}",
            offenders,
            DirectWriteOutsideHomeAllowlist
        );
    }

    [Fact]
    public void TheDeclarationScanFindsKnownEntryPoints()
    {
        var keys = Declarations.Value.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);

        Assert.All(KnownEntryPoints, key => Assert.Contains(key, keys));
        Assert.True(keys.Count >= 200, $"the scan found only {keys.Count} distinct entry points");
    }

    private sealed record Declaration(string Key, Type DeclaringType, string Name, bool SetLastError, MethodInfo Method);

    // A LibraryImport stub's own DllImport sits on a compiler-generated local function, whose name contains '<' and
    // whose SetLastError is always false because the generator records the error itself; the declaration is the
    // partial method that carries LibraryImportAttribute.
    private static List<Declaration> ScanDeclarations()
    {
        var result = new List<Declaration>();
        foreach (var type in Win32UI.GetTypes())
        {
            foreach (var method in type.GetMethods(All))
            {
                if (method.GetCustomAttribute<LibraryImportAttribute>() is { } library)
                {
                    result.Add(
                        new Declaration(
                            Key(library.LibraryName, library.EntryPoint ?? method.Name),
                            Outermost(type),
                            method.Name,
                            library.SetLastError,
                            method
                        )
                    );
                }
                else if (
                    !method.Name.Contains('<', StringComparison.Ordinal)
                    && method.GetCustomAttribute<DllImportAttribute>() is { } dll
                )
                {
                    result.Add(
                        new Declaration(
                            Key(dll.Value, dll.EntryPoint ?? method.Name),
                            Outermost(type),
                            method.Name,
                            dll.SetLastError,
                            method
                        )
                    );
                }
            }
        }
        return result;
    }

    private static string Key(string library, string entryPoint) =>
        $"{Path.GetFileNameWithoutExtension(library).ToUpperInvariant()}!{WithoutCharSetSuffix(entryPoint)}";

    // GetMonitorInfo bound by CharSet and an explicit GetMonitorInfoW are the same export.
    private static string WithoutCharSetSuffix(string entryPoint) =>
        entryPoint.Length > 1
        && (entryPoint[^1] == 'W' || entryPoint[^1] == 'A')
        && (char.IsLower(entryPoint[^2]) || char.IsDigit(entryPoint[^2]))
            ? entryPoint[..^1]
            : entryPoint;

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
            type = outer;
        return type;
    }

    private static IEnumerable<Type> ComInterfaces() =>
        Win32UI
            .GetTypes()
            .Where(t =>
                t.IsInterface
                && t.GetCustomAttribute<GuidAttribute>() is not null
                && (t.IsImport || t.IsDefined(typeof(GeneratedComInterfaceAttribute), inherit: false))
            );

    // Spec section 7, fact 4: the declaring types, every NativeConstants class, the COM interfaces, and every value
    // type of this assembly reachable from a declaration's or a COM method's signature or from such a type's fields.
    private static HashSet<Type> InteropTypes()
    {
        var types = new HashSet<Type>();
        var pending = new Stack<Type>();

        void Reach(Type? type)
        {
            while (type is not null && !type.IsFunctionPointer && (type.IsByRef || type.IsPointer || type.IsArray))
                type = type.GetElementType();
            if (type is null || type.IsFunctionPointer || !type.IsValueType || type.Assembly != Win32UI)
                return;
            if (types.Add(type))
                pending.Push(type);
        }

        void ReachSignature(MethodInfo method)
        {
            Reach(method.ReturnType);
            foreach (var parameter in method.GetParameters())
                Reach(parameter.ParameterType);
        }

        foreach (var declaration in Declarations.Value)
        {
            types.Add(declaration.DeclaringType);
            ReachSignature(declaration.Method);
        }
        foreach (var constants in Win32UI.GetTypes().Where(t => t.Name == "NativeConstants"))
            types.Add(constants);
        foreach (var com in ComInterfaces())
        {
            types.Add(com);
            foreach (var method in com.GetMethods(All))
                ReachSignature(method);
        }
        while (pending.Count > 0)
        {
            foreach (var field in pending.Pop().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Reach(field.FieldType);
        }
        return types;
    }

    private static void AssertMatchesAllowlist(string fact, IEnumerable<string> offenders, string[] allowlist)
    {
        var actual = new SortedSet<string>(offenders, StringComparer.Ordinal);
        var listed = new SortedSet<string>(allowlist, StringComparer.Ordinal);
        var unlisted = actual.Where(o => !listed.Contains(o)).ToList();
        var stale = listed.Where(l => !actual.Contains(l)).ToList();

        Assert.True(
            unlisted.Count == 0 && stale.Count == 0,
            $"{fact}: offenders not in the allowlist (remove the duplicate): [{string.Join(", ", unlisted)}]; "
                + $"allowlisted but no longer offenders (remove them from the allowlist): [{string.Join(", ", stale)}]"
        );
    }
}
