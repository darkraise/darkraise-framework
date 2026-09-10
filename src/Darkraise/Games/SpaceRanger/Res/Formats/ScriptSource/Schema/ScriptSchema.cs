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

    /// <summary>
    /// Allowed values of the <see cref="PresentWhen"/> sibling when that sibling stores TEXT rather
    /// than an integer — an <see cref="ScriptFieldKind.Enum"/>. <c>TVar.Init</c> is the case:
    /// <c>Var.Type</c> is one of six type NAMES, and reading it as an integer sees 0 for all six.
    /// Checked before <see cref="PresentWhenValues"/>; a sibling that is absent reads as the empty
    /// string and therefore matches nothing, which is safe here because both readers write the key
    /// for every variable (<c>SvrReader</c> and <c>ScriptDeriver</c>).
    /// </summary>
    public IReadOnlyList<string>? PresentWhenText { get; init; }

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

    /// <summary>
    /// The sibling key whose row sits beside this one, the way RScript pairs Weapon with Speed and
    /// lines the three statuses up. Set on the left field; the named field follows on the same row,
    /// and may itself name a third. A field not named by anyone starts a row of its own.
    /// </summary>
    public string? RowWith { get; init; }

    /// <summary>
    /// What the value means and, where it is documented, what the game does with it. One or two
    /// sentences a modder reads while the field is focused. Where the game's use is not documented in
    /// anything this repository holds, the text says what the value is and where it is written and
    /// stops there rather than guess.
    /// </summary>
    public string Help { get; init; } = "";

    /// <summary>Shown but never typed. The dialog ordinals are maintained by insertion and deletion.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>
    /// Not rendered at all. The field is still declared, still seeded, and still written — hiding is
    /// PRESENTATION. Deleting a field instead would drop a payload key the binary carries, and the
    /// writer emits every one of these unconditionally.
    /// </summary>
    public bool Hidden { get; init; }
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
            // One rating per row: chaining the three onto one row read as a single six-box property.
            new("StatusTraderMin", "Trader", ScriptFieldKind.Int)
            {
                Section = "Status",
                PairWith = "StatusTraderMax",
                Help = "Trader rating the spawned ships get, chosen between min and max.",
            },
            new("StatusTraderMax", "Trader status max", ScriptFieldKind.Int)
            {
                Section = "Status",
                Help = "Upper end of the trader rating range.",
            },
            new("StatusWarriorMin", "Warrior", ScriptFieldKind.Int)
            {
                Section = "Status",
                PairWith = "StatusWarriorMax",
                Help = "Warrior rating the spawned ships get, chosen between min and max.",
            },
            new("StatusWarriorMax", "Warrior status max", ScriptFieldKind.Int)
            {
                Section = "Status",
                Help = "Upper end of the warrior rating range.",
            },
            new("StatusPirateMin", "Pirate", ScriptFieldKind.Int)
            {
                Section = "Status",
                PairWith = "StatusPirateMax",
                Help = "Pirate rating the spawned ships get, chosen between min and max.",
            },
            new("StatusPirateMax", "Pirate status max", ScriptFieldKind.Int)
            {
                Section = "Status",
                Help = "Upper end of the pirate rating range.",
            },
        ];

    // Help shared by TGroup and TStarShip, whose fleet fields repeat verbatim.
    private const string OwnerHelp =
        "Races the ships are drawn from. The switch turns the mask on; with it off the value is not applied and every race qualifies.";
    private const string ShipTypeHelp =
        "Roles and hull classes the ships are drawn from: Ranger, Warrior, Pirate, Transport, Liner, Diplomat, Tranclucator, and per-race hull levels.";
    private const string RuinsHelp =
        "Written as the entry's Ruins text. The game's reading is not documented here.";
    private const string WeaponHelp = "Whether the spawned ships are armed: Any leaves it to the game, Yes armed, No unarmed.";
    private const string SpeedHelp = "Speed the spawned ships get, chosen between min and max.";
    private const string CargoHookHelp =
        "Cargo hook the spawned ships carry: Any leaves it to the game, otherwise the hook type number.";
    private const string EmptySpaceHelp =
        "Free storage space aboard the spawned ships. A ship's hull capacity is both its maximum hit points and the most cargo it can hold, and Empty space is the unused part of that capacity.";
    private const string StrengthHelp =
        "Strength of the spawned ships relative to an average ranger, chosen between min and max; 1 is average.";

    /// <summary>The value tables shared by a state's ether and the ether node, in one place.</summary>
    private const string EtherTypeHelp =
        "Kind of notification posted to the player's panel: Galaxy news, Ether talk between ships, Ship repairs, "
        + "Quest in progress, QuestOk done, QuestCancel failed.";
    private const string EtherShipHelp =
        "Ship, station or planet the camera centres on when the player clicks the notification. An expression: a name, a variable or a call.";
    private const string EtherUniqueHelp =
        "Key that identifies the notification, so posting it again updates the existing entry instead of adding one. Empty for none.";

    private static ScriptTypeSchema Code(string type, ScriptFieldKind codeKind) =>
        new(
            type,
            [
                new("Code.Type", "Section", ScriptFieldKind.Enum)
                {
                    Options = CodeTypes,
                    Help =
                        "Where the compiled code lands: Global (the script header), Init (script start), Turn (every game turn, "
                        + "and once more before each takeoff of the player), DialogBegin (when a dialog opens).",
                },
                new("Code", codeKind == ScriptFieldKind.Condition ? "Condition" : "Code", codeKind)
                {
                    Help =
                        codeKind == ScriptFieldKind.Condition
                            ? type == "Twhile"
                                ? "Expression tested before each pass; the nodes linked below repeat while it is true."
                                : "Expression tested once; the nodes linked below run only when it is true."
                            : "Statements this node contributes, in the script language; emitted in the order the graph links them.",
                },
                new("Total.Lines", "Lines", ScriptFieldKind.Int)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Help = "Line count the file carries for this node; kept by the editor.",
                },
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
                new("Var.Type", "Type", ScriptFieldKind.Enum)
                {
                    Options = VarTypes,
                    Help =
                        "Storage type of the variable: Int, Dword, Str, Float or Array. Unknown keeps a type code this editor does not name.",
                },
                new("Init", "Initial value", ScriptFieldKind.Text)
                {
                    TypedBy = "Var.Type",
                    PresentWhen = "Var.Type",
                    // Every type but Unknown. ScriptCompiler.ToScrVar's default arm builds an Unknown
                    // ScrVar without reading Init at all, so a value typed there is never compiled.
                    PresentWhenText = ["Int", "Dword", "Str", "Float", "Array"],
                    Help =
                        "Value the variable starts with when the script begins. Must read as the declared type; an Array lists its elements.",
                },
                new("Global", "Global", ScriptFieldKind.Bool)
                {
                    Help =
                        "Declared in the script header beside the global code rather than in this script's own variable table.",
                },
            ]
        ),
        new("TDialog", []),
        // Msg.Code and Msg.Args are the message slot's two code payloads, and both are read-only:
        // they are expressions the binary carries verbatim, not text this editor owns. They are also
        // HIDDEN, on the owner's instruction (2026-09-06): the block read as clutter on a dialog
        // whose one editable field is the message. The keys stay — the reader writes them for every
        // message and the writer emits them — so what a modder loses is the explanation, not data.
        new(
            "TDialogMsg",
            [
                new("Msg", "Message", ScriptFieldKind.Prose)
                {
                    // The second sentence used to live on the hidden Msg.Code row, which was
                    // surfaced precisely so a modder could see why this box can be empty. Hiding
                    // that row would have taken the explanation with it, so it moves here.
                    Help =
                        "Text the dialog shows at this step; line breaks are kept and quoted strings are extracted for translation. "
                        + "An empty box means the file carries an expression instead, which the game shows and this editor keeps verbatim.",
                },
                new("Msg.Code", "Message code", ScriptFieldKind.Text)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help =
                        "Expression the file carries in place of the literal text. When set, it is what the game shows, and the message box stays empty.",
                },
                new("Msg.Args", "Message arguments", ScriptFieldKind.Text)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help = "Arguments the file carries with the message code, verbatim.",
                },
                new("DMsg.Num", "Ordinal", ScriptFieldKind.Int)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help = "Position of this message among the dialog's messages; kept by insertion and deletion.",
                },
            ]
        ),
        new(
            "TDialogAnswer",
            [
                new("Msg", "Answer", ScriptFieldKind.Prose)
                {
                    Help =
                        "Text of the answer the player can pick at this step; quoted strings are extracted for translation. "
                        + "An empty box means the file carries an expression instead, which the game shows and this editor keeps verbatim.",
                },
                new("Msg.Code", "Answer code", ScriptFieldKind.Text)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help =
                        "Expression the file carries in place of the literal text. When set, it is what the game shows, and the answer box stays empty.",
                },
                new("Msg.Args", "Answer arguments", ScriptFieldKind.Text)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help = "Arguments the file carries with the answer code, verbatim.",
                },
                new("AMsg.Num", "Ordinal", ScriptFieldKind.Int)
                {
                    ReadOnly = true,
                    Hidden = true,
                    Section = ReadOnlySection,
                    Help = "Position of this answer among the dialog's answers; kept by insertion and deletion.",
                },
            ]
        ),
        new(
            "TState",
            [
                new("Move", "Move", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.Move,
                    Section = "Movement",
                    RowWith = "MoveObj",
                    Help =
                        "What ships of the group do in this state: None holds, Move goes to a place, Follow trails a group, "
                        + "Jump flies to a star, Landing lands on a planet, Free roams.",
                },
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
                    Help = "Where the movement leads: the place, group, star or planet the movement kind calls for.",
                },
                // The list leads its own read-only count.
                new("Attack.Items", "Attack targets", ScriptFieldKind.AttackTargets)
                {
                    Section = "Combat",
                    Help = "Groups the ships attack on sight while in this state. Tick a group to add it.",
                },
                new("Attack.Count", "Attack count", ScriptFieldKind.Int)
                {
                    // Derived, never authored: ScriptAttackTargets.Write sets it from the target list on
                    // every edit and the compiler emits the list's own count regardless. Hidden rather
                    // than deleted, so the key stays seeded and written the way the file expects.
                    Hidden = true,
                    ReadOnly = true,
                    Section = "Combat",
                    Help = "How many attack targets the file records; follows the list above.",
                },
                new("TakeItem", "Take item", ScriptFieldKind.ObjectRef)
                {
                    RefType = "TItem",
                    Section = "Combat",
                    RowWith = "TakeAllItem",
                    Help = "Item the ships pick up while in this state, or none.",
                },
                new("TakeAllItem", "Take all items", ScriptFieldKind.Bool)
                {
                    Section = "Combat",
                    Help =
                        "Written as TakeAllItem beside the item above. The game's reading is not documented here.",
                },
                new("OnTalk", "On talk", ScriptFieldKind.DialogNameOrCode)
                {
                    Section = "Scripts",
                    Help =
                        "Run when the player talks to a ship in this state: the name of a dialog in this script opens it, anything else is compiled as code.",
                },
                new("OnActCode", "On action", ScriptFieldKind.DialogNameOrCode)
                {
                    Section = "Scripts",
                    Help =
                        "Code attached to the state, run when a ship enters it; a dialog name here is read like On talk. "
                        + "The corpus mostly holds engine hooks such as [t_OnStep|].",
                },
                // The three ether fields sit together in the Scripts group because RScript's
                // EtherOnEnter page holds all three: the type and the unique key are settings OF the
                // message, and splitting them into a card of their own separated a value from the
                // thing it qualifies.
                new("EType", "Type", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.EtherType,
                    Section = "Scripts",
                    RowWith = "EUnique",
                    Help = EtherTypeHelp,
                },
                new("EUnique", "Unique", ScriptFieldKind.Text) { Section = "Scripts", Help = EtherUniqueHelp },
                new("EMsg", "Ether message", ScriptFieldKind.Prose)
                {
                    Section = "Scripts",
                    Help = "Notification text posted to the player's panel when a ship enters this state. Empty posts nothing.",
                },
            ]
        ),
        new(
            "TGroup",
            [
                // First, unsectioned, directly under the name row: whether the player's own ship is
                // one of this group's is the first thing a modder decides about a group, and it was
                // last, under the statuses, where nobody looked.
                new("AddPlayer", "Include Player", ScriptFieldKind.Bool)
                {
                    Help =
                        "Written as the group's AddPlayer flag. The game's reading is not documented here.",
                },
                // Sections below run Owner, Type, Configuration, Status, and every property takes a row
                // of its own — no RowWith. PairWith stays: a min-max range is ONE property drawn as one
                // "A to B" row, not two properties sharing one.
                new("Owner", "Owner", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Owner,
                    Section = "Owner",
                    Help = OwnerHelp,
                },
                // A bitmask in the corpus (126, 33554433, 1409286144), not an enumeration. "Type",
                // not "Type mask": the mask is how it is stored, not what it is.
                new("Group.Type", "Type", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.ShipType,
                    Section = "Type",
                    Help = ShipTypeHelp,
                },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Type", Help = RuinsHelp },
                new("Weapon", "Weapon", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.Weapon,
                    Section = "Configuration",
                    Help = WeaponHelp,
                },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.CargoHook,
                    Section = "Configuration",
                    Help = CargoHookHelp,
                },
                new("SpeedMin", "Speed", ScriptFieldKind.Int)
                {
                    Section = "Configuration",
                    PairWith = "SpeedMax",
                    Help = SpeedHelp,
                },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Configuration", Help = "Upper end of the speed range." },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Configuration", Help = EmptySpaceHelp },
                new("StrengthMin", "Strength", ScriptFieldKind.Float)
                {
                    Section = "Configuration",
                    PairWith = "StrengthMax",
                    Help = StrengthHelp,
                },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float)
                {
                    Section = "Configuration",
                    Help = "Upper end of the strength range.",
                },
                new("CntShipMin", "Ships", ScriptFieldKind.Int)
                {
                    Section = "Configuration",
                    PairWith = "CntShipMax",
                    Help = "How many ships the group spawns with, chosen between min and max.",
                },
                new("CntShipMax", "Ships max", ScriptFieldKind.Int)
                {
                    Section = "Configuration",
                    Help = "Upper end of the ship count range.",
                },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef)
                {
                    RefType = "TDialog",
                    Section = "Configuration",
                    Help =
                        "Dialog opened when the player talks to a ship of the group, unless the ship's current state names one of its own.",
                },
                new("DistSearch", "Search distance (px)", ScriptFieldKind.Int)
                {
                    Section = "Configuration",
                    Help =
                        "How far, in pixels, the group's ships look for their targets. Defaults to 10000.",
                },
                .. Statuses(),
            ]
        ),
        new(
            "TEther",
            [
                new("Ether.Type", "Type", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.EtherType,
                    Section = "Message",
                    RowWith = "Unique",
                    Help = EtherTypeHelp,
                },
                new("Unique", "Unique", ScriptFieldKind.Text) { Section = "Message", Help = EtherUniqueHelp },
                new("Msg", "Message", ScriptFieldKind.Prose)
                {
                    Section = "Message",
                    Help =
                        "Notification text posted to the player's panel when this node runs. Quoted strings are extracted for translation.",
                },
                // Spliced into the emitted call as raw EXPRESSIONS, not resolved as names — so the
                // value stays free text and the object list only suggests, the way RScript offers a
                // dropdown over a field that still accepts anything.
                new("Ship1", "Ship 1", ScriptFieldKind.Catalog)
                {
                    Category = "object",
                    Section = "Ships",
                    Help = EtherShipHelp,
                },
                new("Ship2", "Ship 2", ScriptFieldKind.Catalog)
                {
                    Category = "object",
                    Section = "Ships",
                    Help = EtherShipHelp,
                },
                new("Ship3", "Ship 3", ScriptFieldKind.Catalog)
                {
                    Category = "object",
                    Section = "Ships",
                    Help = EtherShipHelp,
                },
            ]
        ),
        new(
            "TPlanet",
            [
                new("Race", "Race", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Race,
                    Section = "Population",
                    Help =
                        "Race of the planet's population. The switch turns the mask on; with it off the value is not applied and any race qualifies.",
                },
                new("Owner", "Owner", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Owner,
                    Section = "Population",
                    Help =
                        "Who owns the planet. The switch turns the mask on; with it off the value is not applied and any owner qualifies.",
                },
                new("Economy", "Economy", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Economy,
                    Section = "Population",
                    Help = "Economy of the planet: Agricultural, Industrial or Mixed. The switch turns the mask on.",
                },
                // The corpus spelling of "Government"; the correct one does not appear in any file.
                new("Goverment", "Government", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Government,
                    Section = "Population",
                    Help =
                        "Government of the planet: Anarchy, Dictatorship, Monarchy, Republic or Democracy. The switch turns the mask on.",
                },
                new("RangeMin", "Range", ScriptFieldKind.Int)
                {
                    Section = "Population",
                    PairWith = "RangeMax",
                    Help =
                        "Written as RangeMin and RangeMax, defaulting to 0,100. The game's reading is not documented here.",
                },
                new("RangeMax", "Range max", ScriptFieldKind.Int) { Section = "Population", Help = "Upper end of the range." },
                new("Dialog", "Dialog", ScriptFieldKind.ObjectRef)
                {
                    RefType = "TDialog",
                    Section = "Dialog",
                    Help = "Dialog opened when the player lands on the planet and talks, or none.",
                },
            ]
        ),
        new(
            "TStar",
            [
                new("Constellation", "Constellation", ScriptFieldKind.Int)
                {
                    RowWith = "Priority",
                    Help = "Number of the constellation the star belongs to, counted from 1 here; the file stores it from 0.",
                },
                new("Priority", "Priority", ScriptFieldKind.Int)
                {
                    Help =
                        "Written as the star's Priority value. The game's reading is not documented here.",
                },
                new("NoKling", "No Dominators", ScriptFieldKind.Bool)
                {
                    RowWith = "NoComeKling",
                    Help = "Keeps the Dominators out of this star system; the file stores the flag as NoKling.",
                },
                new("NoComeKling", "No incoming Dominators", ScriptFieldKind.Bool)
                {
                    Help = "Stops the Dominators from flying into this star system; the file stores the flag as NoComeKling.",
                },
            ]
        ),
        new(
            "TStarShip",
            [
                // First, unsectioned. A ship entry that IS the player is a different thing from one
                // that spawns a fleet, and the flag that says so belongs where it is read first.
                new("Player", "Is Player", ScriptFieldKind.Bool)
                {
                    Help =
                        "Written as the ship's Player flag. The game's reading is not documented here.",
                },
                // Second, still unsectioned: how many ships the entry spawns is a property of the entry,
                // not of the fleet's configuration, and the owner reads it directly under the player flag.
                new("Count", "Count", ScriptFieldKind.Int) { Help = "How many ships this entry spawns." },
                // Sections below run Owner, Type, Configuration, Status, and every property takes a row
                // of its own — no RowWith. PairWith stays: a min-max range is ONE property drawn as one
                // "A to B" row, not two properties sharing one.
                new("Owner", "Owner", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.Owner,
                    Section = "Owner",
                    Help = OwnerHelp,
                },
                new("Ship.Type", "Type", ScriptFieldKind.Flags)
                {
                    Bits = ScriptValueTables.ShipType,
                    Section = "Type",
                    Help = ShipTypeHelp,
                },
                new("Ruins", "Ruins", ScriptFieldKind.Text) { Section = "Type", Help = RuinsHelp },
                new("Weapon", "Weapon", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.Weapon,
                    Section = "Configuration",
                    Help = WeaponHelp,
                },
                new("CargoHook", "Cargo hook", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.CargoHook,
                    Section = "Configuration",
                    Help = CargoHookHelp,
                },
                new("SpeedMin", "Speed", ScriptFieldKind.Int)
                {
                    Section = "Configuration",
                    PairWith = "SpeedMax",
                    Help = SpeedHelp,
                },
                new("SpeedMax", "Speed max", ScriptFieldKind.Int) { Section = "Configuration", Help = "Upper end of the speed range." },
                new("EmptySpace", "Empty space", ScriptFieldKind.Int) { Section = "Configuration", Help = EmptySpaceHelp },
                new("StrengthMin", "Strength", ScriptFieldKind.Float)
                {
                    Section = "Configuration",
                    PairWith = "StrengthMax",
                    Help = StrengthHelp,
                },
                new("StrengthMax", "Strength max", ScriptFieldKind.Float)
                {
                    Section = "Configuration",
                    Help = "Upper end of the strength range.",
                },
                .. Statuses(),
            ]
        ),
        new(
            "TItem",
            [
                new("Class", "Class", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.ItemClass,
                    Help =
                        "Kind of item: Equipment, Weapon, Goods, Artefact, Useless or Unknown. Decides which of the fields below the game reads.",
                },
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
                    Help = "Which item of the class: an engine or a radar, a weapon model, a kind of goods, an artefact.",
                },
                new("Size", "Size", ScriptFieldKind.Int)
                {
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 2],
                    Help = "Size of the item in cargo units; for goods, the quantity.",
                },
                new("Level", "Level", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.TechLevel,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1],
                    Help = "Technology level of the equipment or weapon, 1 to 8.",
                },
                // No unit in the label: RScript's Item form states none, and a weapon's radius is not
                // measured in the screen pixels TPlace's is.
                new("Radius", "Radius", ScriptFieldKind.Int)
                {
                    PresentWhen = "Class",
                    PresentWhenValues = [1],
                    Help = "Range of the weapon.",
                },
                new("Owner", "Owner", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.OwnerIndex,
                    PresentWhen = "Class",
                    PresentWhenValues = [0, 1, 3],
                    Help = "Race the item was made by, or None.",
                },
                // An item NAME, not a flag: the corpus holds 'dbomb', 'Capsule', 'OperatedProbe'.
                new("Useless", "Useless item", ScriptFieldKind.Catalog)
                {
                    Category = "useless",
                    PresentWhen = "Class",
                    PresentWhenValues = [4],
                    Help =
                        "Name of the quest item from the game's data, such as Capsule or OperatedProbe; a name the game does not know is kept as typed.",
                },
            ]
        ),
        new(
            "TPlace",
            [
                new("Place.Type", "Type", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.PlaceType,
                    Help =
                        "How the place is located: Free by angle and distance in the system, near or in a planet, "
                        + "at a star, near an item, from a group's position, or from two coordinates.",
                },
                // Presence mirrors ScriptCompiler.WritePlaces branch for branch. Type 6 writes
                // Obj1, Obj2 and Radius and stops; type 0 writes Angle; 0, 3 and 5 write Dist;
                // every type but 2 writes Radius; every type but 0 writes Obj1.
                new("Obj1", "Object", ScriptFieldKind.ObjectRef)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [1, 2, 3, 4, 5],
                    RefTypeBy = PlaceObjectTypes,
                    Section = "Reference",
                    Help = "The planet, star, item or group the place is located by.",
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
                    Help = "X coordinate as the game reads it: a number, or the name of a variable holding one.",
                },
                new("Obj2", "Y", ScriptFieldKind.Catalog)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [6],
                    Category = VariableCategory,
                    Section = "Coordinates",
                    Help = "Y coordinate as the game reads it: a number, or the name of a variable holding one.",
                },
                new("Angle", "Angle (0-360)", ScriptFieldKind.Float)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 3, 5],
                    Section = "Geometry",
                    Help =
                        "Direction from the system centre in degrees, 0 to 360.",
                },
                new("Dist", "Distance (0-1)", ScriptFieldKind.Float)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 3, 5],
                    Section = "Geometry",
                    Help = "Distance from the centre as a fraction of the system's radius, 0 to 1.",
                },
                new("Radius", "Radius (px)", ScriptFieldKind.Int)
                {
                    PresentWhen = "Place.Type",
                    PresentWhenValues = [0, 1, 3, 4, 5, 6],
                    Section = "Geometry",
                    Help = "Radius of the place in pixels; a ship inside it counts as being at the place.",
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
            [
                new("Expr", "Condition", ScriptFieldKind.Condition)
                {
                    Help = "Expression tested for the ships in the source state; when it is true they move to the target state.",
                },
                new("Priority", "Priority", ScriptFieldKind.Int)
                {
                    Help =
                        "Written as the transition's Priority value. The game's reading is not documented here.",
                },
            ]
        ),
        new(
            "TStarLink",
            [
                new("DistMin", "Distance", ScriptFieldKind.Int)
                {
                    PairWith = "DistMax",
                    RowWith = "Hole",
                    Help = "Distance between the two stars, chosen between min and max.",
                },
                new("DistMax", "Distance max", ScriptFieldKind.Int) { Help = "Upper end of the distance range." },
                new("Hole", "Hole", ScriptFieldKind.Bool)
                {
                    Help =
                        "Written as the link's Hole flag. The game's reading is not documented here.",
                },
            ]
        ),
        new(
            "TGroupLink",
            [
                new("Rel1", "Relation 1", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.Relation,
                    RowWith = "Rel2",
                    Help =
                        "How the first group regards the second: Hostile, Poor, Normal, Good, Excellent, or No change to leave it as it is.",
                },
                new("Rel2", "Relation 2", ScriptFieldKind.Choice)
                {
                    Choices = ScriptValueTables.Relation,
                    Help =
                        "How the second group regards the first: Hostile, Poor, Normal, Good, Excellent, or No change to leave it as it is.",
                },
                new("WarWeightMin", "War weight", ScriptFieldKind.Float)
                {
                    PairWith = "WarWeightMax",
                    Help =
                        "Written as WarWeightMin and WarWeightMax with the relation. The game's reading is not documented here.",
                },
                new("WarWeightMax", "War weight max", ScriptFieldKind.Float) { Help = "Upper end of the war weight range." },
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

        if (field.PresentWhen is not { } key)
        {
            return true;
        }

        if (field.PresentWhenText is { } names)
        {
            return names.Contains(ScriptPayload.Text(payload, key), StringComparer.Ordinal);
        }

        if (field.PresentWhenValues is not { } allowed)
        {
            return true;
        }

        return allowed.Contains(ScriptPayload.Int(payload, key));
    }
}
