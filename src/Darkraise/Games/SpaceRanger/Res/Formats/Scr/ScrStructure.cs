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
/// <see cref="Init"/> is the compiler's own <c>Init</c> payload text, so a derived TVar recompiles to
/// these exact bytes.
/// <para/>
/// Deliberately NOT <see cref="ScrVar"/>, and deliberately not read through <c>ScrReader.ReadVar</c>.
/// That reader REFUSES an array whose elements carry data — it has nowhere to put them and will not
/// silently drop them — while the tail walk has always tolerated one, because it only advances a
/// cursor. Mod_ArtiDesignDepartment.scr ships such an array, so reusing the strict reader here would
/// throw on a file whose spans currently locate perfectly.
/// </summary>
public sealed record ScrLocalVar(string Name, ScrVarType Type, string Init);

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
}
