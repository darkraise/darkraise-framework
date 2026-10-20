using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Win32UI.Tests.Architecture;

// Spec docs/superpowers/specs/2026-10-19-win32-interop-dedupe-design.md section 7: every Win32 entry point, COM IID,
// interop type name and DirectWrite type of this assembly is declared once, and a duplicate that comes back fails here.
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

    [Fact]
    public void EachNativeEntryPointHasOneDeclaringType()
    {
        var offenders = Declarations
            .Value.GroupBy(d => d.Key, StringComparer.Ordinal)
            .Where(g => g.Select(d => d.DeclaringType).Distinct().Count() > 1)
            .Select(g => g.Key);

        AssertNoOffenders("fact 1, one declaring type per entry point", offenders);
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

        AssertNoOffenders("fact 2, one method name and one SetLastError setting per entry point", offenders);
    }

    [Fact]
    public void EachComInterfaceIidIsDeclaredOnce()
    {
        var offenders = ComInterfaces()
            .GroupBy(t => Guid.Parse(t.GetCustomAttribute<GuidAttribute>()!.Value).ToString("D"), StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        AssertNoOffenders("fact 3, one interface per COM IID", offenders);
    }

    [Fact]
    public void NoTwoInteropTypesShareAName()
    {
        var offenders = InteropTypes()
            .Where(t => !t.IsVisible && !t.Name.Contains('<', StringComparison.Ordinal))
            .GroupBy(t => t.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        AssertNoOffenders("fact 4, one interop type per simple name", offenders);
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

        AssertNoOffenders($"fact 5, every DirectWrite type in {DirectWriteHome}", offenders);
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

    private static void AssertNoOffenders(string fact, IEnumerable<string> offenders)
    {
        var found = offenders.Order(StringComparer.Ordinal).ToList();
        Assert.True(found.Count == 0, $"{fact}: [{string.Join(", ", found)}]");
    }
}
