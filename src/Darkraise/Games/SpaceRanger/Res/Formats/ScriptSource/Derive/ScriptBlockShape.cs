namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

/// <summary>
/// The inverse of the two shaping rules <see cref="ScriptCodeEmitter"/> applies to a statement:
/// <c>Prefix</c> puts <c>level</c> on every line — blank ones included — and appends one CRLF, and
/// <c>StatementText</c> appends a semicolon unless the trimmed text already ends with one or with a
/// closing brace.
/// </summary>
public static class ScriptBlockShape
{
    /// <summary>What a <c>Top</c> node's <c>Code</c> must hold for the emitter to produce
    /// <paramref name="emitted"/> at <paramref name="level"/>, or null when it cannot: a line that does
    /// not start with the level did not come from this shape, and guessing would silently move the
    /// code.</summary>
    public static string? Deindent(string emitted, string level)
    {
        ArgumentNullException.ThrowIfNull(emitted);
        ArgumentNullException.ThrowIfNull(level);

        if (!emitted.EndsWith("\r\n", StringComparison.Ordinal))
            return null;

        var lines = emitted[..^2].Split("\r\n");
        if (lines.Any(line => !line.StartsWith(level, StringComparison.Ordinal)))
            return null;

        return string.Join("\r\n", lines.Select(line => line[level.Length..]));
    }

    /// <summary>Exactly what the emitter does, so a caller can verify its own inverse rather than trust
    /// it.</summary>
    public static string Reindent(string code, string level)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(level);

        string trimmed = code.TrimEnd();
        string terminated = trimmed.EndsWith(';') || trimmed.EndsWith('}') ? code : code + ";";
        return string.Join("\r\n", terminated.Split("\r\n").Select(line => level + line)) + "\r\n";
    }

    /// <summary>Restores the line ending <c>ScriptCompiler.FinalizeSpan</c> trimmed. Only a
    /// DialogMsgCode span keeps its final LF; every other kind is stored ending in a bare CR.</summary>
    public static string Unfinalize(string stored, string kind) =>
        kind != "DialogMsgCode" && stored.EndsWith('\r') ? stored + "\n" : stored;

    /// <summary>The inverse of <see cref="ScriptCodeEmitter.ToCodeText"/>.</summary>
    public static string FromCodeText(string value) =>
        value.Replace("<br>", "\r\n").Replace("~quot~", "\"").Replace("~apostrophe~", "'");
}
