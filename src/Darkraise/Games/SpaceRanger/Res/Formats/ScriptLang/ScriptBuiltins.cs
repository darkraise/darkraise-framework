namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>One parameter of a <see cref="ScriptBuiltin"/>. <see cref="Type"/> is RScript's own
/// notation — an alternation such as <c>&lt;Ship,Place,Star,Planet&gt;</c> or a primitive like
/// <c>int</c> — and is null for a parameter only the Russian reference list describes.</summary>
public sealed record ScriptBuiltinParameter(
    string Name,
    string? Type,
    string? DescriptionEn,
    string? DescriptionRu,
    bool Optional
);

/// <summary>
/// One script-visible builtin. <see cref="MinArity"/> and <see cref="MaxArity"/> are both -1 when the
/// Pascal body carries no <c>High(av)</c> guard at all and indexes no argument slot — 53 of the
/// 645 — which means "unknown",
/// never "takes none". A body with only upper-bound guards records a minimum of 0, because nothing
/// in it raises on too few arguments.
/// <para/>
/// The metadata members are filled by <c>tools/extract-script-builtins.py</c> from RScript's
/// reference sources and are all optional: a builtin neither reference documents keeps them null.
/// <see cref="DescriptionEn"/> is a machine translation until an owner review flips
/// <see cref="EnglishVerified"/>, so a consumer may show it but must not treat it as authoritative.
/// </summary>
public sealed record ScriptBuiltin(string Name, int MinArity, int MaxArity)
{
    public bool ArityKnown => MinArity >= 0;

    public bool ArityIsFixed => MinArity >= 0 && MinArity == MaxArity;

    /// <summary>RScript's declared return type (<c>int</c>, <c>str</c>, <c>dword</c>, <c>boolean</c>), or null for a
    /// void builtin and for every builtin cfg.txt does not list.</summary>
    public string? ReturnType { get; init; }

    public IReadOnlyList<ScriptBuiltinParameter> Parameters { get; init; } = [];

    public string? DescriptionEn { get; init; }

    public string? DescriptionRu { get; init; }

    /// <summary>False while <see cref="DescriptionEn"/> is still the committed machine translation.</summary>
    public bool EnglishVerified { get; init; }

    /// <summary>
    /// The builtin as one line, e.g. <c>int Dist(&lt;Ship,Place,Star,Planet&gt; a, &lt;Ship,Place,Star,Planet&gt; b)</c>.
    /// Optional parameters are bracketed. Recomputed per read rather than cached: the table is built
    /// once at type load and read a handful of times per keystroke, so the string costs less than the
    /// mutable state would. Note that two builtins with equal metadata are NOT equal records anyway —
    /// <see cref="Parameters"/> is an interface reference and the generated equality compares it by
    /// identity — so nothing here may lean on record equality.
    /// </summary>
    public string Signature
    {
        get
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrEmpty(ReturnType))
            {
                builder.Append(ReturnType).Append(' ');
            }

            builder.Append(Name).Append('(');
            for (int i = 0; i < Parameters.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                var parameter = Parameters[i];
                if (parameter.Optional)
                {
                    builder.Append('[');
                }

                if (!string.IsNullOrEmpty(parameter.Type))
                {
                    builder.Append(parameter.Type).Append(' ');
                }

                builder.Append(parameter.Name);
                if (parameter.Optional)
                {
                    builder.Append(']');
                }
            }

            return builder.Append(')').ToString();
        }
    }
}

/// <summary>
/// The 645 builtins RScript's runtime registers, extracted from <c>aScriptFun.pas</c>'s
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
    /// registered, and no two of the 645 names collide under case folding (measured), so being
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
