namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;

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
}
