namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Source languages with a built-in syntax tokenizer. <see cref="PlainText"/> applies no
/// highlighting. New languages plug in by adding a value here and an <see cref="ISyntaxTokenizer"/>
/// registered in <see cref="SyntaxTokenizers"/>.
/// </summary>
public enum CodeLanguage
{
    PlainText,
    CSharp,
    JavaScript,
    TypeScript,
    Json,
    Xml,
    Html,
    Sql,
    Python,
    Css,
    Yaml,
    Bash,
}
