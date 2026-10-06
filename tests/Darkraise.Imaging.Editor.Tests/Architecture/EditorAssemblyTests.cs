using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Architecture;

// The rules that keep Darkraise.Imaging.Editor movable into the framework (editor spec §3.1): it references only .NET
// and the three framework assemblies it is built on, grants internals only to its testing library and its
// tests, calls only Windows system libraries, and never hooks a window's key events (D-ED5).
public sealed class EditorAssemblyTests
{
    private static readonly Assembly Editor = typeof(ImageEditorSession).Assembly;

    private static readonly string[] FrameworkAssemblies =
    [
        "Darkraise",
        "Darkraise.Imaging",
        "Darkraise.Win32UI",
    ];

    private static readonly string[] AllowedGrants =
    [
        "Darkraise.Imaging.Editor.Testing",
        "Darkraise.Imaging.Editor.Tests",
    ];

    private static readonly string[] AllowedNativeLibraries =
    [
        "GDI32",
        "KERNEL32",
        "SHELL32",
        "USER32",
    ];

    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    // .NET is the shared framework this suite runs on, by file, not by name: a NuGet package named System.*
    // is not in it and fails here.
    [Fact]
    public void ReferencesOnlyDotNetAndTheFramework()
    {
        string runtime = RuntimeEnvironment.GetRuntimeDirectory();
        var names = Editor.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
        Assert.Contains("Darkraise.Imaging", names);

        var offenders = names.Where(name =>
            !FrameworkAssemblies.Contains(name)
            && !File.Exists(Path.Combine(runtime, name + ".dll"))
        );

        Assert.Empty(offenders);
    }

    [Fact]
    public void GrantsInternalsOnlyToItsTestingLibraryAndTests()
    {
        var grants = Editor
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(AllowedGrants, grants);
    }

    [Fact]
    public void CallsOnlyWindowsSystemLibraries()
    {
        var libraries = Editor
            .GetTypes()
            .SelectMany(t => t.GetMethods(Declared))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .OfType<string>()
            .Select(v => Path.GetFileNameWithoutExtension(v).ToUpperInvariant())
            .Distinct()
            .ToList();
        Assert.NotEmpty(libraries);

        Assert.All(libraries, library => Assert.Contains(library, AllowedNativeLibraries));
    }

    [Fact]
    public void NeverHooksAWindowsKeyEvents()
    {
        Assert.NotEmpty(WindowKeyHooks([typeof(HookingProbe)]));

        Assert.Empty(WindowKeyHooks(Editor.GetTypes()));
    }

    private sealed class HookingProbe
    {
        public static void Hook(Window window) => window.PreviewKeyDown += _ => false;
    }

    // Window.PreviewKeyDown is an event and Window.AppPreviewKeyDown a static property; a hook on either
    // takes every key from the host (D-ED5).
    private static SortedSet<string> WindowKeyHooks(IEnumerable<Type> types)
    {
        var hooks = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            foreach (var method in MethodsOf(type))
            {
                var body = method.GetMethodBody();
                if (body is null)
                    continue;
                foreach (var member in IlMembers(type, method, body.GetILAsByteArray() ?? []))
                {
                    if (
                        member
                            is MethodBase
                            {
                                Name: "add_PreviewKeyDown" or "set_AppPreviewKeyDown"
                            } called
                        && called.DeclaringType == typeof(Window)
                    )
                    {
                        hooks.Add(Outermost(type).FullName!);
                    }
                }
            }
        }
        return hooks;
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    private static List<MemberInfo> IlMembers(Type type, MethodBase method, byte[] il)
    {
        var members = new List<MemberInfo>();
        Type[]? typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
                value = (short)(0xFE00 | il[position++]);
            var opCode = OpCodesByValue[value];
            int size = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget
                or OperandType.ShortInlineI
                or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };
            if (
                opCode.OperandType
                is OperandType.InlineType
                    or OperandType.InlineMethod
                    or OperandType.InlineField
                    or OperandType.InlineTok
            )
            {
                int token = BitConverter.ToInt32(il, position);
                if (type.Module.ResolveMember(token, typeArguments, methodArguments) is { } member)
                    members.Add(member);
            }
            position += size;
        }
        return members;
    }
}
