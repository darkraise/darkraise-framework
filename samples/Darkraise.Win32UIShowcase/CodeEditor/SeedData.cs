namespace Darkraise.Win32UIShowcase.CodeEditor;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UIShowcase.CodeEditor.Model;

/// <summary>
/// Deterministic seed content (spec §4): the four tab documents, the explorer tree, the
/// diagnostics the fake analysis publishes, and the status-bar literals. Line-sensitive
/// invariants (the OnKeyDown range, the 'evt' error line, exactly two case-insensitive
/// "session" matches for the seeded find query) are pinned by CodeEditorSeedTests.
/// </summary>
public static class SeedData
{
    public const string MainFile = "CodeEditor.cs";
    public const string FindSeedQuery = "session";
    public const string BranchName = "main";

    // OnKeyDown must sit at lines 28-48 (1-based) with the 'evt' error on line 33; the two
    // parameter-hint call sites are ScrollBy(1) and InsertLine(false) inside Complete.
    public const string CodeEditorCode = """
        namespace Darkraise.Win32UI.Controls;

        using Darkraise.Win32UI.Core;
        using Darkraise.Win32UI.Graphics;
        using Darkraise.Win32UI.Theming;

        /// <summary>
        /// A syntax-highlighting code editor over a plain text document:
        /// completion, diagnostics, folding, and multi-caret editing.
        /// </summary>
        public partial class CodeEditor : Control
        {
            private readonly TextDocument _document = new();
            private readonly CompletionList _completion = new();
            private int _caretLine;
            private int _caretColumn;

            /// <summary>Raised after the caret, selection, or completion session changes.</summary>
            public event Action? StateChanged;

            /// <summary>Whether the editor accepts keyboard edits.</summary>
            public bool ReadOnly { get; set; }

            /// <summary>The line the caret currently sits on (0-based).</summary>
            public int CaretLine => _caretLine;

            /// <summary>Handle a key event routed from the host window.</summary>
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (ReadOnly)
                    return;

                if (evt.Handled)
                    return;

                if (_completion.IsOpen && e.Key == Key.Tab)
                {
                    Complete(e, true);
                    return;
                }

                if (e.Key == Key.Escape)
                {
                    _completion.Dismiss();
                    return;
                }
                MoveCaret(e.Key, e.Shift);
            }

            /// <summary>Accept the highlighted completion item and close the session.</summary>
            private void Complete(KeyEventArgs source, bool auto = true)
            {
                var insert = _completion.CommitCurrent(source, auto);
                _document.Insert(_caretLine, _caretColumn, insert);
                ScrollBy(1);
                InsertLine(false);
                StateChanged?.Invoke();
            }
        }
        """;

    /// <summary>The baseline differs by exactly one line (33: <c>e.Handled</c>, not <c>evt.Handled</c>),
    /// so the change gutter lights the same line the error squiggle sits on.</summary>
    public static readonly string CodeEditorBaseline = CodeEditorCode.Replace("if (evt.Handled)", "if (e.Handled)");

    public const string CompletionSessionCode = """
        namespace Darkraise.Win32UI.Controls.Completion;

        using Darkraise.Win32UI.Core;

        /// <summary>
        /// One open completion session: the candidate list, the highlighted
        /// index, and the prefix span it replaces on accept.
        /// </summary>
        public sealed class CompletionSession
        {
            private readonly List<CompletionItem> _items = [];
            private readonly string _prefix;
            private object? _cache;
            private int _index;

            public CompletionSession(string prefix)
            {
                _prefix = prefix;
            }

            public bool IsOpen { get; private set; }

            public void MoveSelection(int delta)
            {
                _index = (_index + delta + _items.Count) % _items.Count;
            }

            public string CommitCurrent(KeyEventArgs source, bool auto)
            {
                IsOpen = false;
                return _items[_index].InsertText ?? _prefix;
            }
        }
        """;

    public static readonly string CompletionSessionBaseline = CompletionSessionCode.Replace(
        "_index = (_index + delta + _items.Count) % _items.Count;",
        "_index = Math.Clamp(_index + delta, 0, _items.Count - 1);"
    );

    public const string InputRouterCode = """
        namespace Darkraise.Win32UI.Core;

        using Darkraise.Win32UI.Controls;

        /// <summary>
        /// Routes raw window messages to the hovered and focused controls:
        /// hit-testing on mouse moves, capture during drags, and key dispatch.
        /// </summary>
        public sealed class InputRouter
        {
            private readonly Window _window;
            private Control? _hovered;
            private Control? _captured;

            public InputRouter(Window window)
            {
                _window = window;
            }

            public void RouteMouseMove(int x, int y)
            {
                var hit = _captured ?? HitTestEngine.HitTest(_window, x, y);
                if (ReferenceEquals(hit, _hovered))
                    return;
                _hovered?.OnMouseLeave();
                _hovered = hit;
                _hovered?.OnMouseEnter();
            }
        }
        """;

    public const string ThemeRendererCode = """
        namespace Darkraise.Win32UI.Graphics;

        using Darkraise.Win32UI.Theming;

        /// <summary>
        /// Paints the shared box-model chrome for every themed control:
        /// fills, borders, corner radii, and focus rings from ThemeTokens.
        /// </summary>
        public static class ThemeRenderer
        {
            public static void PaintBox(IDrawingContext ctx, BoxStyle style, Rectangle bounds)
            {
                if (style.Background is { } fill)
                    ctx.FillRoundedRect(bounds, style.Radius, fill);
                if (style.BorderColor is { } border && style.BorderWidth > 0f)
                    ctx.StrokeRoundedRect(bounds, style.Radius, border, style.BorderWidth);
            }

            public static void PaintFocusRing(IDrawingContext ctx, Rectangle bounds, ThemeTokens tokens)
            {
                var ring = bounds.Inflate(2, 2);
                ctx.StrokeRoundedRect(ring, new CornerRadius(tokens.RadiusSm), tokens.BorderFocus, 2f);
            }
        }
        """;

    /// <summary>The four boot tabs, in strip order; the first is the active hero document.</summary>
    public static readonly IReadOnlyList<SeedDocument> Documents =
    [
        new(MainFile, CodeEditorCode, CodeEditorBaseline),
        new("CompletionSession.cs", CompletionSessionCode, CompletionSessionBaseline),
        new("InputRouter.cs", InputRouterCode, null),
        new("ThemeRenderer.cs", ThemeRendererCode, null),
    ];

    /// <summary>Tree files without seed content open as small readonly placeholders.</summary>
    public static string PlaceholderCode(string fileName) =>
        $"// {fileName}\n//\n// This file is part of the seeded workspace but not one of the\n// showcase's editable documents. Open one of the tabbed files to\n// try editing, completion, find/replace, and folding.\n";

    /// <summary>Explorer tree, exactly as mocked (spec §4). Three git-marked files feed the rail badge.</summary>
    public static readonly WorkspaceNode Workspace = new(
        "Darkraise.Win32UI",
        new WorkspaceNode(
            "src",
            new WorkspaceNode(
                "Controls",
                new WorkspaceNode("Button.cs"),
                new WorkspaceNode("CheckBox.cs"),
                new WorkspaceNode(MainFile, "M"),
                new WorkspaceNode("ComboBox.cs")
            ),
            new WorkspaceNode(
                "Graphics",
                new WorkspaceNode(
                    "Direct2D",
                    new WorkspaceNode("D2DFactoryManager.cs"),
                    new WorkspaceNode("Direct2DDrawingContext.cs")
                )
                {
                    StartCollapsed = true,
                },
                new WorkspaceNode("ThemeRenderer.cs", "U")
            ),
            new WorkspaceNode("Theming", new WorkspaceNode("ThemeManager.cs"), new WorkspaceNode("ThemeTokens.cs"))
            {
                StartCollapsed = true,
            },
            new WorkspaceNode("Window.cs", "M")
        ),
        new WorkspaceNode("tests", new WorkspaceNode("CodeEditorTests.cs")) { StartCollapsed = true },
        new WorkspaceNode("Darkraise.Win32UI.csproj"),
        new WorkspaceNode("README.md")
    );

    public const int GitMarkedFileCount = 3;

    /// <summary>The one error the analysis publishes on CodeEditor.cs — anchored to the 'evt' token.</summary>
    public static IReadOnlyList<Diagnostic> CodeEditorDiagnostics { get; } = BuildCodeEditorDiagnostics();

    /// <summary>Two warnings on CompletionSession.cs — the unused '_cache' field and the unused 'auto' parameter.</summary>
    public static IReadOnlyList<Diagnostic> CompletionSessionDiagnostics { get; } = BuildCompletionSessionDiagnostics();

    private static Diagnostic[] BuildCodeEditorDiagnostics()
    {
        var (line, col) = Locate(CodeEditorCode, "evt");
        return
        [
            new Diagnostic
            {
                Line = line,
                StartColumn = col,
                EndColumn = col + "evt".Length,
                Severity = DiagnosticSeverity.Error,
                Message = "The name 'evt' does not exist in the current context",
                Source = "CS0103",
            },
        ];
    }

    private static Diagnostic[] BuildCompletionSessionDiagnostics()
    {
        var (cacheLine, cacheCol) = Locate(CompletionSessionCode, "_cache");
        var (autoLine, autoCol) = Locate(CompletionSessionCode, "bool auto");
        autoCol += "bool ".Length;
        return
        [
            new Diagnostic
            {
                Line = cacheLine,
                StartColumn = cacheCol,
                EndColumn = cacheCol + "_cache".Length,
                Severity = DiagnosticSeverity.Warning,
                Message = "The field 'CompletionSession._cache' is never used",
                Source = "CS0169",
            },
            new Diagnostic
            {
                Line = autoLine,
                StartColumn = autoCol,
                EndColumn = autoCol + "auto".Length,
                Severity = DiagnosticSeverity.Warning,
                Message = "Remove unused parameter 'auto'",
                Source = "IDE0060",
            },
        ];
    }

    private static (int Line, int Column) Locate(string code, string token)
    {
        var lines = code.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int col = lines[i].IndexOf(token, StringComparison.Ordinal);
            if (col >= 0)
                return (i, col);
        }
        throw new InvalidOperationException($"Seed token '{token}' not found.");
    }

    public static CodeLanguage LanguageFor(string fileName) =>
        Path.GetExtension(fileName) switch
        {
            ".cs" => CodeLanguage.CSharp,
            ".csproj" => CodeLanguage.Xml,
            ".md" => CodeLanguage.Markdown,
            _ => CodeLanguage.PlainText,
        };
}
