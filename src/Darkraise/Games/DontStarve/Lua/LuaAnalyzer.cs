namespace Darkraise.Games.DontStarve.Lua;

/// <summary>One file's analysis: its functions with their summaries and bindings, its classes, globals, module
/// export, factory call sites and vocabularies. Lines is the text it was made from, which the editor uses to map a
/// caret back through edits made since.</summary>
public sealed class LuaFileAnalysis
{
    internal LuaFileAnalysis(
        string modulePath,
        int errorCount,
        List<string> modImports,
        string[] lines,
        FunctionValue main,
        List<FunctionValue> functions,
        Dictionary<string, LuaValue> globals,
        List<ClassValue> classes,
        List<CallSite> callSites,
        LuaHarvest harvest,
        List<TopLevelMark> topLevel
    )
    {
        TopLevel = topLevel;
        ModulePath = modulePath;
        ErrorCount = errorCount;
        ModImports = modImports;
        Lines = lines;
        Main = main;
        Functions = functions;
        Globals = globals;
        Classes = classes;
        CallSites = callSites;
        Harvest = harvest;
    }

    public string ModulePath { get; }

    /// <summary>How many ErrorStatement nodes the parse produced.</summary>
    public int ErrorCount { get; }

    /// <summary>The literal arguments of the file's modimport(...) calls, as written.</summary>
    public IReadOnlyList<string> ModImports { get; }

    internal string[] Lines { get; }

    internal FunctionValue Main { get; }

    /// <summary>Every function in the file except the chunk itself, in definition order.</summary>
    internal List<FunctionValue> Functions { get; }

    internal Dictionary<string, LuaValue> Globals { get; }

    internal List<ClassValue> Classes { get; }

    internal LuaValue Export => Main.Returns;

    internal List<CallSite> CallSites { get; }

    internal LuaHarvest Harvest { get; }

    /// <summary>The chunk's scope after each top-level statement, in order; empty for a corpus analysis.</summary>
    internal List<TopLevelMark> TopLevel { get; }
}

public static class LuaAnalyzer
{
    public static LuaFileAnalysis Analyze(string text, string modulePath) => Analyze(text, modulePath, keepScopes: true);

    /// <summary>The analysis of an already parsed text, walking its tree without parsing again.</summary>
    public static LuaFileAnalysis Analyze(LuaParsedText parsed, string modulePath)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(modulePath);
        var walker = new LuaFileWalker(modulePath, parsed.Chunk.Comments, keepScopes: true);
        return walker.Run(parsed.Chunk, parsed.Lines);
    }

    /// <summary>The level of the long comment or long string <paramref name="text"/> ends inside, or -1. Hosts use it to
    /// fill <see cref="DstEditorRequest.OpenLongBracketLevelAbove"/>; the lexer itself is internal.</summary>
    public static int OpenLongBracketLevel(string text) => LuaLexer.OpenLongBracketLevel(text);

    /// <summary><paramref name="keepScopes"/> false drops what only the editor needs (definition scopes and the
    /// text's lines), which keeps a whole-corpus build small.</summary>
    internal static LuaFileAnalysis Analyze(string text, string modulePath, bool keepScopes)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(modulePath);
        var chunk = LuaParser.Parse(text);
        var walker = new LuaFileWalker(modulePath, chunk.Comments, keepScopes);
        return walker.Run(chunk, keepScopes ? SplitLines(text) : []);
    }

    internal static string[] SplitLines(string text)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].EndsWith('\r'))
                lines[i] = lines[i][..^1];
        }
        return lines;
    }
}
