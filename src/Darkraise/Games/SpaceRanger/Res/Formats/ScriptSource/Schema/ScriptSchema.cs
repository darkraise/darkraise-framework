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

    /// <summary>Ship statuses: six integer fields that repeat verbatim on TGroup and TStarShip.</summary>
    private static IEnumerable<ScriptField> Statuses() =>
        [
            new("StatusTraderMin", "Trader status min", ScriptFieldKind.Int),
            new("StatusTraderMax", "Trader status max", ScriptFieldKind.Int),
            new("StatusWarriorMin", "Warrior status min", ScriptFieldKind.Int),
            new("StatusWarriorMax", "Warrior status max", ScriptFieldKind.Int),
            new("StatusPirateMin", "Pirate status min", ScriptFieldKind.Int),
            new("StatusPirateMax", "Pirate status max", ScriptFieldKind.Int),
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
                new("Msg", "Message", ScriptFieldKind.Text),
                new("Msg.Code", "Message code", ScriptFieldKind.Text) { ReadOnly = true },
                new("Msg.Args", "Message arguments", ScriptFieldKind.Text) { ReadOnly = true },
                new("DMsg.Num", "Ordinal", ScriptFieldKind.Int) { ReadOnly = true },
            ]
        ),
        new(
            "TDialogAnswer",
            [
                new("Msg", "Answer", ScriptFieldKind.Text),
                new("Msg.Code", "Answer code", ScriptFieldKind.Text) { ReadOnly = true },
                new("Msg.Args", "Answer arguments", ScriptFieldKind.Text) { ReadOnly = true },
                new("AMsg.Num", "Ordinal", ScriptFieldKind.Int) { ReadOnly = true },
            ]
        ),
        new(
            "TState",
            [
                new("Move", "Movement", ScriptFieldKind.Int),
                // NONE (0) and FREE (5) carry no target; every other movement kind names one.
                new("MoveObj", "Movement target", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Move",
                    PresentWhenValues = [1, 2, 3, 4],
                },
                new("Attack.Count", "Attack count", ScriptFieldKind.Int) { ReadOnly = true },
                new("Attack.Items", "Attack targets", ScriptFieldKind.AttackTargets),
                new("TakeItem", "Take item", ScriptFieldKind.ObjectRef) { RefType = "TItem" },
                new("TakeAllItem", "Take all items", ScriptFieldKind.Bool),
                new("OnTalk", "On talk", ScriptFieldKind.DialogNameOrCode),
                new("OnActCode", "On action", ScriptFieldKind.DialogNameOrCode),
                new("EType", "Ether type", ScriptFieldKind.Int),
                new("EUnique", "Ether unique", ScriptFieldKind.Text),
                new("EMsg", "Ether message", ScriptFieldKind.Text),
            ]
        ),
        new(
            "TGroup",
            [
                new("Owner", "Owner", ScriptFieldKind.Int),
                // A bitmask in the corpus (126, 33554433, 1409286144), not an enumeration.
                new("Group.Type", "Type mask", ScriptFieldKind.Int),
                new("CntShipMin", "Ships min", ScriptFieldKind.Int),
                new("CntShipMax", "Ships max", ScriptFieldKind.Int),
                new("SpeedMin", "Speed min", ScriptFieldKind.Int),
                new("SpeedMax", "Speed max", ScriptFieldKind.Int),
                new("Weapon", "Weapon", ScriptFieldKind.Int),
                new("CargoHook", "Cargo hook", ScriptFieldKind.Int),
                new("EmptySpace", "Empty space", ScriptFieldKind.Int),
                new("AddPlayer", "Add player", ScriptFieldKind.Bool),
                .. Statuses(),
                new("DistSearch", "Search distance", ScriptFieldKind.Int),
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog" },
                new("StrengthMin", "Strength min", ScriptFieldKind.Float),
                new("StrengthMax", "Strength max", ScriptFieldKind.Float),
                new("Ruins", "Ruins", ScriptFieldKind.Text),
            ]
        ),
        new(
            "TEther",
            [
                new("Ether.Type", "Type", ScriptFieldKind.Int),
                new("Unique", "Unique", ScriptFieldKind.Text),
                new("Msg", "Message", ScriptFieldKind.Text),
                // Spliced into the emitted call as raw expressions, not resolved as names.
                new("Ship1", "Ship 1 expression", ScriptFieldKind.Text),
                new("Ship2", "Ship 2 expression", ScriptFieldKind.Text),
                new("Ship3", "Ship 3 expression", ScriptFieldKind.Text),
            ]
        ),
        new(
            "TPlanet",
            [
                new("Race", "Race", ScriptFieldKind.Int),
                new("Owner", "Owner", ScriptFieldKind.Int),
                new("Economy", "Economy", ScriptFieldKind.Int),
                new("Goverment", "Government", ScriptFieldKind.Int),
                new("RangeMin", "Range min", ScriptFieldKind.Int),
                new("RangeMax", "Range max", ScriptFieldKind.Int),
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef) { RefType = "TDialog" },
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
                new("Count", "Count", ScriptFieldKind.Int),
                new("Owner", "Owner", ScriptFieldKind.Int),
                new("Ship.Type", "Ship type", ScriptFieldKind.Int),
                new("Player", "Player", ScriptFieldKind.Bool),
                new("SpeedMin", "Speed min", ScriptFieldKind.Int),
                new("SpeedMax", "Speed max", ScriptFieldKind.Int),
                new("Weapon", "Weapon", ScriptFieldKind.Int),
                new("CargoHook", "Cargo hook", ScriptFieldKind.Int),
                new("EmptySpace", "Empty space", ScriptFieldKind.Int),
                .. Statuses(),
                new("StrengthMin", "Strength min", ScriptFieldKind.Float),
                new("StrengthMax", "Strength max", ScriptFieldKind.Float),
                new("Ruins", "Ruins", ScriptFieldKind.Text),
            ]
        ),
        new(
            "TItem",
            [
                new("Class", "Class", ScriptFieldKind.Int),
                new("Item.Type", "Item type", ScriptFieldKind.Int),
                new("Size", "Size", ScriptFieldKind.Int),
                new("Level", "Level", ScriptFieldKind.Int),
                new("Radius", "Radius", ScriptFieldKind.Int),
                new("Owner", "Owner", ScriptFieldKind.Int),
                // An item NAME, not a flag: the corpus holds 'dbomb', 'Capsule', 'OperatedProbe'.
                new("Useless", "Useless item", ScriptFieldKind.Text),
            ]
        ),
        new(
            "TPlace",
            [
                new("Place.Type", "Type", ScriptFieldKind.Int),
                // Presence mirrors ScriptCompiler.WritePlaces branch for branch. Type 6 writes
                // Obj1, Obj2 and Radius and stops; type 0 writes Angle; 0, 3 and 5 write Dist;
                // every type but 2 writes Radius; every type but 0 writes Obj1.
                new("Obj1", "Object 1", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [1, 2, 3, 4, 5, 6],
                },
                new("Obj2", "Object 2", ScriptFieldKind.ObjectRef) { PresentWhen = "Place.Type", PresentWhenValues = [6] },
                new("Angle", "Angle", ScriptFieldKind.Float) { PresentWhen = "Place.Type", PresentWhenValues = [0, 3, 5] },
                new("Dist", "Distance", ScriptFieldKind.Float) { PresentWhen = "Place.Type", PresentWhenValues = [0, 3, 5] },
                new("Radius", "Radius", ScriptFieldKind.Int)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 1, 3, 4, 5, 6],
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
                new("DistMin", "Distance min", ScriptFieldKind.Int),
                new("DistMax", "Distance max", ScriptFieldKind.Int),
                new("Hole", "Hole", ScriptFieldKind.Bool),
            ]
        ),
        new(
            "TGroupLink",
            [
                new("Rel1", "Relation 1", ScriptFieldKind.Int),
                new("Rel2", "Relation 2", ScriptFieldKind.Int),
                new("WarWeightMin", "War weight min", ScriptFieldKind.Float),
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
