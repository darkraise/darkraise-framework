namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>How a payload field is edited. The kind is about MEANING, not storage: several integer
/// fields are stored as JSON strings and several float fields as strings with either decimal
/// separator, and <see cref="ScriptPayload"/> already absorbs that.</summary>
public enum ScriptFieldKind
{
    Text,
    Int,
    Float,
    Bool,
    Enum,

    /// <summary>A statement list — a Top's Code.</summary>
    Lines,

    /// <summary>A bare condition whose body is the node's linked children — a Tif's or Twhile's Code.</summary>
    Condition,

    /// <summary>An id-keyed reference to another object, or -1 for none.</summary>
    ObjectRef,

    /// <summary>Either a dialog name or generated code. TState.OnTalk and OnActCode; the compiler
    /// decides by whether the value matches a dialog name.</summary>
    DialogNameOrCode,

    /// <summary>TState.Attack.Items — an array of bags whose "Target.N" entries are object ids.</summary>
    AttackTargets,

    /// <summary>An integer enumeration. The stored value is the integer; <see cref="ScriptField.Choices"/>
    /// names them.</summary>
    Choice,

    /// <summary>A bitmask whose bit 0 is a "Use" flag. <see cref="ScriptField.Bits"/> names the rest by
    /// 1-based bit index; a bit with no entry is preserved and shown as its number.</summary>
    Flags,

    /// <summary>An open sysname set — text storage, free text allowed, with
    /// <see cref="ScriptField.Category"/> naming the catalog that suggests values.</summary>
    Catalog,

    /// <summary>Authored text a modder writes at length — a dialog message, an ether message. Text
    /// storage exactly as <see cref="Text"/>; the editor is a code buffer so completion can offer the
    /// document's own objects, and line breaks are stored CRLF the way the 2004 TRichEdit wrote them.</summary>
    Prose,
}

/// <summary>
/// One named value of a <see cref="ScriptFieldKind.Choice"/> field, or one bit of a
/// <see cref="ScriptFieldKind.Flags"/> field. <paramref name="Value"/> is the stored integer for a
/// choice and the 1-BASED BIT INDEX for a flag. <paramref name="Key"/> is the stable identifier the
/// game's own data uses; the two labels are what a person reads, and <paramref name="Icon"/> is an
/// atlas key or null.
/// </summary>
public sealed record ScriptChoice(int Value, string Key, string LabelEn, string? LabelRu, string? Icon);

/// <summary>
/// One editable payload field.
/// <para/>
/// <see cref="PresentWhen"/> and <see cref="PresentWhenValues"/> express a variant payload: the field
/// exists only when the named sibling holds one of the listed values. Two shapes in the corpus need
/// it — <c>TState.MoveObj</c> by <c>Move</c>, and the whole of <c>TPlace</c> by <c>Place.Type</c> —
/// and both mirror branches in <see cref="Compile.ScriptCompiler"/>, so a field the schema shows but
/// the compiler will not write is a bug in one of the two.
/// </summary>
public sealed record ScriptField(string Key, string Label, ScriptFieldKind Kind)
{
    /// <summary>Allowed values for <see cref="ScriptFieldKind.Enum"/>, in storage spelling.</summary>
    public IReadOnlyList<string>? Options { get; init; }

    /// <summary>For <see cref="ScriptFieldKind.ObjectRef"/>, the object <c>Type</c> the reference may
    /// point at. Null means any object.</summary>
    public string? RefType { get; init; }

    public string? PresentWhen { get; init; }

    public IReadOnlyList<int>? PresentWhenValues { get; init; }

    /// <summary>The sibling field whose value decides how this value is interpreted. Only
    /// <c>TVar.Init</c> uses it, and only for validation: the stored shape is a string whatever the
    /// declared type says, in all 5,435 corpus variables.</summary>
    public string? TypedBy { get; init; }

    /// <summary>Named values for <see cref="ScriptFieldKind.Choice"/>. Null when
    /// <see cref="ChoicesBy"/> supplies the table instead.</summary>
    public IReadOnlyList<ScriptChoice>? Choices { get; init; }

    /// <summary>Named bits for <see cref="ScriptFieldKind.Flags"/>, by 1-based index. Bit 0 is the
    /// Use flag and is never listed.</summary>
    public IReadOnlyList<ScriptChoice>? Bits { get; init; }

    /// <summary>The catalog a <see cref="ScriptFieldKind.Catalog"/> field draws suggestions from —
    /// <c>useless</c>, <c>hull</c>, <c>micromodule</c>, <c>artefact</c> or <c>goods</c>.</summary>
    public string? Category { get; init; }

    /// <summary>The sibling field whose value selects this field's option table out of
    /// <see cref="ChoicesBy"/>. Only <c>TItem.Item.Type</c> uses it, keyed on <c>Class</c>.</summary>
    public string? OptionsBy { get; init; }

    /// <summary>One option table per value of the <see cref="OptionsBy"/> sibling.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>>? ChoicesBy { get; init; }

    /// <summary>
    /// For an <see cref="ScriptFieldKind.ObjectRef"/>, the object <c>Type</c> the reference may point
    /// at per value of the <see cref="PresentWhen"/> sibling — the original forms fill the target list
    /// from the movement kind or the place type rather than offering every object. A value with no
    /// entry falls back to <see cref="RefType"/>, and null there means any object.
    /// </summary>
    public IReadOnlyDictionary<int, string>? RefTypeBy { get; init; }

    /// <summary>A heading the editor groups this field under. Presence is still
    /// <see cref="PresentWhen"/>; a section is only layout.</summary>
    public string? Section { get; init; }

    /// <summary>The sibling key this field renders beside as one "A to B" row. Set on the Min field
    /// only; the named Max field is consumed by that row and emits none of its own. Declared rather
    /// than inferred from the spelling, so a later field ending in "Min" is never paired by accident.</summary>
    public string? PairWith { get; init; }

    /// <summary>Shown but never typed. The dialog ordinals are maintained by insertion and deletion.</summary>
    public bool ReadOnly { get; init; }
}

public sealed record ScriptTypeSchema(string Type, IReadOnlyList<ScriptField> Fields);

/// <summary>
/// The editable shape of every object and link class. Measured over all 213 authored sources rather
/// than inferred from the 2004 Delphi field names, several of which do not appear in any file.
/// </summary>
public static class ScriptSchema
{
    private static readonly string[] CodeTypes = ["Global", "Init", "Turn", "DialogBegin"];
    private static readonly string[] VarTypes = ["Int", "Dword", "Str", "Float", "Array", "Unknown"];

    /// <summary>Groups the message slots' two code payloads and their ordinal. Naming what carries
    /// them is what tells a modder why the Message box beside them can be empty.</summary>
    private const string ReadOnlySection = "Read-only · carried by the binary";

    /// <summary>The catalog category that suggests the document's own variables by name, for a
    /// text field the game reads as a number or as a variable holding one.</summary>
    public const string VariableCategory = "variable";

    /// <summary>Ship statuses: six integer fields that repeat verbatim on TGroup and TStarShip.</summary>
    private static IEnumerable<ScriptField> Statuses() =>
        [
            // The Min field's label names the PAIR, because the row it renders holds both halves. The
            // Max label is never painted but stays descriptive for anything reading the schema directly.
            new("StatusTraderMin", "Trader", ScriptFieldKind.Int) { Section = "Status", PairWith = "StatusTraderMax" },
            new("StatusTraderMax", "Trader status max", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusWarriorMin", "Warrior", ScriptFieldKind.Int) { Section = "Status", PairWith = "StatusWarriorMax" },
            new("StatusWarriorMax", "Warrior status max", ScriptFieldKind.Int) { Section = "Status" },
            new("StatusPirateMin", "Pirate", ScriptFieldKind.Int) { Section = "Status", PairWith = "StatusPirateMax" },
            new("StatusPirateMax", "Pirate status max", ScriptFieldKind.Int) { Section = "Status" },
        ];

    private static ScriptTypeSchema Code(string type, ScriptFieldKind codeKind) =>
        new(
            type,
            [
                new("Code.Type", "Section", ScriptFieldKind.Enum) { Options = CodeTypes },
                new("Code", codeKind == ScriptFieldKind.Condition ? "Condition" : "Code", codeKind),
                new("Total.Lines", "Lines", ScriptFieldKind.Int) { ReadOnly = true },
            ]
        );

    /// <summary>What a place's Obj1 may point at, per place type. Form_Place.pas:261-310.</summary>
    private static readonly Dictionary<int, string> PlaceObjectTypes = new()
    {
        [1] = "TPlanet",
        [2] = "TPlanet",
        [3] = "TStar",
        [4] = "TItem",
        [5] = "TGroup",
    };

    public static IReadOnlyList<ScriptTypeSchema> ObjectTypes { get; } =
    [
        Code("Top", ScriptFieldKind.Lines),
        Code("Tif", ScriptFieldKind.Condition),
        Code("Twhile", ScriptFieldKind.Condition),
        new(
            "TVar",
            [
                new("Var.Type", "Type", ScriptFieldKind.Enum) { Options = VarTypes },
                new("Init", "Initial value", ScriptFieldKind.Text) { TypedBy = "Var.Type" },
                new("Global", "Global", ScriptFieldKind.Bool),
            ]
        ),
        new("TDialog", []),
        // Msg.Code and Msg.Args are the message slot's two code payloads, and both are read-only:
        // they are expressions the binary carries verbatim, not text this editor owns. Msg.Code in
        // particular is emitted INSTEAD of the quoted literal, so describing it is what tells the
        // modder why the Message box beside it is empty.
        new(
            "TDialogMsg",
            [
                new("Msg", "Message", ScriptFieldKind.Prose),
                new("Msg.Code", "Message code", ScriptFieldKind.Text) { ReadOnly = true, Section = ReadOnlySection },
                new("Msg.Args", "Message arguments", ScriptFieldKind.Text) { ReadOnly = true, Section = ReadOnlySection },
                new("DMsg.Num", "Ordinal", ScriptFieldKind.Int) { ReadOnly = true, Section = ReadOnlySection },
            ]
        ),
        new(
            "TDialogAnswer",
            [
                new("Msg", "Answer", ScriptFieldKind.Prose),
                new("Msg.Code", "Answer code", ScriptFieldKind.Text) { ReadOnly = true, Section = ReadOnlySection },
                new("Msg.Args", "Answer arguments", ScriptFieldKind.Text) { ReadOnly = true, Section = ReadOnlySection },
                new("AMsg.Num", "Ordinal", ScriptFieldKind.Int) { ReadOnly = true, Section = ReadOnlySection },
            ]
        ),
        new(
            "TState",
            [
                new("Move", "Movement", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Move, Section = "Movement" },
                // NONE (0) and FREE (5) carry no target; every other movement kind names one, and each
                // names a different KIND of one — Form_State.pas:304-401 fills the list from a
                // different class per movement.
                new("MoveObj", "Movement target", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Move",
                    PresentWhenValues = [1, 2, 3, 4],
                    RefTypeBy = new Dictionary<int, string>
                    {
                        [1] = "TPlace",
                        [2] = "TGroup",
                        [3] = "TStar",
                        [4] = "TPlanet",
                    },
                    Section = "Movement",
                },
                // The list leads its own read-only count.
                new("Attack.Items", "Attack targets", ScriptFieldKind.AttackTargets) { Section = "Combat" },
                new("Attack.Count", "Attack count", ScriptFieldKind.Int) { ReadOnly = true, Section = "Combat" },
                new("TakeItem", "Take item", ScriptFieldKind.ObjectRef) { RefType = "TItem", Section = "Combat" },
                new("TakeAllItem", "Take all items", ScriptFieldKind.Bool) { Section = "Combat" },
                new("OnTalk", "On talk", ScriptFieldKind.DialogNameOrCode) { Section = "Scripts" },
                new("OnActCode", "On action", ScriptFieldKind.DialogNameOrCode) { Section = "Scripts" },
                // The three ether fields sit together in the Scripts group because RScript's
                // EtherOnEnter page holds all three: the type and the unique key are settings OF the
                // message, and splitting them into a card of their own separated a value from the
                // thing it qualifies.
                new("EType", "Type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.EtherType, Section = "Scripts" },
                new("EUnique", "Unique", ScriptFieldKind.Text) { Section = "Scripts" },
                new("EMsg", "Ether message", ScriptFieldKind.Prose) { Section = "Scripts" },
            ]
        ),
        new(
            "TGroup",
            [
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Ownership" },
                // A bitmask in the corpus (126, 33554433, 1409286144), not an enumeration.
                new("Group.Type", "Type mask", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.ShipType,
                    Section = "Ownership",
                },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Ownership" },
                new("CntShipMin", "Ships", ScriptFieldKind.Int) { Section = "Fleet", PairWith = "CntShipMax" },
                new("CntShipMax", "Ships max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("SpeedMin", "Speed", ScriptFieldKind.Int) { Section = "Fleet", PairWith = "SpeedMax" },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Weapon", "Weapon", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Weapon, Section = "Fleet" },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.CargoHook,
                    Section = "Fleet",
                },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Fleet" },
                new("DistSearch", "Search distance (px)", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog", Section = "Fleet" },
                new("AddPlayer", "Add player", ScriptFieldKind.Bool) { Section = "Fleet" },
                .. Statuses(),
                new("StrengthMin", "Strength", ScriptFieldKind.Float) { Section = "Strength", PairWith = "StrengthMax" },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float) { Section = "Strength" },
            ]
        ),
        new(
            "TEther",
            [
                new("Ether.Type", "Type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.EtherType, Section = "Message" },
                new("Unique", "Unique", ScriptFieldKind.Text) { Section = "Message" },
                new("Msg", "Message", ScriptFieldKind.Prose) { Section = "Message" },
                // Spliced into the emitted call as raw EXPRESSIONS, not resolved as names — so the
                // value stays free text and the object list only suggests, the way RScript offers a
                // dropdown over a field that still accepts anything.
                new("Ship1", "Ship 1", ScriptFieldKind.Catalog) { Category = "object", Section = "Ships" },
                new("Ship2", "Ship 2", ScriptFieldKind.Catalog) { Category = "object", Section = "Ships" },
                new("Ship3", "Ship 3", ScriptFieldKind.Catalog) { Category = "object", Section = "Ships" },
            ]
        ),
        new(
            "TPlanet",
            [
                new("Race", "Race", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Race, Section = "Population" },
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Population" },
                new("Economy", "Economy", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Economy, Section = "Population" },
                // The corpus spelling of "Government"; the correct one does not appear in any file.
                new("Goverment", "Government", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Government,
                    Section = "Population",
                },
                new("RangeMin", "Range", ScriptFieldKind.Int) { Section = "Population", PairWith = "RangeMax" },
                new("RangeMax", "Range max", ScriptFieldKind.Int) { Section = "Population" },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog", Section = "Dialog" },
            ]
        ),
        new(
            "TStar",
            [
                new("Constellation", "Constellation", ScriptFieldKind.Int),
                new("Priority", "Priority", ScriptFieldKind.Int),
                new("NoKling", "No Klings", ScriptFieldKind.Bool),
                new("NoComeKling", "No incoming Klings", ScriptFieldKind.Bool),
            ]
        ),
        new(
            "TStarShip",
            [
                new("Owner", "Owner", ScriptFieldKind.Flags) { Bits = ScriptValueTables.Owner, Section = "Ownership" },
                new("Ship.Type", "Ship type", ScriptFieldKind.Flags) { Bits = ScriptValueTables.ShipType, Section = "Ownership" },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Ownership" },
                new("Count", "Count", ScriptFieldKind.Int) { Section = "Fleet" },
                new("SpeedMin", "Speed", ScriptFieldKind.Int) { Section = "Fleet", PairWith = "SpeedMax" },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Weapon", "Weapon", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Weapon, Section = "Fleet" },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.CargoHook,
                    Section = "Fleet",
                },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Fleet" },
                new("Player", "Player", ScriptFieldKind.Bool) { Section = "Fleet" },
                .. Statuses(),
                new("StrengthMin", "Strength", ScriptFieldKind.Float) { Section = "Strength", PairWith = "StrengthMax" },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float) { Section = "Strength" },
            ]
        ),
        new(
            "TItem",
            [
                new("Class", "Class", ScriptFieldKind.Choice) { Choices = ScriptValueTables.ItemClass },
                // Presence here mirrors the pages of the 2004 Form_Item, not the compiler: WriteItems
                // writes all seven fields for every class, so a field a class does not offer is still
                // stored and still round-trips. Hiding it is what stops a Goods item from claiming a
                // radius the game will never read.
                new("Item.Type", "Item type", ScriptFieldKind.Choice)
                {
                    OptionsBy = "Class",
                    ChoicesBy = ScriptValueTables.ItemTypeByClass,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 2, 3],
                },
                new("Size", "Size", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [0, 1, 2] },
                new("Level", "Level", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [0, 1] },
                // No unit in the label: RScript's Item form states none, and a weapon's radius is not
                // measured in the screen pixels TPlace's is.
                new("Radius", "Radius", ScriptFieldKind.Int) { PresentWhen = "Class", PresentWhenValues = [1] },
                new("Owner", "Owner", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.OwnerIndex,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 3],
                },
                // An item NAME, not a flag: the corpus holds 'dbomb', 'Capsule', 'OperatedProbe'.
                new("Useless", "Useless item", ScriptFieldKind.Catalog)
                {
                    Category = "useless",
                    PresentWhen = "Class",
                    PresentWhenValues = [4],
                },
            ]
        ),
        new(
            "TPlace",
            [
                new("Place.Type", "Type", ScriptFieldKind.Choice) { Choices = ScriptValueTables.PlaceType },
                // Presence mirrors ScriptCompiler.WritePlaces branch for branch. Type 6 writes
                // Obj1, Obj2 and Radius and stops; type 0 writes Angle; 0, 3 and 5 write Dist;
                // every type but 2 writes Radius; every type but 0 writes Obj1.
                new("Obj1", "Object", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [1, 2, 3, 4, 5],
                    RefTypeBy = PlaceObjectTypes,
                    Section = "Reference",
                },
                // Type 6 reuses the two keys for its coordinates, which are TEXT the game reads as
                // typed: a number, or the name of a variable holding one (the corpus's one such place
                // names QuestPlaceX and QuestPlaceY). Two schema fields per key is safe because their
                // presence is disjoint; the picker suggests the document's variables.
                new("Obj1", "X", ScriptFieldKind.Catalog)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [6],
                    Category = VariableCategory,
                    Section = "Coordinates",
                },
                new("Obj2", "Y", ScriptFieldKind.Catalog)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [6],
                    Category = VariableCategory,
                    Section = "Coordinates",
                },
                new("Angle", "Angle (0-360)", ScriptFieldKind.Float)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 3, 5],
                    Section = "Geometry",
                },
                new("Dist", "Distance (0-1)", ScriptFieldKind.Float)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 3, 5],
                    Section = "Geometry",
                },
                new("Radius", "Radius (px)", ScriptFieldKind.Int)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 1, 3, 4, 5, 6],
                    Section = "Geometry",
                },
            ]
        ),
    ];

    /// <summary>
    /// Link classes that carry a payload. <c>TGraphLink</c> is absent on purpose: it is 26,601 of the
    /// corpus's 26,663 links and has no fields, so offering it a panel would be an empty box that
    /// claims otherwise.
    /// </summary>
    public static IReadOnlyList<ScriptTypeSchema> LinkTypes { get; } =
    [
        new(
            "TStateLink",
            [new("Expr", "Condition", ScriptFieldKind.Condition), new("Priority", "Priority", ScriptFieldKind.Int)]
        ),
        new(
            "TStarLink",
            [
                new("DistMin", "Distance", ScriptFieldKind.Int) { PairWith = "DistMax" },
                new("DistMax", "Distance max", ScriptFieldKind.Int),
                new("Hole", "Hole", ScriptFieldKind.Bool),
            ]
        ),
        new(
            "TGroupLink",
            [
                new("Rel1", "Relation 1", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Relation },
                new("Rel2", "Relation 2", ScriptFieldKind.Choice) { Choices = ScriptValueTables.Relation },
                new("WarWeightMin", "War weight", ScriptFieldKind.Float) { PairWith = "WarWeightMax" },
                new("WarWeightMax", "War weight max", ScriptFieldKind.Float),
            ]
        ),
    ];

    public static ScriptTypeSchema? ForType(string type) => ObjectTypes.FirstOrDefault(s => s.Type == type);

    public static ScriptTypeSchema? ForLinkType(string type) => LinkTypes.FirstOrDefault(s => s.Type == type);

    /// <summary>
    /// Whether a variant field exists on this payload. A field with no rule is always present, so an
    /// unconditional field never has to opt in.
    /// </summary>
    public static bool IsPresent(ScriptField field, IReadOnlyDictionary<string, JsonElement> payload)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(payload);

        if (field.PresentWhen is not { } key || field.PresentWhenValues is not { } allowed)
        {
            return true;
        }

        return allowed.Contains(ScriptPayload.Int(payload, key));
    }
}
