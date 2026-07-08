namespace Darkraise.Win32UI.Builder;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Refactoring;

/// <summary>Fluent builder for <see cref="CodeDisplay"/>.</summary>
public class CodeDisplayBuilder : ViewBuilder<CodeDisplay, CodeDisplayBuilder>
{
    public CodeDisplayBuilder()
        : base(new CodeDisplay()) { }

    public CodeDisplayBuilder(string code, CodeLanguage language = CodeLanguage.PlainText)
        : base(new CodeDisplay { Code = code, Language = language }) { }

    /// <summary>Sets the source text.</summary>
    public CodeDisplayBuilder Code(string code)
    {
        Control.Code = code;
        return this;
    }

    /// <summary>Sets the language used for syntax highlighting.</summary>
    public CodeDisplayBuilder Language(CodeLanguage language)
    {
        Control.Language = language;
        return this;
    }

    /// <summary>Toggles the line-number gutter.</summary>
    public CodeDisplayBuilder LineNumbers(bool show = true)
    {
        Control.ShowLineNumbers = show;
        return this;
    }

    /// <summary>Toggles the copy-to-clipboard button.</summary>
    public CodeDisplayBuilder CopyButton(bool show = true)
    {
        Control.ShowCopyButton = show;
        return this;
    }

    /// <summary>Sets the font size in pixels.</summary>
    public CodeDisplayBuilder FontSize(float size)
    {
        Control.FontSize = size;
        return this;
    }

    /// <summary>Sets the (monospace) font family.</summary>
    public CodeDisplayBuilder FontFamily(string family)
    {
        Control.FontFamily = family;
        return this;
    }

    /// <summary>Sets the tab width in columns.</summary>
    public CodeDisplayBuilder TabSize(int size)
    {
        Control.TabSize = size;
        return this;
    }

    /// <summary>Sets the syntax color theme.</summary>
    public CodeDisplayBuilder Theme(SyntaxTheme theme)
    {
        Control.SyntaxTheme = theme;
        return this;
    }

    /// <summary>Sets whether the text can be edited.</summary>
    public CodeDisplayBuilder ReadOnly(bool readOnly = true)
    {
        Control.ReadOnly = readOnly;
        return this;
    }

    /// <summary>Inserts spaces instead of tab characters when indenting.</summary>
    public CodeDisplayBuilder IndentWithSpaces(bool useSpaces = true)
    {
        Control.IndentWithSpaces = useSpaces;
        return this;
    }

    /// <summary>Highlights the line containing the caret.</summary>
    public CodeDisplayBuilder HighlightCurrentLine(bool highlight = true)
    {
        Control.HighlightCurrentLine = highlight;
        return this;
    }

    /// <summary>Auto-inserts closing brackets and quotes while typing.</summary>
    public CodeDisplayBuilder AutoCloseBrackets(bool autoClose = true)
    {
        Control.AutoCloseBrackets = autoClose;
        return this;
    }

    /// <summary>Renders visible glyphs for spaces and tabs.</summary>
    public CodeDisplayBuilder ShowWhitespace(bool show = true)
    {
        Control.ShowWhitespace = show;
        return this;
    }

    /// <summary>Toggles vertical indentation guide lines.</summary>
    public CodeDisplayBuilder IndentGuides(bool show = true)
    {
        Control.ShowIndentGuides = show;
        return this;
    }

    /// <summary>Draws vertical ruler lines at the given columns.</summary>
    public CodeDisplayBuilder Rulers(params int[] columns)
    {
        Control.Rulers = columns;
        return this;
    }

    /// <summary>Highlights other occurrences of the word under the caret.</summary>
    public CodeDisplayBuilder HighlightOccurrences(bool highlight = true)
    {
        Control.HighlightOccurrences = highlight;
        return this;
    }

    /// <summary>Colors nested bracket pairs by depth.</summary>
    public CodeDisplayBuilder BracketColorization(bool enabled = true)
    {
        Control.BracketColorization = enabled;
        return this;
    }

    /// <summary>Wraps long lines instead of scrolling horizontally.</summary>
    public CodeDisplayBuilder WordWrap(bool wrap = true)
    {
        Control.WordWrap = wrap;
        return this;
    }

    /// <summary>Toggles the minimap overview strip.</summary>
    public CodeDisplayBuilder Minimap(bool show = true)
    {
        Control.ShowMinimap = show;
        return this;
    }

    /// <summary>Registers a provider supplying completion (IntelliSense) items.</summary>
    public CodeDisplayBuilder CompletionProvider(ICompletionProvider provider)
    {
        Control.AddCompletionProvider(provider);
        return this;
    }

    /// <summary>Registers a provider supplying hover tooltips for symbols.</summary>
    public CodeDisplayBuilder HoverProvider(IHoverProvider provider)
    {
        Control.AddHoverProvider(provider);
        return this;
    }

    /// <summary>Registers a provider supplying parameter signature help.</summary>
    public CodeDisplayBuilder SignatureHelpProvider(ISignatureHelpProvider provider)
    {
        Control.AddSignatureHelpProvider(provider);
        return this;
    }

    /// <summary>Sets the diagnostics rendered as squiggles and gutter markers.</summary>
    public CodeDisplayBuilder Diagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        Control.SetDiagnostics(diagnostics);
        return this;
    }

    /// <summary>Registers a provider supplying quick-fix / refactoring code actions.</summary>
    public CodeDisplayBuilder CodeActionProvider(ICodeActionProvider provider)
    {
        Control.AddCodeActionProvider(provider);
        return this;
    }

    /// <summary>Registers a provider resolving symbol-rename edits.</summary>
    public CodeDisplayBuilder RenameProvider(IRenameProvider provider)
    {
        Control.AddRenameProvider(provider);
        return this;
    }

    /// <summary>Registers a provider supplying inline inlay hints (parameter names, types).</summary>
    public CodeDisplayBuilder InlayHintProvider(IInlayHintProvider provider)
    {
        Control.AddInlayHintProvider(provider);
        return this;
    }

    /// <summary>Registers a provider supplying code lens annotations above declarations.</summary>
    public CodeDisplayBuilder CodeLensProvider(ICodeLensProvider provider)
    {
        Control.AddCodeLensProvider(provider);
        return this;
    }

    /// <summary>Sets the baseline text the change gutter diffs against (e.g. last-saved content).</summary>
    public CodeDisplayBuilder Baseline(string text)
    {
        Control.SetBaseline(text);
        return this;
    }

    /// <summary>Pins the enclosing scope headers to the top while scrolling.</summary>
    public CodeDisplayBuilder StickyScroll(bool sticky = true)
    {
        Control.StickyScroll = sticky;
        return this;
    }

    /// <summary>Toggles caret blinking.</summary>
    public CodeDisplayBuilder CaretBlink(bool blink = true)
    {
        Control.CaretBlink = blink;
        return this;
    }
}
