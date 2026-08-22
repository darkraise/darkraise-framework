namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Edit;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The independent namespaces a script name resolves in — three, not one per class.
/// <para/>
/// <see cref="Symbols"/> is the script's local symbol table: <see cref="Compile.ScriptCompiler"/>
/// declares star, planet, place, item, group and dialog names into one <c>locals</c> list, and that
/// same list receives every non-global <c>TVar</c> before being emitted as a single table. Two of
/// those classes sharing a name would emit two identically-named entries.
/// </summary>
public enum ScriptNameDomain
{
    Symbols,
    Globals,
    States,
}

public sealed record ScriptNameConflict(ScriptNameDomain Domain, string Name, IReadOnlyList<int> Ids);

/// <summary>
/// Name integrity, per resolution domain.
/// <para/>
/// <c>TDialogAnswer</c> is deliberately in no domain: its names are commands and duplicate on
/// purpose — "restart" appears 649 times across 87 of the 213 corpus sources — so a gate over them
/// would refuse nearly every real edit. <c>TDialogMsg</c>, <c>TStarShip</c> and the three code
/// classes are in none either, because nothing resolves them by name at all and a ship carries no
/// name field.
/// </summary>
public static class ScriptNames
{
    private static readonly HashSet<string> SymbolTypes = new(StringComparer.Ordinal)
    {
        "TStar",
        "TPlanet",
        "TPlace",
        "TItem",
        "TGroup",
        "TDialog",
    };

    /// <summary>
    /// Which namespace this object's name lives in, or null when nothing resolves it by name. Takes
    /// the OBJECT rather than the type: a variable's domain depends on its own <c>Global</c> field,
    /// because globals are written to the header and locals to the symbol table.
    /// </summary>
    public static ScriptNameDomain? DomainFor(ScriptObject node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node.Type == "TState")
        {
            return ScriptNameDomain.States;
        }

        if (node.Type == "TVar")
        {
            return ScriptPayload.Bool(node.Payload, "Global") ? ScriptNameDomain.Globals : ScriptNameDomain.Symbols;
        }

        return SymbolTypes.Contains(node.Type) ? ScriptNameDomain.Symbols : null;
    }

    /// <summary>
    /// Every name that resolves to more than one object inside its own domain. Empty names are
    /// skipped: an unnamed object is not a duplicate, and most code nodes are unnamed.
    /// </summary>
    public static IReadOnlyList<ScriptNameConflict> Conflicts(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return document
            .Objects.Where(o => o.Name.Length > 0 && DomainFor(o) is not null)
            .GroupBy(o => (Domain: DomainFor(o)!.Value, o.Name))
            .Where(g => g.Count() > 1)
            .Select(g => new ScriptNameConflict(g.Key.Domain, g.Key.Name, g.Select(o => o.Id).ToList()))
            .ToList();
    }

    /// <summary>
    /// Domains that already contain a conflict, and are therefore locked for structural edits. Ten
    /// corpus files open with duplicate state names; the spec's rule is that such a file is marked
    /// and its affected list locked rather than refused outright, so the rest of the document stays
    /// editable.
    /// </summary>
    public static IReadOnlySet<ScriptNameDomain> LockedDomains(ScriptSourceDocument document) =>
        Conflicts(document).Select(c => c.Domain).ToHashSet();

    /// <summary>
    /// The conflict a rename would create, or null when it is safe. Returning the conflict rather
    /// than a bool is what lets a refusal name the offending object, which the spec's invariant
    /// requires.
    /// </summary>
    public static ScriptNameConflict? WouldConflict(ScriptSourceDocument document, ScriptObject subject, string proposedName)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(subject);

        if (string.IsNullOrEmpty(proposedName) || DomainFor(subject) is not { } domain)
        {
            return null;
        }

        var clashes = document
            .Objects.Where(o =>
                o.Id != subject.Id && DomainFor(o) == domain && string.Equals(o.Name, proposedName, StringComparison.Ordinal)
            )
            .Select(o => o.Id)
            .ToList();

        return clashes.Count == 0 ? null : new ScriptNameConflict(domain, proposedName, clashes);
    }
}
