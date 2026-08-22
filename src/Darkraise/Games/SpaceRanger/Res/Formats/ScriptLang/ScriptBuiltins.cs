namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// One script-visible builtin. <see cref="MinArity"/> and <see cref="MaxArity"/> are both -1 when the
/// Pascal body carries no <c>High(av)</c> guard at all — 64 of the 647 — which means "unknown",
/// never "takes none". A body with only upper-bound guards records a minimum of 0, because nothing
/// in it raises on too few arguments.
/// </summary>
public sealed record ScriptBuiltin(string Name, int MinArity, int MaxArity)
{
    public bool ArityKnown => MinArity >= 0;

    public bool ArityIsFixed => MinArity >= 0 && MinArity == MaxArity;
}

/// <summary>
/// The 647 builtins RScript's runtime registers, extracted from <c>aScriptFun.pas</c>'s
/// <c>va.Add(..., vtExternFun)</c> table. This supersedes RScript's own <c>CFG.TXT</c>, whose
/// Function section holds 65 entries and misses almost everything real scripts call.
/// <para/>
/// It is NOT the whole language: <c>va.AddStdFunction</c> registers EC_Expression's standard library,
/// and that unit is not in the reference tree. A name missing from here is therefore unrecognised,
/// not wrong, and no consumer may report absence as an error.
/// </summary>
public static class ScriptBuiltins
{
    private static readonly Dictionary<string, ScriptBuiltin> Index = BuildIndex();

    public static IReadOnlyList<ScriptBuiltin> All => ScriptBuiltinTable.Entries;

    public static IReadOnlyDictionary<string, ScriptBuiltin> ByName => Index;

    /// <summary>
    /// Look a builtin up by name. Case-insensitive: the corpus spells every call exactly as
    /// registered, and no two of the 647 names collide under case folding (measured), so being
    /// forgiving here costs nothing and helps a modder who typed <c>changestate</c>.
    /// </summary>
    public static ScriptBuiltin? Find(string name) =>
        name is not null && Index.TryGetValue(name, out var builtin) ? builtin : null;

    /// <summary>The arity as a completion detail line. Presentation only: validating a call's
    /// argument count needs paren- and string-aware argument scanning the language layer does not
    /// offer, and belongs with the expression builder.</summary>
    public static string ArityText(ScriptBuiltin builtin)
    {
        ArgumentNullException.ThrowIfNull(builtin);
        if (!builtin.ArityKnown)
        {
            return "arity unknown";
        }

        if (!builtin.ArityIsFixed)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{builtin.MinArity}-{builtin.MaxArity} arguments");
        }

        return builtin.MinArity == 1
            ? "1 argument"
            : string.Create(CultureInfo.InvariantCulture, $"{builtin.MinArity} arguments");
    }

    private static Dictionary<string, ScriptBuiltin> BuildIndex()
    {
        var index = new Dictionary<string, ScriptBuiltin>(ScriptBuiltinTable.Entries.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var builtin in ScriptBuiltinTable.Entries)
        {
            index[builtin.Name] = builtin;
        }

        return index;
    }
}
