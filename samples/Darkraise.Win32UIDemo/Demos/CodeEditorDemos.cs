namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Dedicated showcase for the editable <see cref="CodeDisplay"/> driven entirely by a toolbar — every
/// editor command (undo/redo, clipboard, comment, indent, line operations) is exposed as a button,
/// the language is switchable live, and a status bar tracks the caret, selection, and document size.
/// </summary>
internal static class CodeEditorDemos
{
    private const int EditorWidth = 780;

    private static readonly (string Name, CodeLanguage Lang)[] Langs =
    [
        ("C#", CodeLanguage.CSharp),
        ("JavaScript", CodeLanguage.JavaScript),
        ("TypeScript", CodeLanguage.TypeScript),
        ("Python", CodeLanguage.Python),
        ("JSON", CodeLanguage.Json),
        ("SQL", CodeLanguage.Sql),
        ("CSS", CodeLanguage.Css),
        ("YAML", CodeLanguage.Yaml),
        ("Bash", CodeLanguage.Bash),
        ("XML / HTML", CodeLanguage.Xml),
        ("Java", CodeLanguage.Java),
        ("C", CodeLanguage.C),
        ("C++", CodeLanguage.Cpp),
        ("Go", CodeLanguage.Go),
        ("Rust", CodeLanguage.Rust),
        ("Kotlin", CodeLanguage.Kotlin),
        ("Swift", CodeLanguage.Swift),
        ("PHP", CodeLanguage.Php),
        ("Ruby", CodeLanguage.Ruby),
        ("Dart", CodeLanguage.Dart),
        ("Markdown", CodeLanguage.Markdown),
        ("TOML", CodeLanguage.Toml),
        ("Dockerfile", CodeLanguage.Dockerfile),
        ("INI", CodeLanguage.Ini),
        ("GraphQL", CodeLanguage.GraphQl),
        ("F#", CodeLanguage.FSharp),
        ("VB.NET", CodeLanguage.VisualBasic),
        ("PowerShell", CodeLanguage.PowerShell),
        ("Lua", CodeLanguage.Lua),
    ];

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("Code Editor", IconKind.FileCode, BuildPage);
    }

    private static Control BuildPage()
    {
        var editor = new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = SampleCode,
            Width = EditorWidth,
            Height = 400,
            ReadOnly = false,
            HighlightCurrentLine = true,
            ShowBreadcrumbs = true,
        };
        editor.AddCompletionProvider(new DemoSnippetProvider()); // custom provider on top of keywords + words
        editor.AddHoverProvider(new DemoHoverProvider()); // dwell over a keyword for a description
        editor.AddSignatureHelpProvider(new DemoSignatureProvider()); // type "Add(" or "Substring(" for signatures
        editor.AddCodeActionProvider(new DemoCodeActionProvider()); // Ctrl+. (or the lightbulb) fixes a diagnostic
        editor.AddInlayHintProvider(new DemoInlayHintProvider()); // inferred-type and parameter-name chips
        editor.AddCodeLensProvider(new DemoCodeLensProvider(editor)); // a reference / run lens above each member
        editor.SetDiagnostics( // a host (compiler/linter) would push these; F8 / Shift+F8 jumps between them
        [
            new()
            {
                Line = 9,
                StartColumn = 33,
                EndColumn = 38,
                Severity = DiagnosticSeverity.Warning,
                Message = "Field could be made read-only.",
                Source = "analyzer",
            },
            new()
            {
                Line = 14,
                StartColumn = 18,
                EndColumn = 38,
                Severity = DiagnosticSeverity.Error,
                Message = "The name 'ArgumentException' does not exist in the current context.",
                Source = "csc",
            },
        ]);

        // A baseline (e.g. last-saved/committed text) so the change gutter shows added/modified/deleted bars.
        editor.SetBaseline(
            SampleCode
                .Replace("public sealed class TodoList", "public class TodoList") // current adds "sealed" → modified
                .Replace(
                    "    private readonly List<string> _items = new();",
                    "    private List<string> _items = new();\n    // TODO: make readonly"
                ) // baseline has an extra line current lacks → deletion marker; and readonly → modified
        );

        // Run a command, then return focus to the editor so the caret stays live and typing continues.
        Button Tool(IconKind icon, string tip, Action command)
        {
            var b = new Button
            {
                Icon = icon,
                Variant = ButtonVariant.Ghost,
                IconSize = 16f,
                Width = 34,
                Height = 30,
            };
            b.Click += () =>
            {
                command();
                editor.Focus();
            };
            View.Tooltip(b, tip);
            return b;
        }

        var undo = Tool(IconKind.Undo2, "Undo (Ctrl+Z)", editor.Undo);
        var redo = Tool(IconKind.Redo2, "Redo (Ctrl+Y)", editor.Redo);
        var cut = Tool(IconKind.Scissors, "Cut line / selection (Ctrl+X)", editor.Cut);
        var copy = Tool(IconKind.Copy, "Copy (Ctrl+C)", editor.Copy);
        var paste = Tool(IconKind.ClipboardPaste, "Paste (Ctrl+V)", editor.Paste);
        var comment = Tool(IconKind.SquareSlash, "Toggle line comment (Ctrl+/)", editor.ToggleLineComment);
        var indent = Tool(IconKind.IndentIncrease, "Indent (Tab)", editor.Indent);
        var outdent = Tool(IconKind.IndentDecrease, "Outdent (Shift+Tab)", editor.Outdent);
        var dup = Tool(IconKind.CopyPlus, "Duplicate line (Shift+Alt+Down)", editor.DuplicateLine);
        var moveUp = Tool(IconKind.ArrowUp, "Move line up (Alt+Up)", editor.MoveLineUp);
        var moveDown = Tool(IconKind.ArrowDown, "Move line down (Alt+Down)", editor.MoveLineDown);
        var del = Tool(IconKind.Trash2, "Delete line (Ctrl+Shift+K)", editor.DeleteLine);

        var upper = Tool(IconKind.CaseUpper, "UPPERCASE", () => editor.TransformCase(CodeDisplay.LetterCase.Upper));
        var lower = Tool(IconKind.CaseLower, "lowercase", () => editor.TransformCase(CodeDisplay.LetterCase.Lower));
        var title = Tool(IconKind.CaseSensitive, "Title Case", () => editor.TransformCase(CodeDisplay.LetterCase.Title));
        var join = Tool(IconKind.FoldVertical, "Join lines (Ctrl+J)", editor.JoinLines);
        var trim = Tool(IconKind.Eraser, "Trim trailing whitespace", editor.TrimTrailingWhitespace);

        var caretBelow = Tool(IconKind.TextCursorInput, "Add cursor below (Ctrl+Alt+Down)", editor.AddCaretBelow);
        var addNext = Tool(IconKind.TextSelect, "Add cursor at next occurrence (Ctrl+D)", editor.AddNextOccurrence);
        var selectAllOcc = Tool(IconKind.TextSelection, "Select all occurrences (Ctrl+Shift+L)", editor.SelectAllOccurrences);

        var bookmark = Tool(IconKind.Bookmark, "Toggle bookmark", editor.ToggleBookmark);
        var bookmarkNext = Tool(IconKind.ChevronsDown, "Next bookmark", editor.NextBookmark);
        var bookmarkPrev = Tool(IconKind.ChevronsUp, "Previous bookmark", editor.PreviousBookmark);

        var foldAll = Tool(IconKind.ChevronsDownUp, "Fold all (click a gutter chevron to fold one)", editor.FoldAll);
        var unfoldAll = Tool(IconKind.ChevronsUpDown, "Unfold all", editor.UnfoldAll);

        var goToSymbol = Tool(IconKind.ListTree, "Go to symbol (Ctrl+Shift+O)", editor.ShowGoToSymbol);

        var quickFix = Tool(IconKind.Lightbulb, "Quick fix / code actions (Ctrl+.)", editor.ShowCodeActions);
        var rename = Tool(IconKind.SquarePen, "Rename symbol (F2)", editor.BeginRename);
        var snippet = Tool(
            IconKind.Braces,
            "Insert a for-loop snippet — Tab between stops",
            () => editor.InsertSnippet("for (int $1 = 0; $1 < ${2:count}; $1++)\n{\n    $0\n}")
        );

        var toolRow = new LPC.Inline { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        toolRow.Add(undo);
        toolRow.Add(redo);
        toolRow.Add(Sep());
        toolRow.Add(cut);
        toolRow.Add(copy);
        toolRow.Add(paste);
        toolRow.Add(Sep());
        toolRow.Add(comment);
        toolRow.Add(indent);
        toolRow.Add(outdent);
        toolRow.Add(Sep());
        toolRow.Add(dup);
        toolRow.Add(moveUp);
        toolRow.Add(moveDown);
        toolRow.Add(del);
        toolRow.Add(Sep());
        toolRow.Add(upper);
        toolRow.Add(lower);
        toolRow.Add(title);
        toolRow.Add(join);
        toolRow.Add(trim);
        toolRow.Add(Sep());
        toolRow.Add(caretBelow);
        toolRow.Add(addNext);
        toolRow.Add(selectAllOcc);
        toolRow.Add(Sep());
        toolRow.Add(bookmark);
        toolRow.Add(bookmarkNext);
        toolRow.Add(bookmarkPrev);
        toolRow.Add(Sep());
        toolRow.Add(foldAll);
        toolRow.Add(unfoldAll);
        toolRow.Add(goToSymbol);
        toolRow.Add(Sep());
        toolRow.Add(quickFix);
        toolRow.Add(rename);
        toolRow.Add(snippet);

        var toolbar = new Panel
        {
            Surface = SurfaceLevel.Header,
            ShowBorder = true,
            CornerRadius = ThemeManager.Current.RadiusMd,
            Padding = new Padding(6),
            Width = EditorWidth,
        };
        toolbar.Add(toolRow);

        // ── Find & replace — the BUILT-IN bar (decision 7 of the 7.9 design spec replaces the old
        // hand-assembled external row here). Ctrl+F floats a find row over the editor's top-right corner
        // and focuses it; Ctrl+H expands the replace row too; typing/toggles live-drive the search; F3 /
        // Shift+F3 step matches from inside the bar; Esc (or its close button) hides it, returns focus to
        // the editor, and clears the search. None of that needs any wiring here — CodeDisplay.UseBuiltInFindBar
        // defaults to true. These two buttons exist purely so the bar is discoverable without a keypress.
        var showFind = IconButton(IconKind.Search, editor.ShowFindBar, "Show find (Ctrl+F)");
        var showReplace = IconButton(IconKind.Replace, editor.ShowReplaceBar, "Show find & replace (Ctrl+H)");
        var findBarNotes = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        findBarNotes.Add(showFind);
        findBarNotes.Add(showReplace);
        findBarNotes.Add(
            new Label
            {
                Text = "Floats over the editor's top-right corner — nothing here builds or positions it.",
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Sm,
            }
        );

        // ── Go-to-line input (Ctrl+F reveals the find bar; Ctrl+G focuses this) ──
        var gotoBox = new TextBox { Placeholder = "Line #", Width = 90 };
        var gotoBtn = new Button
        {
            Text = "Go to line",
            Variant = ButtonVariant.Outline,
            Height = 30,
        };

        void DoGoto()
        {
            if (int.TryParse(gotoBox.Text, out int line))
            {
                editor.GoToLine(line);
                editor.Focus();
            }
        }

        gotoBtn.Click += DoGoto;
        editor.GoToLineRequested += () => gotoBox.Focus();

        var gotoRow = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        gotoRow.Add(gotoBox);
        gotoRow.Add(gotoBtn);

        // ── Status bar (caret / selection / size), refreshed from the editor's StateChanged event ──
        var status = new Label
        {
            Text = "",
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };
        var statusBar = new Panel
        {
            Surface = SurfaceLevel.Header,
            ShowBorder = true,
            CornerRadius = ThemeManager.Current.RadiusMd,
            Padding = new Padding(8),
            Width = EditorWidth,
        };
        statusBar.Add(status);

        // ── Language picker ──
        var langCombo = new ComboBox { Width = 160 };
        foreach (var (name, _) in Langs)
            langCombo.Items.Add(name);
        langCombo.SelectedIndex = 0;

        void Refresh()
        {
            undo.Enabled = editor.CanUndo;
            redo.Enabled = editor.CanRedo;
            int sel = editor.SelectionLength;
            string selPart = sel > 0 ? $"   ·   {sel} selected" : "";
            string lang = langCombo.SelectedIndex >= 0 ? Langs[langCombo.SelectedIndex].Name : "";
            status.Text =
                $"Ln {editor.CaretLine + 1},  Col {editor.CaretColumn + 1}{selPart}"
                + $"   ·   {editor.Code.Length} chars   ·   {lang}";
        }

        langCombo.SelectionChanged += i =>
        {
            editor.Language = Langs[i].Lang;
            Refresh();
        };
        editor.StateChanged += Refresh;
        Refresh();

        // ── Options row (live editor settings) ──
        var indentMode = View.SegmentedControl()
            .Items("Spaces", "Tabs")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.IndentWithSpaces = i == 0)
            .Build();

        var gutter = View.SegmentedControl()
            .Items("Numbers", "No numbers")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.ShowLineNumbers = i == 0)
            .Build();

        var currentLine = View.SegmentedControl()
            .Items("Line glow", "Off")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.HighlightCurrentLine = i == 0)
            .Build();

        var autoClose = View.SegmentedControl()
            .Items("On", "Off")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.AutoCloseBrackets = i == 0)
            .Build();

        var whitespace = View.SegmentedControl()
            .Items("Off", "Show")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.ShowWhitespace = i == 1)
            .Build();

        var indentGuides = View.SegmentedControl()
            .Items("Off", "Show")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.ShowIndentGuides = i == 1)
            .Build();

        var rulers = View.SegmentedControl()
            .Items("Off", "80 · 120")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.Rulers = i == 1 ? [80, 120] : [])
            .Build();

        var occurrences = View.SegmentedControl()
            .Items("On", "Off")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.HighlightOccurrences = i == 0)
            .Build();

        var caret = View.SegmentedControl()
            .Items("Blink", "Steady")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.CaretBlink = i == 0)
            .Build();

        var bracketColors = View.SegmentedControl()
            .Items("On", "Off")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.BracketColorization = i == 0)
            .Build();

        var wordWrap = View.SegmentedControl()
            .Items("Off", "On")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.WordWrap = i == 1)
            .Build();

        var minimap = View.SegmentedControl()
            .Items("Off", "On")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.ShowMinimap = i == 1)
            .Build();

        var stickyScroll = View.SegmentedControl()
            .Items("Off", "On")
            .SelectedIndex(0)
            .OnSelectionChanged(i => editor.StickyScroll = i == 1)
            .Build();

        var options = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        options.Add(OptionGroup("Language", langCombo));
        options.Add(OptionGroup("Indent", indentMode));
        options.Add(OptionGroup("Gutter", gutter));
        options.Add(OptionGroup("Current line", currentLine));
        options.Add(OptionGroup("Auto-close", autoClose));
        options.Add(OptionGroup("Whitespace", whitespace));
        options.Add(OptionGroup("Indent guides", indentGuides));
        options.Add(OptionGroup("Rulers", rulers));
        options.Add(OptionGroup("Occurrences", occurrences));
        options.Add(OptionGroup("Caret", caret));
        options.Add(OptionGroup("Bracket colors", bracketColors));
        options.Add(OptionGroup("Word wrap", wordWrap));
        options.Add(OptionGroup("Minimap", minimap));
        options.Add(OptionGroup("Sticky scroll", stickyScroll));

        // ── UseBuiltInFindBar = false — host-owned find UI, in miniature ──
        // A consumer that wants full control over its own find UI (a different layout, a status-bar
        // find field, whatever) sets this false and gets exactly the pre-7.9 events-only contract back:
        // Ctrl+F/Ctrl+H still raise FindRequested/ReplaceRequested, but the bar never appears — only
        // Find() itself (called here directly) still drives the engine and its match highlighting.
        var optOutEditor = new CodeDisplay
        {
            Language = CodeLanguage.PlainText,
            Code = "foo bar foo baz foo",
            Width = 360,
            Height = 90,
            ReadOnly = false,
            UseBuiltInFindBar = false,
        };
        var optOutFind = new TextBox { Placeholder = "Find (Ctrl+F focuses this)", Width = 220 };
        optOutFind.TextChanged += t => optOutEditor.Find(t);
        optOutEditor.FindRequested += () => optOutFind.Focus();
        var optOutRow = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        optOutRow.Add(optOutFind);
        optOutRow.Add(optOutEditor);

        return Page(
            "Code Editor",
            "A fully editable CodeDisplay wired to a command toolbar plus find & replace. Every button maps to an editor "
                + "command and a keyboard shortcut; the toolbar also exposes case transforms, line joining, and whitespace "
                + "trimming. Multiple cursors: Ctrl+Alt+Up/Down add a caret, Ctrl+D adds the next occurrence, Ctrl+Shift+L "
                + "selects all, Alt+Click adds one, Esc collapses. Shift+Alt+drag is a column selection; Shift+Alt+Left/Right "
                + "expand/shrink the selection; Ctrl+Space autocompletes from keywords, document words, and custom snippets; hover a keyword for "
                + "a description; type a call like Add( for signature help; diagnostics show as squiggles with gutter markers "
                + "(F8 jumps between them, hover for the message); the change gutter marks edits against a baseline "
                + "(Alt+F5 jumps between changes, click a bar to peek the original); a breadcrumb bar shows the enclosing "
                + "scope and Ctrl+Shift+O lists symbols. Ctrl+. (or the lightbulb) offers quick fixes for a diagnostic; "
                + "F2 renames the symbol under the caret across every occurrence; the Braces button inserts a snippet whose "
                + "$1/$2 tab stops you cycle with Tab (mirrored placeholders edit together). Inferred-type and parameter-name "
                + "inlay chips sit between tokens, and a clickable reference / run lens floats above each member. Search supports "
                + "case, whole-word, and regex with live match highlighting; brackets auto-close and matching/pairs are colored. Click to type.",
            toolbar,
            Section("Find & replace  (Ctrl+F · Ctrl+H · F3 · Esc)", findBarNotes),
            Section("Go to line  (Ctrl+G)", gotoRow),
            editor,
            Section(
                "Right-click menu — editor: the full command set — Cut/Copy/Paste, Select All, Undo/Redo, Toggle "
                    + "Line Comment, Transform Case (submenu), Quick Fixes, Rename, Find, Go to Line, and Go to "
                    + "Symbol — each item's enabled state matches what it would actually do: Copy/Cut disable "
                    + "with no selection, Paste disables with an empty clipboard, Undo/Redo disable with no "
                    + "history. Ctrl+C/Ctrl+X still fall back to the whole document / whole line when nothing "
                    + "is selected — that fallback is keyboard-only now; Select All is the menu's route to "
                    + "copy everything. Right-click inside a selection keeps it selected; outside one, the "
                    + "caret jumps to the click first, same as VS.",
                new Label
                {
                    Text = "Right-click anywhere in the editor above to try it.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                }
            ),
            statusBar,
            Section("Options", options),
            Section(
                "Custom syntax theme — a hand-built SyntaxTheme, entirely outside the SyntaxThemes registry "
                    + "(see the CodeDisplay page's scheme picker for the named-preset half of this). "
                    + "CodeDisplay.SyntaxTheme accepts any instance you construct: this one keeps the nine "
                    + "syntax hues neon, but Ruler/diagnostics/diff-gutter/bracket-rainbow still resolve from "
                    + "the live theme tokens, the same discipline the built-in and registry palettes follow.",
                CustomSyntaxThemeDemo()
            ),
            Section("UseBuiltInFindBar = false  (host-owned find UI)", optOutRow),
            Section(
                "Border — theme-owned by design. CodeDisplay's border is theme-radius-owned: the "
                    + "universal CornerRadius / BorderThickness / BorderColor knobs are sealed and have no "
                    + "effect here. ShowBorder is the only supported chrome knob.",
                OptionGroup(
                    "ShowBorder = true (default)",
                    new CodeDisplay
                    {
                        Language = CodeLanguage.CSharp,
                        Code = SampleCode,
                        Width = 240,
                        Height = 140,
                        ShowLineNumbers = false,
                        ReadOnly = true,
                        ShowBorder = true,
                    }
                ),
                OptionGroup(
                    "ShowBorder = false (full-bleed)",
                    new CodeDisplay
                    {
                        Language = CodeLanguage.CSharp,
                        Code = SampleCode,
                        Width = 240,
                        Height = 140,
                        ShowLineNumbers = false,
                        ReadOnly = true,
                        ShowBorder = false,
                    }
                )
            )
        );
    }

    // A hand-built SyntaxTheme, proving the CUSTOM path (T-5.24) independent of the SyntaxThemes
    // registry: only the nine syntax hues are neon literals; every other member is read from the live
    // theme tokens at construction time, the same chrome-from-tokens discipline SyntaxTheme.Dark/Light
    // and every registry preset follow.
    private static Control CustomSyntaxThemeDemo()
    {
        var tokens = ThemeManager.Current;
        var neon = new SyntaxTheme
        {
            Default = tokens.Foreground,
            Keyword = new Color(0xFF, 0x00, 0xD4),
            ControlKeyword = new Color(0xFF, 0x00, 0xD4),
            Type = new Color(0x00, 0xF0, 0xFF),
            Function = new Color(0x39, 0xFF, 0x14),
            Variable = tokens.Foreground,
            Number = new Color(0xFF, 0xD1, 0x00),
            StringLiteral = new Color(0xFF, 0x61, 0xF6),
            Comment = new Color(0x6B, 0x6B, 0x8D),
            Operator = tokens.ForegroundMuted,
            Invalid = tokens.Destructive.Base,
            Ruler = tokens.Border,
            BracketColors = [new Color(0xFF, 0x00, 0xD4), new Color(0x00, 0xF0, 0xFF), new Color(0x39, 0xFF, 0x14)],
            DiagnosticError = tokens.Destructive.Base,
            DiagnosticWarning = tokens.Warning.Base,
            DiagnosticInfo = tokens.Info.Base,
            DiagnosticHint = tokens.ForegroundMuted,
            DiffAdded = tokens.Success.Base,
            DiffModified = tokens.Info.Base,
            DiffDeleted = tokens.Destructive.Base,
        };

        return new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = SampleCode,
            Width = EditorWidth,
            Height = 200,
            ShowLineNumbers = false,
            ReadOnly = true,
            SyntaxTheme = neon,
        };
    }

    private static Button IconButton(IconKind icon, Action onClick, string? tooltip = null)
    {
        var b = new Button
        {
            Icon = icon,
            Variant = ButtonVariant.Ghost,
            IconSize = 16f,
            Width = 34,
            Height = 30,
        };
        b.Click += () => onClick();
        if (tooltip is not null)
            View.Tooltip(b, tooltip);
        return b;
    }

    // A fixed-size vertical separator. (A real vertical Divider stretches to the available height, which
    // is unbounded inside the page's ScrollViewer → it must not be used in an auto-height row.)
    private static Control Sep() =>
        new Panel
        {
            Width = 1,
            Height = 22,
            Surface = SurfaceLevel.Surface3,
        };

    private static Control OptionGroup(string label, Control control)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(
            new Label
            {
                Text = label,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Sm,
            }
        );
        col.Add(control);
        return col;
    }

    private const string SampleCode = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Demo;

        // Try the toolbar above, or edit directly — this buffer is live.
        public sealed class TodoList
        {
            private readonly List<string> _items = new();

            public void Add(string task)
            {
                if (string.IsNullOrWhiteSpace(task))
                    throw new ArgumentException("Task cannot be empty.", nameof(task));
                _items.Add(task.Trim());
            }

            public IReadOnlyList<string> Pending => _items.AsReadOnly();

            public int Count => _items.Count;

            public override string ToString() => string.Join(Environment.NewLine, _items.Select((t, i) => $"{i + 1}. {t}"));
        }
        """;

    // Demonstrates a custom completion source: a few C# snippets surfaced alongside the built-in keyword and
    // document-word completions (try typing "cw" or "foreach" then Ctrl+Space).
    private sealed class DemoSnippetProvider : ICompletionProvider
    {
        private static readonly CompletionItem[] _snippets =
        [
            new()
            {
                Label = "cw",
                InsertText = "Console.WriteLine();",
                Kind = CompletionItemKind.Snippet,
                Detail = "write line",
            },
            new()
            {
                Label = "ctor",
                InsertText = "public Demo() { }",
                Kind = CompletionItemKind.Snippet,
                Detail = "constructor",
            },
            new()
            {
                Label = "propfull",
                InsertText = "public int Value { get; set; }",
                Kind = CompletionItemKind.Snippet,
                Detail = "property",
            },
            new()
            {
                Label = "foreach",
                Snippet = "foreach (var ${1:item} in ${2:items})\n{\n    $0\n}",
                Kind = CompletionItemKind.Snippet,
                Detail = "loop (tab stops)",
            },
        ];

        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if (context.Language != CodeLanguage.CSharp)
                yield break;
            foreach (var s in _snippets)
                if (s.Label.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                    yield return s;
        }
    }

    // Demonstrates hover: dwell over one of these C# keywords to see a short description.
    private sealed class DemoHoverProvider : IHoverProvider
    {
        private static readonly Dictionary<string, string> _docs = new()
        {
            ["class"] = "Declares a reference type with members and inheritance.",
            ["public"] = "Access modifier: visible to all other code.",
            ["sealed"] = "Prevents a class from being inherited.",
            ["void"] = "A method that returns no value.",
            ["string"] = "An immutable sequence of UTF-16 characters (System.String).",
            ["readonly"] = "A field assignable only in its declaration or a constructor.",
            ["return"] = "Exits a method, optionally yielding a value to the caller.",
        };

        public HoverInfo? GetHover(HoverContext c) =>
            _docs.TryGetValue(c.Word, out var doc) ? new HoverInfo { Title = c.Word, Content = doc } : null;
    }

    // Demonstrates signature help: type "Add(" or "Substring(" to see the signature with the active parameter.
    private sealed class DemoSignatureProvider : ISignatureHelpProvider
    {
        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c) =>
            c.FunctionName switch
            {
                "Add" => new SignatureHelp
                {
                    Label = "Add(string task)",
                    Parameters = [new SignatureParameter { Label = "string task" }],
                },
                "Substring" => new SignatureHelp
                {
                    Label = "Substring(int startIndex, int length)",
                    Parameters =
                    [
                        new SignatureParameter { Label = "int startIndex" },
                        new SignatureParameter { Label = "int length" },
                    ],
                },
                _ => null,
            };
    }

    // Demonstrates quick fixes: for each diagnostic covering the caret, offer to insert a suppression comment
    // above its line (one undo step). A real host would offer "add using", "remove unused", etc.
    private sealed class DemoCodeActionProvider : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext c)
        {
            foreach (var d in c.Diagnostics)
            {
                string indent = new(' ', LeadingSpaces(c.GetLine(d.Line)));
                yield return new CodeAction
                {
                    Title = $"Suppress: {Shorten(d.Message)}",
                    Kind = CodeActionKind.QuickFix,
                    Edits =
                    [
                        new CodeTextEdit
                        {
                            StartLine = d.Line,
                            StartColumn = 0,
                            EndLine = d.Line,
                            EndColumn = 0,
                            NewText = $"{indent}// suppressed: {d.Message}\n",
                        },
                    ],
                };
            }
        }

        private static int LeadingSpaces(string s)
        {
            int i = 0;
            while (i < s.Length && s[i] == ' ')
                i++;
            return i;
        }

        private static string Shorten(string s) => s.Length <= 34 ? s : s[..33] + "…";
    }

    // Demonstrates inlay hints: a parameter-name chip before a ".Add(" argument and an inferred-type chip on a
    // target-typed "new()". The chips are drawn between tokens and never become part of the document text.
    private sealed class DemoInlayHintProvider : IInlayHintProvider
    {
        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext c)
        {
            for (int line = c.FirstLine; line <= c.LastLine; line++)
            {
                string s = c.GetLine(line);
                int add = s.IndexOf(".Add(", StringComparison.Ordinal);
                if (add >= 0)
                    yield return new InlayHint
                    {
                        Line = line,
                        Column = add + 5,
                        Text = "task:",
                        Kind = InlayHintKind.Parameter,
                        PaddingRight = false,
                    };
                int ctor = s.IndexOf("new()", StringComparison.Ordinal);
                if (ctor >= 0)
                    yield return new InlayHint
                    {
                        Line = line,
                        Column = ctor + 3, // between "new" and "()"
                        Text = "List<string>",
                        Kind = InlayHintKind.Type,
                        PaddingLeft = true,
                        PaddingRight = false,
                    };
            }
        }
    }

    // Demonstrates code lens: a clickable annotation row above each public member — a reference count and a
    // "run" lens that moves the caret to the member.
    private sealed class DemoCodeLensProvider(CodeDisplay editor) : ICodeLensProvider
    {
        public IEnumerable<CodeLens> GetCodeLenses(CodeLensContext c)
        {
            for (int line = 0; line < c.LineCount; line++)
            {
                string s = c.GetLine(line).TrimStart();
                if (!s.StartsWith("public ", StringComparison.Ordinal) || (!s.Contains('(') && !s.Contains("=>")))
                    continue;
                int target = line;
                yield return new CodeLens { Line = line, Text = "0 references" };
                yield return new CodeLens
                {
                    Line = line,
                    Text = "▶ run",
                    Command = () => editor.GoToLine(target + 1),
                };
            }
        }
    }
}
