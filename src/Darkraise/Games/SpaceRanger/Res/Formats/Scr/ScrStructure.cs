namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

using System.Collections.Generic;

/// <summary>One jump link out of a star. <see cref="EndStar"/> is an INDEX into the script's star
/// list, not a name, so it breaks under any renumbering of stars.</summary>
public sealed record ScrStarLink(int EndStar, int DistanceMin, int DistanceMax, bool IsHole);

/// <summary><see cref="Dialog"/> is name-keyed and resolves first-match.</summary>
public sealed record ScrPlanet(
    string Name,
    uint Race,
    uint Owner,
    uint Economy,
    uint Government,
    int RangeMin,
    int RangeMax,
    string Dialog
);

/// <summary>A ship carries no name of its own: it is addressed only through the star that holds it.
/// <see cref="Status"/> is the six trader/warrior/pirate min-max values in written order.</summary>
public sealed record ScrShip(
    int Count,
    uint Owner,
    uint Type,
    bool IsPlayer,
    int SpeedMin,
    int SpeedMax,
    int Weapon,
    int CargoHook,
    int EmptySpace,
    IReadOnlyList<int> Status,
    float StrengthMin,
    float StrengthMax,
    string Ruins
);

public sealed record ScrStar(
    string Name,
    int Constellation,
    bool NoKling,
    bool NoComeKling,
    IReadOnlyList<ScrStarLink> Links,
    IReadOnlyList<ScrPlanet> Planets,
    IReadOnlyList<ScrShip> Ships
);

/// <summary>
/// Which of these fields the stream carries depends on <see cref="Type"/>, not on the file version:
/// FREE=0, NEAR_PLANET=1, IN_PLANET=2, TO_STAR=3, NEAR_ITEM=4, FROM_SHIP=5, and a sixth value that
/// names two script VARIABLES holding coordinates instead of naming an object. A field the type does
/// not carry is left at its default rather than invented.
/// </summary>
public sealed record ScrPlace(
    string Name,
    string Star,
    uint Type,
    string Object,
    string ObjectY,
    float Angle,
    float Distance,
    int Radius
);

/// <summary><see cref="Container"/> is the name of the place, group or planet holding the item —
/// the binary stores one name field for all three.</summary>
public sealed record ScrItem(
    string Name,
    string Container,
    int Kind,
    int Type,
    int Size,
    int Level,
    int Radius,
    int Owner,
    string Useless
);

/// <summary>
/// A declared local, in the shape <see cref="ScriptSource.ScriptSourceDocument"/> stores it:
/// <see cref="ScrLocalVar.Init"/> is the compiler's own <c>Init</c> payload text, so a derived TVar recompiles to
/// these exact bytes.
/// <para/>
/// Deliberately NOT <see cref="ScrVar"/>, and deliberately not read through <c>ScrReader.ReadVar</c>.
/// That reader REFUSES an array whose elements carry data outright. The tail walk used to tolerate one
/// by skipping it, which silently dropped the payload on the eventual rewrite —
/// Mod_ArtiDesignDepartment.scr and Mod_ShuWarriors.scr both ship such an array and both came back
/// short. The elements are retained here instead.
/// </summary>
/// <para/>
/// <see cref="Value"/> is empty for <see cref="ScrVarType.Unknown"/> and, for a NESTED array, holds
/// only the element count — its own elements are sized but not retained, so a document carrying one
/// cannot be rewritten faithfully and the deriver says so rather than the walk refusing the file.
public sealed record ScrArrayElement(string Name, ScrVarType Type, string Value);

/// <summary>One local variable as the tail stores it.</summary>
public sealed record ScrLocalVar(string Name, ScrVarType Type, string Init)
{
    /// <summary>An array's stored elements. Empty for every other variable class.</summary>
    public IReadOnlyList<ScrArrayElement> Elements { get; init; } = [];
}

/// <summary><see cref="State"/> is an INDEX into the script's state list; <see cref="Planet"/> and
/// <see cref="Dialog"/> are names resolved first-match. Two reference forms in one record is why
/// renumbering and renaming both corrupt a script while leaving it structurally valid.</summary>
public sealed record ScrGroup(
    string Name,
    string Planet,
    int State,
    uint Owner,
    uint Type,
    int CountMin,
    int CountMax,
    int SpeedMin,
    int SpeedMax,
    int Weapon,
    int CargoHook,
    int EmptySpace,
    bool AddPlayer,
    IReadOnlyList<int> Status,
    int SearchDistance,
    string Dialog,
    float StrengthMin,
    float StrengthMax,
    string Ruins
);

/// <summary>Both ends are INDEXES into the script's group list.</summary>
public sealed record ScrGroupLink(int Begin, int End, int Relation1, int Relation2, float WarWeightMin, float WarWeightMax);

/// <summary><see cref="OutMessage"/> and <see cref="InMessage"/> are overloaded: empty, the name of a
/// dialog to open, or a raw engine hook. Nothing distinguishes the last two but a lookup against the
/// script's dialog names, which is why they must not be promoted to a code editor uniformly.</summary>
public sealed record ScrState(
    string Name,
    uint Move,
    string MoveObject,
    IReadOnlyList<string> Attacks,
    string TakeItem,
    bool TakeAll,
    string OutMessage,
    string InMessage,
    string Ether,
    ScrCodeSpan Code
);

public sealed record ScrDialog(string Name, ScrCodeSpan Code);

/// <summary><see cref="Command"/> is the record's stored name. The message's own display text is not
/// a field: it opens <see cref="Code"/> as a DText call.</summary>
public sealed record ScrDialogMsg(string Command, ScrCodeSpan Code);

/// <summary><see cref="Line"/> is the synthesized DAnswer statement, stored ahead of the code span
/// and carrying no terminator of its own.</summary>
public sealed record ScrDialogAnswer(string Command, string Line, ScrCodeSpan Code);

/// <summary>
/// Everything <see cref="ScrTailScanner"/>'s walk reads, rather than only the code spans it used to
/// return. One walk produces both, so the record layout can never drift from the layout that locates
/// the spans.
/// </summary>
public sealed class ScrStructure
{
    public required IReadOnlyList<ScrCodeSpan> Spans { get; init; }

    /// <summary>A scalar in the stream, not a count — nothing follows it per constellation.</summary>
    public required int Constellations { get; init; }

    /// <summary>Non-global TVars first, then every star, planet, place, item, group and dialog name
    /// the compiler declares while writing its records — one flat table, in that order.</summary>
    public required IReadOnlyList<ScrLocalVar> LocalVars { get; init; }

    public required IReadOnlyList<ScrStar> Stars { get; init; }

    public required IReadOnlyList<ScrPlace> Places { get; init; }

    public required IReadOnlyList<ScrItem> Items { get; init; }

    public required IReadOnlyList<ScrGroup> Groups { get; init; }

    public required IReadOnlyList<ScrGroupLink> GroupLinks { get; init; }

    public required IReadOnlyList<ScrState> States { get; init; }

    public required IReadOnlyList<ScrDialog> Dialogs { get; init; }

    public required IReadOnlyList<ScrDialogMsg> Messages { get; init; }

    public required IReadOnlyList<ScrDialogAnswer> Answers { get; init; }
}
