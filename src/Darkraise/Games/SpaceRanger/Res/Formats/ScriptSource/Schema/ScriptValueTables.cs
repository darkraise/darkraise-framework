namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;

using System.Collections.Generic;

/// <summary>
/// Every enumeration and bitmask a script payload stores as a bare integer, transcribed from the
/// 2004 RScript forms that authored the corpus (<c>Form_Planet</c>, <c>Form_StarShip</c>,
/// <c>Form_Item</c>, <c>Form_State</c>, <c>Form_Place</c>, <c>Form_Ether</c>, <c>Form_GroupLink</c>)
/// and cross-checked against the modding reference's §8.1 and §8.3.
/// <para/>
/// Two conventions run through the file. In a BIT table (<see cref="Race"/>, <see cref="Owner"/>,
/// <see cref="Economy"/>, <see cref="Government"/>, <see cref="ShipType"/>) a
/// <see cref="ScriptChoice.Value"/> is the 1-based bit index, because bit 0 of each of those masks
/// is a "Use" flag rather than a member. In every other table it is the stored integer.
/// <para/>
/// Russian labels exist only for the seven race and owner names, which are the game's own strings.
/// The 2004 tool is English-only and no other Russian source is in reach; the rest stay null until
/// a later sub-project overlays Lang data.
/// </summary>
public static class ScriptValueTables
{
    /// <summary>
    /// Planet race bits. Form_Planet.pas:360-365.
    /// <para/>
    /// Every English label in this table, in <see cref="Owner"/> and in <see cref="OwnerIndex"/> is
    /// the vanilla game's own string, transcribed from <c>CFG/Eng/Lang.dat</c>'s Race block by the
    /// catalog packer and read back out of the generated table (<c>md:ScriptItemCatalog.g.cs</c>,
    /// category <c>race</c>). The 2004 tool's SYSNAMES — Maloc, Peleng, People, Fei, Gaal, Kling,
    /// None, PirateClan — survive as the <see cref="ScriptChoice.Key"/>, which is what the writer
    /// and the icon atlas index on and what must never change; only what a modder READS changed.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> Race { get; } =
    [
        new(1, "Maloc", "Maloqs", "Малоки", "Race/2EmMaloc"),
        new(2, "Peleng", "Pelengs", "Пеленги", "Race/2EmPeleng"),
        new(3, "People", "Humans", "Люди", "Race/2EmPeople"),
        new(4, "Fei", "Faeyans", "Фэяне", "Race/2EmFei"),
        new(5, "Gaal", "Gaals", "Гаальцы", "Race/2EmGaal"),
    ];

    /// <summary>
    /// Owner bits on TPlanet, TStarShip and TGroup — the race bits plus the Dominators (sysname
    /// Kling), None and ByPlayer.
    /// Form_Planet.pas:367-375. The ship and group forms leave bit 7 (None) off their page, but the
    /// mask is the same one, so the table is shared.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> Owner { get; } =
    [
        new(1, "Maloc", "Maloqs", "Малоки", "Race/2EmMaloc"),
        new(2, "Peleng", "Pelengs", "Пеленги", "Race/2EmPeleng"),
        new(3, "People", "Humans", "Люди", "Race/2EmPeople"),
        new(4, "Fei", "Faeyans", "Фэяне", "Race/2EmFei"),
        new(5, "Gaal", "Gaals", "Гаальцы", "Race/2EmGaal"),
        new(6, "Kling", "Dominators", "Доминаторы", "Race/2EmKling"),
        new(7, "None", "Unknown", "Неизвестно", "Race/2EmNone"),
        // Bits 8 and 9 are RScript 4.15f's layout, NOT the 2004 one, and the difference was a real
        // mislabel: this table had ByPlayer on bit 8 and nothing on bit 9, so every PiratePlanet in
        // the corpus (Owner = Use + bit 8) read as "As player". 4.15f is the tool that wrote every
        // HD-era file, and both its directions agree — TFormGroup/TFormStarShip/TFormPlanet each
        // read bit 8 into CheckBoxOwnerPirate and bit 9 into CheckBoxOwnerByPlayer in FormShow, and
        // write them back the same way in BitBtn1Click; the DFM captions are 'PirateClan' and
        // 'as Player', and the tool's own owner hover-label array runs
        // Maloc,Peleng,People,Fei,Gaal,Kling,None,PirateClan over bits 1-8.
        new(8, "PirateClan", "Pirates", "Пираты", "Race/PirateClan"),
        new(9, "ByPlayer", "As player", null, null),
    ];

    /// <summary>TItem.Owner is an INDEX, not a mask. Modding reference §8.1.</summary>
    public static IReadOnlyList<ScriptChoice> OwnerIndex { get; } =
    [
        new(0, "Maloc", "Maloqs", "Малоки", "Race/2EmMaloc"),
        new(1, "Peleng", "Pelengs", "Пеленги", "Race/2EmPeleng"),
        new(2, "People", "Humans", "Люди", "Race/2EmPeople"),
        new(3, "Fei", "Faeyans", "Фэяне", "Race/2EmFei"),
        new(4, "Gaal", "Gaals", "Гаальцы", "Race/2EmGaal"),
        new(5, "Kling", "Dominators", "Доминаторы", "Race/2EmKling"),
        new(6, "None", "Unknown", "Неизвестно", "Race/2EmNone"),
        new(7, "PirateClan", "Pirates", "Пираты", "Race/PirateClan"),
    ];

    /// <summary>
    /// Technology levels 1-8, the ladder TItem.Level indexes. No sysname to transcribe and no game
    /// string to look up: the number IS the name, in both languages, which is why LabelRu is null
    /// rather than a transliteration.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> TechLevel { get; } =
    [
        new(1, "1", "1", null, null),
        new(2, "2", "2", null, null),
        new(3, "3", "3", null, null),
        new(4, "4", "4", null, null),
        new(5, "5", "5", null, null),
        new(6, "6", "6", null, null),
        new(7, "7", "7", null, null),
        new(8, "8", "8", null, null),
    ];

    /// <summary>Planet economy bits. Form_Planet.pas:377-380.</summary>
    public static IReadOnlyList<ScriptChoice> Economy { get; } =
    [
        new(1, "Agricultural", "Agricultural", null, "Galaxy/econ_agrar"),
        new(2, "Industrial", "Industrial", null, "Galaxy/econ_industr"),
        // The game ships no third glyph: Mixed is drawn as the hammer over the wheat, and the name
        // here is the composite the icon atlas builds from the two sprites above.
        new(3, "Mixed", "Mixed", null, "Galaxy/econ_mixed"),
    ];

    /// <summary>Planet government bits. Form_Planet.pas:382-387.</summary>
    public static IReadOnlyList<ScriptChoice> Government { get; } =
    [
        new(1, "Anarchy", "Anarchy", null, null),
        new(2, "Dictatorship", "Dictatorship", null, null),
        new(3, "Monarchy", "Monarchy", null, null),
        new(4, "Republic", "Republic", null, null),
        new(5, "Democracy", "Democracy", null, null),
    ];

    /// <summary>
    /// Ship.Type and Group.Type share one mask. Bits 1-25 from Form_StarShip.pas:390-415 and its
    /// Info label array at :281; the Dominator tiers run clan-major (all the Blazers, then Keller,
    /// then Terron). Bits 26-31 are RScript 4.15f's addition — its changelog's "added checkboxes for
    /// the new type of Dominator ships" — and carry the K6 and K7 classes of each series.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> ShipType { get; } =
    [
        new(1, "Ranger", "Ranger", null, null),
        new(2, "Warrior", "Warrior", null, null),
        new(3, "Pirate", "Pirate", null, null),
        new(4, "Transport", "Transport", null, null),
        new(5, "Liner", "Liner", null, null),
        new(6, "Diplomat", "Diplomat", null, null),
        // The K number is the Dominator ship's CLASS within its series, and every class has a name the
        // game shows the player. Read out of the vanilla English Lang.dat, section
        // `ShipType.Dominator.<Series>.<n>`: 0 is the series boss itself, then 1=Equantor, 2=Urgant,
        // 3=Smersh, 4=Menoc, 5=Shtip, 6=Bertor, 7=Klig. The 2004 form stops at K5 and RScript 4.15f
        // added K6 and K7 on bits 26-31; the mask has room for exactly that, since bits 1-31 are 31
        // usable bits and three series of eight plus the seven other kinds is 31.
        new(7, "BlazerK0", "K0 Blazer", null, null),
        new(8, "BlazerK1", "K1 Equantor", null, null),
        new(9, "BlazerK2", "K2 Urgant", null, null),
        new(10, "BlazerK3", "K3 Smersh", null, null),
        new(11, "BlazerK4", "K4 Menoc", null, null),
        new(12, "BlazerK5", "K5 Shtip", null, null),
        new(13, "KellerK0", "K0 Keller", null, null),
        new(14, "KellerK1", "K1 Equantor", null, null),
        new(15, "KellerK2", "K2 Urgant", null, null),
        new(16, "KellerK3", "K3 Smersh", null, null),
        new(17, "KellerK4", "K4 Menoc", null, null),
        new(18, "KellerK5", "K5 Shtip", null, null),
        new(19, "TerronK0", "K0 Terron", null, null),
        new(20, "TerronK1", "K1 Equantor", null, null),
        new(21, "TerronK2", "K2 Urgant", null, null),
        new(22, "TerronK3", "K3 Smersh", null, null),
        new(23, "TerronK4", "K4 Menoc", null, null),
        new(24, "TerronK5", "K5 Shtip", null, null),
        new(25, "Tranclucator", "Tranclucator", null, null),
        // Bits 26-31, in RScript 4.15f's own order: the pairs run K6 then K7 within each series,
        // Blazer, Keller, Terron. Read out of RScript.exe — each form's FormShow decodes bit 26 into
        // CheckBoxTypeK6Blazer and so on, BitBtn1Click writes them back the same way, and the DFM
        // captions the six boxes K6/K7 in the three hull rows. They were briefly listed as unnamed
        // "Bit 26" placeholders and then dropped for putting empty checkboxes on every ship and
        // group; named, they are members like any other and the corpus does use them — ExpAcryn's
        // Bertor quest sets 26, 28 and 30 together.
        new(26, "BlazerK6", "K6 Bertor", null, null),
        new(27, "BlazerK7", "K7 Klig", null, null),
        new(28, "KellerK6", "K6 Bertor", null, null),
        new(29, "KellerK7", "K7 Klig", null, null),
        new(30, "TerronK6", "K6 Bertor", null, null),
        new(31, "TerronK7", "K7 Klig", null, null),
    ];

    /// <summary>TItem.Class. Form_Item.dfm's class combo; modding reference §8.1.</summary>
    public static IReadOnlyList<ScriptChoice> ItemClass { get; } =
    [
        new(0, "Equipment", "Equipment", null, null),
        new(1, "Weapon", "Weapon", null, null),
        new(2, "Goods", "Goods", null, null),
        new(3, "Artifact", "Artifact", null, null),
        new(4, "Useless", "Useless", null, null),
        new(5, "Unknown", "Unknown", null, null),
    ];

    /// <summary>Item.Type for Class 0. Form_Item.dfm's Equipment page.</summary>
    public static IReadOnlyList<ScriptChoice> EquipmentType { get; } =
    [
        new(0, "FuelTanks", "Fuel tank", null, "Items/2FuelTanks1i"),
        new(1, "Engine", "Engine", null, "Items/2Engine1i"),
        new(2, "Radar", "Radar", null, "Items/2Radar1i"),
        new(3, "Scaner", "Scanner", null, "Items/2Scaner1i"),
        new(4, "RepairRobot", "Droid", null, "Items/2RepairRobot1i"),
        new(5, "CargoHook", "Gripper", null, "Items/2CargoHook1i"),
        new(6, "DefGenerator", "Shield generator", null, "Items/2DefGenerator1i"),
    ];

    /// <summary>
    /// Item.Type for Class 1, VALUE N being the game's weapon N+1 — the same offset the sprite key
    /// uses (<c>Items/2W01i</c> for value 0). All eighteen names read out of vanilla Lang.dat,
    /// <c>Items.Weapon.Name</c>.
    /// <para>
    /// These REPLACE the modding reference's list — "Photon gun", "Aeonic blaster", "Eyes of
    /// Machpella" — none of which appears anywhere in this game's text. That list belongs to another
    /// game or another edition; every one of its fifteen entries was wrong here, and the three the
    /// form had no name for turn out to be Esodapher, Caphasitor and Lirecron.
    /// </para>
    /// </summary>
    public static IReadOnlyList<ScriptChoice> WeaponType { get; } =
    [
        new(0, "Weapon1", "Industrial Laser", null, "Items/2W01i"),
        new(1, "Weapon2", "Fragmentation Cannon", null, "Items/2W02i"),
        new(2, "Weapon3", "Flux", null, "Items/2W03i"),
        new(3, "Weapon4", "Missile Launcher", null, "Items/2W04i"),
        new(4, "Weapon5", "Treton", null, "Items/2W05i"),
        new(5, "Weapon6", "Wave Phaser", null, "Items/2W06i"),
        new(6, "Weapon7", "Flow Blaster", null, "Items/2W07i"),
        new(7, "Weapon8", "Electronic Cutter", null, "Items/2W08i"),
        new(8, "Weapon9", "Multiresonator", null, "Items/2W09i"),
        new(9, "Weapon10", "Atomic Vision", null, "Items/2W10i"),
        new(10, "Weapon11", "Disintegrator", null, "Items/2W11i"),
        new(11, "Weapon12", "Turbogravitron", null, "Items/2W12i"),
        new(12, "Weapon13", "IMHO-9000", null, "Items/2W13i"),
        new(13, "Weapon14", "Vertix", null, "Items/2W14i"),
        new(14, "Weapon15", "Torpedo Tube", null, "Items/2W15i"),
        new(15, "Weapon16", "Esodapher", null, "Items/2W16i"),
        new(16, "Weapon17", "Caphasitor", null, "Items/2W17i"),
        new(17, "Weapon18", "Lirecron", null, "Items/2W18i"),
    ];

    /// <summary>
    /// Item.Type for Class 2. The ORDER is Form_Item.dfm's Goods page — ten entries, two of which
    /// (Minerals (natural), Protoplasm) the game's trade table does not carry.
    /// <para>
    /// The eight that do carry are matched to Lang.dat's <c>Items.Goods.Name</c> BY MEANING, never by
    /// index: the game numbers its tradeable goods 1-8 and this enum runs 0-9, so the two lists slide
    /// past each other and mapping positionally would print "Weapons" over Alcohol. Each match is a
    /// unique word, and the sprite keys corroborate it — <c>2Arms</c> is the game's own asset name for
    /// the goods it calls Weapons.
    /// </para>
    /// </summary>
    public static IReadOnlyList<ScriptChoice> GoodsType { get; } =
    [
        new(0, "Food", "Foodstuffs", null, "Items/2Food"),
        new(1, "Medicine", "Medical Supplies", null, "Items/2Medicine"),
        new(2, "Technics", "Technics", null, "Items/2Technics"),
        new(3, "Luxury", "Luxury", null, "Items/2Luxury"),
        new(4, "Minerals", "Minerals", null, "Items/2Minerals"),
        // Minerals (natural) shares the Minerals sprite: the archive ships no 2MineralsNatural, and
        // an item the trade table does not carry still has to look like something. Protoplasm keeps
        // no icon — nothing in the archive stands in for it.
        new(5, "MineralsNatural", "Minerals (natural)", null, "Items/2Minerals"),
        new(6, "Alcohol", "Alcohol", null, "Items/2Alcohol"),
        new(7, "Arms", "Weapons", null, "Items/2Arms"),
        new(8, "Narcotics", "Narcotics", null, "Items/2Narcotics"),
        new(9, "Protoplasm", "Protoplasm", null, null),
    ];

    /// <summary>
    /// Item.Type for Class 3. The sixteen 2004 artefacts (Form_Item.pas:190) are named by their own
    /// sysname, which is how Lang.dat keys them; HD extends the space to 30. The fifteen HD rows use
    /// the bare <c>Art</c> prefix rather than the older <c>Artefact</c> one — that is the format
    /// specification's own spelling (Appendix A.4), not a normalisation applied here — and their
    /// English comes from the generated catalog, which SrItemCatalogPacker read out of a stock
    /// game's Lang.dat.
    /// <para>
    /// The catalog carries a thirty-second artefact, <c>ArtFastRacks</c> ("Rals"). It is absent here
    /// on purpose: Appendix A.4 enumerates thirty-one accepted names and does not include it, so
    /// there is no <c>Item.Type</c> value that would select it.
    /// </para>
    /// </summary>
    public static IReadOnlyList<ScriptChoice> ArtifactType { get; } =
    [
        new(0, "ArtefactHull", "Iron Zoopie", null, "Items/2ArtHull"),
        new(1, "ArtefactFuel", "Black Goo", null, "Items/2ArtFuel"),
        new(2, "ArtefactSpeed", "Matter Psi-Accelerator", null, "Items/2ArtSpeed"),
        new(3, "ArtefactPower", "Frostix", null, "Items/2ArtPower"),
        new(4, "ArtefactRadar", "Prolonger", null, "Items/2ArtRadar"),
        new(5, "ArtefactScaner", "Scanner Cache", null, "Items/2ArtScaner"),
        new(6, "ArtefactDroid", "Junior Droid", null, "Items/2ArtDroid"),
        new(7, "ArtefactNano", "Nanitoids", null, "Items/2ArtNano"),
        new(8, "ArtefactHook", "Erimeter", null, "Items/2ArtHook"),
        new(9, "ArtefactDef", "Polarizer", null, "Items/2ArtDef"),
        new(10, "ArtefactAnalyzer", "Probability Analyzer", null, "Items/2ArtAnalyzer"),
        new(11, "ArtefactMiniExpl", "Blast Wave Localizer", null, "Items/2ArtMiniExpl"),
        new(12, "ArtefactAntigrav", "Antigravitazer", null, "Items/2ArtAntigrav"),
        new(13, "ArtefactTransmitter", "Transfactorial Beacon", null, "Items/2ArtTransmitter"),
        new(14, "ArtefactBomb", "Quark bomb", null, "Items/2ArtBomb"),
        new(15, "ArtefactTranclucator", "Tranclucator", null, "Items/2ArtTranclucator"),
        new(16, "ArtDefToEnergy", "Proportionar", null, "Items/2ArtDefToEnergy"),
        new(17, "ArtEnergyPulse", "Fiver", null, "Items/2ArtEnergyPulse"),
        new(18, "ArtEnergyDef", "Swallower", null, "Items/2ArtEnergyDef"),
        new(19, "ArtSplinter", "Screw-on", null, "Items/2ArtSplinter"),
        new(20, "ArtDecelerate", "Zing", null, "Items/2ArtDecelerate"),
        new(21, "ArtMissileDef", "Rocketang", null, "Items/2ArtMissileDef"),
        new(22, "ArtForsage", "Oblivion Connector", null, "Items/2ArtForsage"),
        new(23, "ArtWeaponToSpeed", "Nozzlenator", null, "Items/2ArtWeaponToSpeed"),
        new(24, "ArtGiperJump", "Hypergenerator", null, "Items/2ArtGiperJump"),
        new(25, "ArtBlackHole", "Subportal", null, "Items/2ArtBlackHole"),
        new(26, "ArtDefToArms1", "Proton", null, "Items/2ArtDefToArms1"),
        new(27, "ArtDefToArms2", "ARMS", null, "Items/2ArtDefToArms2"),
        new(28, "ArtArtefactor", "Artifactor", null, "Items/2ArtArtefactor"),
        new(29, "ArtBio", "Bioworld", null, "Items/2ArtBio"),
        new(30, "ArtPDTurret", "a'Egis", null, "Items/2ArtPDTurret"),
    ];

    /// <summary>Item.Type per Class. Classes 4 and 5 have no type space at all.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<ScriptChoice>> ItemTypeByClass { get; } =
        new Dictionary<int, IReadOnlyList<ScriptChoice>>
        {
            [0] = EquipmentType,
            [1] = WeaponType,
            [2] = GoodsType,
            [3] = ArtifactType,
        };

    /// <summary>
    /// TState.Move. Form_State.dfm:78-93 offers 0-4; 5 (Free) is an HD addition the compiler already
    /// knows about — it and None are the two kinds that write no target.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> Move { get; } =
    [
        new(0, "None", "None", null, null),
        new(1, "Move", "Move", null, null),
        new(2, "Follow", "Follow", null, null),
        new(3, "Jump", "Jump", null, null),
        new(4, "Landing", "Landing", null, null),
        new(5, "Free", "Free", null, null),
    ];

    /// <summary>
    /// TPlace.Place.Type. Form_Place.dfm's type combo covers 0-5; type 6 is absent from the 2004
    /// sources and named after RScript 4.15f's own form, where it reads two variables as X and Y.
    /// </summary>
    public static IReadOnlyList<ScriptChoice> PlaceType { get; } =
    [
        new(0, "Free", "Free", null, null),
        new(1, "NearPlanet", "Near planet", null, null),
        new(2, "InPlanet", "In planet", null, null),
        new(3, "ToStar", "To star", null, null),
        new(4, "NearItem", "Near item", null, null),
        new(5, "FromGroup", "From group", null, null),
        new(6, "FromCoordinates", "From coordinates", null, null),
    ];

    /// <summary>TEther.Ether.Type and TState.EType. Form_Ether.dfm:97-112.</summary>
    public static IReadOnlyList<ScriptChoice> EtherType { get; } =
    [
        new(0, "Galaxy", "Galaxy", null, null),
        new(1, "Ether", "Ether", null, null),
        new(2, "Ship", "Ship", null, null),
        new(3, "Quest", "Quest", null, null),
        new(4, "QuestOk", "QuestOk", null, null),
        new(5, "QuestCancel", "QuestCancel", null, null),
    ];

    /// <summary>Ship and group weapon filter. Form_StarShip.dfm:118-130 leaves value 0 blank; blank
    /// there means "do not filter on it".</summary>
    public static IReadOnlyList<ScriptChoice> Weapon { get; } =
    [new(0, "Any", "Any", null, null), new(1, "Yes", "Yes", null, null), new(2, "No", "No", null, null)];

    /// <summary>Ship and group cargo-hook filter. Form_StarShip.dfm:131-148; 0 is the blank row.</summary>
    public static IReadOnlyList<ScriptChoice> CargoHook { get; } =
    [
        new(0, "Any", "Any", null, null),
        new(1, "Level1", "1", null, null),
        new(2, "Level2", "2", null, null),
        new(3, "Level3", "3", null, null),
        new(4, "Level4", "4", null, null),
        new(5, "Level5", "5", null, null),
        new(6, "Level6", "6", null, null),
        new(7, "Level7", "7", null, null),
    ];

    /// <summary>TGroupLink.Rel1 and Rel2. Form_GroupLink.dfm:82-96.</summary>
    public static IReadOnlyList<ScriptChoice> Relation { get; } =
    [
        new(0, "War", "Hostile", null, null),
        new(1, "Bad", "Poor", null, null),
        new(2, "Normal", "Normal", null, null),
        new(3, "Good", "Good", null, null),
        new(4, "Best", "Excellent", null, null),
        new(5, "NoChange", "No change", null, null),
    ];
}
