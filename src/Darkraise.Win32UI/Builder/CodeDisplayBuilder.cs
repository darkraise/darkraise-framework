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

    public CodeDisplayBuilder Code(string code)
    {
        Control.Code = code;
        return this;
    }

    public CodeDisplayBuilder Language(CodeLanguage language)
    {
        Control.Language = language;
        return this;
    }

    public CodeDisplayBuilder LineNumbers(bool show = true)
    {
        Control.ShowLineNumbers = show;
        return this;
    }

    public CodeDisplayBuilder CopyButton(bool show = true)
    {
        Control.ShowCopyButton = show;
        return this;
    }

    public CodeDisplayBuilder FontSize(float size)
    {
        Control.FontSize = size;
        return this;
    }

    public CodeDisplayBuilder FontFamily(string family)
    {
        Control.FontFamily = family;
        return this;
    }

    public CodeDisplayBuilder TabSize(int size)
    {
        Control.TabSize = size;
        return this;
    }

    public CodeDisplayBuilder Theme(SyntaxTheme theme)
    {
        Control.SyntaxTheme = theme;
        return this;
    }

    public CodeDisplayBuilder ReadOnly(bool readOnly = true)
    {
        Control.ReadOnly = readOnly;
        return this;
    }

    public CodeDisplayBuilder IndentWithSpaces(bool useSpaces = true)
    {
        Control.IndentWithSpaces = useSpaces;
        return this;
    }

    public CodeDisplayBuilder HighlightCurrentLine(bool highlight = true)
    {
        Control.HighlightCurrentLine = highlight;
        return this;
    }

    public CodeDisplayBuilder AutoCloseBrackets(bool autoClose = true)
    {
        Control.AutoCloseBrackets = autoClose;
        return this;
    }

    public CodeDisplayBuilder ShowWhitespace(bool show = true)
    {
        Control.ShowWhitespace = show;
        return this;
    }

    public CodeDisplayBuilder IndentGuides(bool show = true)
    {
        Control.ShowIndentGuides = show;
        return this;
    }

    public CodeDisplayBuilder Rulers(params int[] columns)
    {
        Control.Rulers = columns;
        return this;
    }

    public CodeDisplayBuilder HighlightOccurrences(bool highlight = true)
    {
        Control.HighlightOccurrences = highlight;
        return this;
    }

    public CodeDisplayBuilder BracketColorization(bool enabled = true)
    {
        Control.BracketColorization = enabled;
        return this;
    }

    public CodeDisplayBuilder WordWrap(bool wrap = true)
    {
        Control.WordWrap = wrap;
        return this;
    }

    public CodeDisplayBuilder Minimap(bool show = true)
    {
        Control.ShowMinimap = show;
        return this;
    }

    public CodeDisplayBuilder CompletionProvider(ICompletionProvider provider)
    {
        Control.AddCompletionProvider(provider);
        return this;
    }

    public CodeDisplayBuilder HoverProvider(IHoverProvider provider)
    {
        Control.AddHoverProvider(provider);
        return this;
    }

    public CodeDisplayBuilder SignatureHelpProvider(ISignatureHelpProvider provider)
    {
        Control.AddSignatureHelpProvider(provider);
        return this;
    }

    public CodeDisplayBuilder Diagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        Control.SetDiagnostics(diagnostics);
        return this;
    }

    public CodeDisplayBuilder CodeActionProvider(ICodeActionProvider provider)
    {
        Control.AddCodeActionProvider(provider);
        return this;
    }

    public CodeDisplayBuilder RenameProvider(IRenameProvider provider)
    {
        Control.AddRenameProvider(provider);
        return this;
    }

    public CodeDisplayBuilder InlayHintProvider(IInlayHintProvider provider)
    {
        Control.AddInlayHintProvider(provider);
        return this;
    }

    public CodeDisplayBuilder CodeLensProvider(ICodeLensProvider provider)
    {
        Control.AddCodeLensProvider(provider);
        return this;
    }

    public CodeDisplayBuilder Baseline(string text)
    {
        Control.SetBaseline(text);
        return this;
    }

    public CodeDisplayBuilder StickyScroll(bool sticky = true)
    {
        Control.StickyScroll = sticky;
        return this;
    }

    public CodeDisplayBuilder CaretBlink(bool blink = true)
    {
        Control.CaretBlink = blink;
        return this;
    }
}
