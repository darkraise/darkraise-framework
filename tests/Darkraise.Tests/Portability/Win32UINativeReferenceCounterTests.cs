namespace Darkraise.Tests.Portability;

public class Win32UINativeReferenceCounterTests
{
    private static readonly (string Path, string Text)[] Fixture =
    [
        (
            "Core/NativeMethods.User32.cs",
            """
            using System.Runtime.InteropServices;
            namespace Fixture.Core;
            internal static partial class NativeMethods
            {
                [LibraryImport("user32")]
                internal static partial int GetCursorPos(out POINT p);

                internal static int CursorX() { GetCursorPos(out POINT p); return p.X; }
            }
            """
        ),
        (
            "Core/NativeConstants.cs",
            """
            namespace Fixture.Core;
            internal static class NativeConstants
            {
                internal const int WM_PAINT = 0x000F;
                internal static readonly int SM_CX = 0;
                internal static int Dpi => 96;
            }
            """
        ),
        (
            "Core/NativeStructs.cs",
            """
            namespace Fixture.Core;
            internal struct POINT { public int X; public int Y; public static POINT Default => default; }
            internal enum WindowStyle { None }
            internal delegate nint WndProc(nint h);
            """
        ),
        (
            "Graphics/Direct2D/DWriteTextMeasurer.cs",
            """
            namespace Fixture.Graphics.Direct2D;
            internal sealed class DWriteTextMeasurer
            {
                internal static DWriteTextMeasurer Instance { get; } = new();
                internal float Measure() => 0;
                internal static float Scale() => 1;
            }
            """
        ),
    ];

    private const string ButtonBody = """
        NativeMethods.GetCursorPos(out POINT p);
        _ = NativeMethods.CursorX();
        _ = NativeConstants.WM_PAINT;
        _ = NativeConstants.SM_CX;
        _ = NativeConstants.Dpi;
        _ = p.X;
        WindowStyle s = WindowStyle.None;
        WndProc? w = null;
        _ = DWriteTextMeasurer.Instance.Measure();
        _ = DWriteTextMeasurer.Scale();
        """;

    private static readonly Dictionary<string, int> ButtonCounts = new(StringComparer.Ordinal)
    {
        ["constant"] = 4,
        ["direct2d"] = 4,
        ["pinvoke"] = 2,
        ["type"] = 4,
    };

    private static string Consumer(string name, string body, bool withUsings = true) =>
        $$"""
            {{(withUsings ? "using Fixture.Core;\nusing Fixture.Graphics.Direct2D;" : "")}}
            namespace Fixture.Controls;
            internal sealed class {{name}}
            {
                internal void Run()
                {
                    {{body}}
                }
            }
            """;

    private static NativeReferenceCount CountWith(params (string Path, string Text)[] extra) =>
        Win32UINativeReferences.Count([.. Fixture, .. extra]);

    private static Dictionary<string, Dictionary<string, int>> Plain(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files
    ) =>
        files.ToDictionary(
            file => file.Key,
            file => file.Value.ToDictionary(category => category.Key, category => category.Value, StringComparer.Ordinal),
            StringComparer.Ordinal
        );

    [Fact]
    public void Counts_each_category_in_a_counted_file()
    {
        NativeReferenceCount count = CountWith(("Controls/Button.cs", Consumer("Button", ButtonBody)));

        Assert.Equal(
            new Dictionary<string, Dictionary<string, int>> { ["Controls/Button.cs"] = ButtonCounts },
            Plain(count.Files)
        );
        Assert.Empty(count.Unresolved);
    }

    [Fact]
    public void Skips_declaration_homes_and_platform_folders()
    {
        NativeReferenceCount count = CountWith(
            ("Automation/Finder.cs", Consumer("Finder", ButtonBody)),
            ("AutomationApp/Script.cs", Consumer("Script", ButtonBody)),
            ("Imaging/Codec.cs", Consumer("Codec", ButtonBody)),
            ("Platform/Windows/Host.cs", Consumer("Host", ButtonBody)),
            ("Graphics/Direct2D/Other.cs", Consumer("Other", ButtonBody))
        );

        Assert.Empty(count.Files);
    }

    [Fact]
    public void Lists_unbound_native_names()
    {
        const string lost = """
            namespace Fixture.Controls;
            internal sealed class Lost
            {
                POINT _p;
                POINT _q;
                internal void Run() { Fixture.Core.NativeMethods.Missing(); }
            }
            """;

        NativeReferenceCount count = CountWith(("Controls/Lost.cs", lost));

        Assert.Equal(["Controls/Lost.cs: Missing", "Controls/Lost.cs: POINT"], count.Unresolved);
    }

    [Fact]
    public void Ignores_other_unbound_names()
    {
        const string other = """
            using Fixture.Core;
            namespace Fixture.Controls;
            internal partial class FooJsonContext { }
            internal sealed class Other
            {
                internal void Run()
                {
                    _ = nameof(Missing);
                    _ = FooJsonContext.Default;
                }
            }
            """;

        NativeReferenceCount count = CountWith(("Controls/Other.cs", other));

        Assert.Empty(count.Unresolved);
        Assert.False(count.Files.ContainsKey("Controls/Other.cs"));
    }

    [Fact]
    public void An_inferred_var_is_not_a_written_name()
    {
        NativeReferenceCount count = CountWith(
            ("Controls/Inferred.cs", Consumer("Inferred", "var p = new POINT(); var d = DWriteTextMeasurer.Instance;"))
        );

        Assert.Equal(
            new Dictionary<string, Dictionary<string, int>>
            {
                ["Controls/Inferred.cs"] = new(StringComparer.Ordinal) { ["direct2d"] = 2, ["type"] = 1 },
            },
            Plain(count.Files)
        );
    }

    [Theory]
    [InlineData("Core/NativeMethods.Gdi32.cs", false)]
    [InlineData("Core/NativeStructs.User32.cs", false)]
    [InlineData("Core/OleInterfaces.cs", false)]
    [InlineData("Graphics/Direct2D/D2D1Interfaces.cs", false)]
    [InlineData("Automation/Input/Mouse.cs", false)]
    [InlineData("Platform/Windows/Host.cs", false)]
    [InlineData("Core/NativeWindow.cs", true)]
    [InlineData("Core/NativeKeyEvent.cs", true)]
    [InlineData("Controls/Window.cs", true)]
    [InlineData("Git/WindowsProcessLauncher.cs", true)]
    public void IsCounted_follows_the_contract_patterns(string path, bool counted)
    {
        Assert.Equal(counted, Win32UINativeReferences.IsCounted(path));
    }

    [Fact]
    public void CountDirectory_skips_build_output_and_uses_slash_keys()
    {
        string root = Path.Combine(Path.GetTempPath(), "darkraise-native-counter-" + Guid.NewGuid().ToString("N"));
        try
        {
            (string Path, string Text)[] files =
            [
                .. Fixture,
                ("Controls/Deep/Button.cs", Consumer("Button", ButtonBody)),
                ("obj/Debug/Gen.cs", Consumer("ObjGen", ButtonBody)),
                ("bin/Release/Gen.cs", Consumer("BinGen", ButtonBody)),
            ];
            foreach ((string relative, string text) in files)
            {
                string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }

            NativeReferenceCount count = Win32UINativeReferences.CountDirectory(root);

            Assert.Equal(
                new Dictionary<string, Dictionary<string, int>> { ["Controls/Deep/Button.cs"] = ButtonCounts },
                Plain(count.Files)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
