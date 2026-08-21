namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System.Collections.Generic;

/// <summary>The two files a build produces, plus everything it could not resolve.</summary>
public sealed class ScriptCompileResult
{
    /// <summary>The compiled <c>.scr</c> bytes.</summary>
    public required byte[] Script { get; init; }

    /// <summary>The localization table, in the order it must be written to the <c>.txt</c> beside
    /// the script. See <see cref="ScriptCompiler"/> for why that order is not first-encounter
    /// order.</summary>
    public required IReadOnlyList<ScriptTextEntry> Text { get; init; }

    /// <summary>References the document could not resolve and values that could not be parsed. A
    /// compile still produces bytes when this is non-empty, because a desynchronised stream is
    /// worse than a wrong field: the placeholder keeps every later record readable.</summary>
    public required IReadOnlyList<string> Diagnostics { get; init; }
}
