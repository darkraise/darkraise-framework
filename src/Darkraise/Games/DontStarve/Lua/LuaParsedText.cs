namespace Darkraise.Games.DontStarve.Lua;

/// <summary>One parse of a Lua text, shared by the analysis, the outline and the checks so that a background pass
/// parses once. Lines are the text's lines without their line breaks.</summary>
public sealed class LuaParsedText
{
    private LuaParsedText(string text, string[] lines, LuaChunk chunk)
    {
        Text = text;
        Lines = lines;
        Chunk = chunk;
    }

    public string Text { get; }

    public int LineCount => Lines.Length;

    internal string[] Lines { get; }

    internal LuaChunk Chunk { get; }

    public static LuaParsedText Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new LuaParsedText(text, LuaAnalyzer.SplitLines(text), LuaParser.Parse(text));
    }
}
