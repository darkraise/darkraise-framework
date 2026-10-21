using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Member names match Adobe's <c>crs:WhiteBalance</c> strings, so FR-DEV-05's later preset import is a
/// cast rather than a mapping table. Order is declaration order and is what a ComboBox index maps
/// through; append new members, never insert.
/// </summary>
public enum WhiteBalanceMode : byte
{
    AsShot,
    Custom,
    Daylight,
    Cloudy,
    Shade,
    Tungsten,
    Fluorescent,
    Flash,
}

public sealed record WhiteBalanceSettings
{
    public WhiteBalanceMode Mode { get; init; } = WhiteBalanceMode.AsShot;

    // Kelvin. Only meaningful in Custom mode; AsShot on a rendered source means "leave it alone".
    public double TemperatureK { get; init; } = 6500;
    public double Tint { get; init; }

    internal void Validate()
    {
        // AHEAD of the mode gate, and the only check that is. A non-finite temperature or tint is
        // never a legitimate value in any mode, so checking it unconditionally cannot reject a file
        // that should open -- whereas the RANGE checks below stay behind the gate deliberately,
        // because outside Custom these fields are not the user's numbers to range-check.
        //
        // What makes this worth its own check rather than a widened range: a file carrying
        // "mode":"AsShot","temperatureK":1e400 deserialises to positive infinity, and with the range
        // check gated away it used to open a fully live develop state with no warning at all. The
        // damage surfaced only on the NEXT save, as an ArgumentException out of the JSON writer, which
        // refuses to write an infinity. A document that opens clean and then cannot be saved is the
        // worst shape this can take, so it is refused at the boundary instead.
        DevelopParameterException.Finite(nameof(TemperatureK), TemperatureK);
        DevelopParameterException.Finite(nameof(Tint), Tint);
        if (Mode != WhiteBalanceMode.Custom)
            return;
        DevelopParameterException.Range(nameof(TemperatureK), TemperatureK, 2000, 50000);
        DevelopParameterException.Range(nameof(Tint), Tint, -150, 150);
    }

    // Adobe's published approximations, PROVISIONAL until confirmed against ACR on the display machine
    // (plan Task 12) -- unmeasured numbers read off a dropdown, not values this repository has checked.
    // These tints are measured from the PLANCKIAN locus, which is why they read about +10 at daylight
    // where this repository's rendered-source path puts zero on the DAYLIGHT locus -- the reason presets
    // are offered on raw documents only. Spec 1.3.
    private static (double K, double Tint) PresetFor(WhiteBalanceMode mode) =>
        mode switch
        {
            WhiteBalanceMode.Daylight => (5500, 10),
            WhiteBalanceMode.Cloudy => (6500, 10),
            WhiteBalanceMode.Shade => (7500, 10),
            WhiteBalanceMode.Tungsten => (2850, 0),
            WhiteBalanceMode.Fluorescent => (3800, 21),
            WhiteBalanceMode.Flash => (5500, 0),
            _ => (0, 0),
        };

    /// <summary>The temperature this setting actually means: a preset's own, or the stored field.
    /// <para>Derived, and NOT part of the .dfp schema: spec 3.5 says the develop section needs no schema
    /// change and no version bump this release. Serialising it would bake today's preset constants
    /// into saved files, so a later correction to <see cref="PresetFor"/> would leave stale derived
    /// numbers behind in every file written before it. Public because the App's panel reads it;
    /// <see cref="JsonIgnoreAttribute"/> is what keeps it off the wire.</para></summary>
    [JsonIgnore]
    public double ResolvedTemperatureK => PresetFor(Mode) is { K: > 0 } preset ? preset.K : TemperatureK;

    /// <summary>The tint this setting actually means. See <see cref="ResolvedTemperatureK"/>, whose
    /// note on why this is not serialised applies here too.</summary>
    [JsonIgnore]
    public double ResolvedTint => PresetFor(Mode) is { K: > 0 } preset ? preset.Tint : Tint;

    internal bool IsIdentity => Mode == WhiteBalanceMode.AsShot;
}

public sealed record ToneSettings
{
    public double ExposureEv { get; init; }
    public double Contrast { get; init; }
    public double Highlights { get; init; }
    public double Shadows { get; init; }
    public double Whites { get; init; }
    public double Blacks { get; init; }

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(ExposureEv), ExposureEv, -5, 5);
        DevelopParameterException.Range(nameof(Contrast), Contrast, -100, 100);
        DevelopParameterException.Range(nameof(Highlights), Highlights, -100, 100);
        DevelopParameterException.Range(nameof(Shadows), Shadows, -100, 100);
        DevelopParameterException.Range(nameof(Whites), Whites, -100, 100);
        DevelopParameterException.Range(nameof(Blacks), Blacks, -100, 100);
    }

    internal bool IsIdentity => ExposureEv == 0 && Contrast == 0 && Highlights == 0 && Shadows == 0 && Whites == 0 && Blacks == 0;
}

public sealed record PresenceSettings
{
    public double Vibrance { get; init; }
    public double Saturation { get; init; }

    // Omitted at zero so an untouched document writes the presence JSON v0.34 wrote (D107).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Clarity { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Dehaze { get; init; }

    // Omitted at zero for the same reason, so a v0.36 document re-saves byte for byte (D123).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Texture { get; init; }

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(Vibrance), Vibrance, -100, 100);
        DevelopParameterException.Range(nameof(Saturation), Saturation, -100, 100);
        DevelopParameterException.Range(nameof(Clarity), Clarity, -100, 100);
        DevelopParameterException.Range(nameof(Dehaze), Dehaze, -100, 100);
        DevelopParameterException.Range(nameof(Texture), Texture, -100, 100);
    }

    internal bool IsIdentity => Vibrance == 0 && Saturation == 0 && Clarity == 0 && Dehaze == 0 && Texture == 0;
}

public sealed record DevelopParameters
{
    public WhiteBalanceSettings WhiteBalance { get; init; } = new();
    public ToneSettings Tone { get; init; } = new();
    public PresenceSettings Presence { get; init; } = new();

    /// <summary>The tone curve. Kept non-null so record equality treats "untouched" as one value;
    /// <see cref="ToneCurveOnWire"/> is what carries it in a file.</summary>
    [JsonIgnore]
    public ToneCurveSettings ToneCurve { get; init; } = new();

    /// <summary>HSL per band. See <see cref="ToneCurve"/> for why it is not serialised directly.</summary>
    [JsonIgnore]
    public HslSettings Hsl { get; init; } = new();

    /// <summary>Sharpening and noise reduction (v0.35). See <see cref="ToneCurve"/> for why it is not
    /// serialised directly.</summary>
    [JsonIgnore]
    public DetailSettings Detail { get; init; } = new();

    /// <summary>Post-crop vignetting (v0.36). See <see cref="ToneCurve"/> for why it is not
    /// serialised directly.</summary>
    [JsonIgnore]
    public EffectsSettings Effects { get; init; } = new();

    /// <summary>
    /// The wire shape of <see cref="ToneCurve"/>: null when it equals the default, so the context's
    /// WhenWritingNull omits it and an untouched document saves exactly the develop JSON v0.29 wrote.
    ///
    /// <para>Default EQUALITY, not <see cref="ToneCurveSettings.IsIdentity"/>: a split point moved with
    /// every slider at zero renders as identity but is still the person's setting. Nullable model
    /// members were rejected because record equality would then tell null from new(), and
    /// JsonIgnore(WhenWritingDefault) cannot omit a non-null record. Computed accessors have no backing
    /// field, so this takes no part in the record's equality.</para>
    ///
    /// <para>⚠ "toneCurve" is in <c>DfpDocumentSerializer.KnownDevelopParameterMembers</c>. Without it,
    /// resetting a curve after a reopen would re-splice the old one from the stored section.</para>
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("toneCurve")]
    internal ToneCurveSettings? ToneCurveOnWire
    {
        get => ToneCurve == ToneCurveSettings.Default ? null : ToneCurve;
        init => ToneCurve = value ?? new();
    }

    /// <summary>The wire shape of <see cref="Hsl"/>; see <see cref="ToneCurveOnWire"/>.</summary>
    [JsonInclude]
    [JsonPropertyName("hsl")]
    internal HslSettings? HslOnWire
    {
        get => Hsl == HslSettings.Default ? null : Hsl;
        init => Hsl = value ?? new();
    }

    /// <summary>The wire shape of <see cref="Detail"/>; see <see cref="ToneCurveOnWire"/>. Null when
    /// it equals the default, so a Radius moved with Amount at zero is still saved.</summary>
    [JsonInclude]
    [JsonPropertyName("detail")]
    internal DetailSettings? DetailOnWire
    {
        get => Detail == DetailSettings.Default ? null : Detail;
        init => Detail = value ?? new();
    }

    /// <summary>The wire shape of <see cref="Effects"/>; see <see cref="ToneCurveOnWire"/>.</summary>
    [JsonInclude]
    [JsonPropertyName("effects")]
    internal EffectsSettings? EffectsOnWire
    {
        get => Effects == EffectsSettings.Default ? null : Effects;
        init => Effects = value ?? new();
    }

    /// <summary>
    /// The camera profile this document renders through, as a hex SHA-256 over the profile FILE'S
    /// BYTES, or null for the camera's own embedded matrix.
    ///
    /// <para>PERSISTED, and so deliberately without <see cref="JsonIgnoreAttribute"/> -- unlike the
    /// resolved white-balance values above, which are derived from constants this build may correct
    /// later. It is additive: <c>ReadDevelop</c> preserves members it does not know and refuses only a
    /// HIGHER schema version, so an older build opening a file that carries this reads the rest of the
    /// recipe and re-emits this member untouched. No schema bump.</para>
    ///
    /// <para>A hash rather than a path or a name because a profile is identified by what it contains:
    /// the same profile installed at a different path on another machine must resolve, and a file
    /// replaced under the same name must not. It is NOT the store's index key, which hashes path,
    /// length and last-write time and is portable nowhere -- see
    /// <see cref="Formats.Dcp.CameraProfileSelection.ContentSha256"/>.</para>
    ///
    /// <para>Part of this record's equality, which is what keeps
    /// <c>DevelopCompositeProvider.PlanFor</c>'s cache correct: the plan is keyed on the parameters,
    /// so changing profiles recompiles. Keying on the parsed <c>DcpProfile</c> instead would not work
    /// -- it is a record over arrays, so its equality is reference equality.</para>
    /// </summary>
    public string? CameraProfileId { get; init; }

    /// <summary>
    /// The chosen profile's length in bytes, persisted beside <see cref="CameraProfileId"/> purely so
    /// a reopen can find it AFFORDABLY: resolving a content hash means hashing candidates, and this
    /// rules out all but a handful of a machine's several thousand profiles without opening any. Not
    /// part of the profile's identity -- the hash alone decides that, and a length match is never
    /// accepted on its own.
    ///
    /// <para>Null on a document that names no profile, and on one written before this member existed;
    /// both are correct and merely cost a full pass over the index.</para>
    /// </summary>
    public long? CameraProfileBytes { get; init; }

    /// <summary>
    /// The sections switched off (spec §7.2). Their values stay in the record and in equality; the pipeline
    /// compiles <see cref="WithoutDisabledSections"/>, so a switch on a section holding no change reuses the plan.
    /// <para>Omitted at <see cref="DevelopSections.None"/>, so a document with every section on writes the
    /// develop JSON it wrote before this member existed, byte for byte, and needs no schema bump.</para>
    /// <para>⚠ "disabledSections" is in <c>DfpDocumentSerializer.KnownDevelopParameterMembers</c>. Without
    /// it, switching every section back on after a reopen would re-splice the old value from the stored
    /// section.</para>
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DevelopSections DisabledSections { get; init; }

    public static DevelopParameters Defaults { get; } = new();

    /// <summary>
    /// True when the compiled plan is a byte-for-byte passthrough (spec §3.3). This is behaviour, not
    /// an optimisation: entering Develop must change nothing until a slider moves, and the compare
    /// "before" composite is the source itself. A switched-off section counts as identity (spec §7.2).
    /// </summary>
    [JsonIgnore]
    public bool IsIdentity =>
        (IsDisabled(DevelopSections.WhiteBalance) || WhiteBalance.IsIdentity)
        && (IsDisabled(DevelopSections.Tone) || Tone.IsIdentity)
        && (IsDisabled(DevelopSections.Presence) || Presence.IsIdentity)
        && (IsDisabled(DevelopSections.ToneCurve) || ToneCurve.IsIdentity)
        && (IsDisabled(DevelopSections.Hsl) || Hsl.IsIdentity)
        && (IsDisabled(DevelopSections.Detail) || Detail.IsIdentity)
        && (IsDisabled(DevelopSections.Effects) || Effects.IsIdentity);

    /// <summary>
    /// The derived "isIdentity" member on the wire, kept since v0.18: whether the STORED values are all at
    /// their defaults, ignoring the switches. A build that predates <see cref="DisabledSections"/> ignores
    /// that member and renders the stored values live, so a true here on a file holding a moved section
    /// that is switched off would describe its render wrongly. Nothing in this build reads it back.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("isIdentity")]
    internal bool IsIdentityOnWire
    {
        get =>
            DisabledSections == DevelopSections.None
                ? IsIdentity
                : (this with { DisabledSections = DevelopSections.None }).IsIdentity;
        // The source generator wants a setter for an included member; the value is derived, so a read drops it.
        init { }
    }

    /// <summary>
    /// These parameters as the pipeline renders them: every switched-off section at its defaults and
    /// nothing switched off. The same instance when nothing is off, so an existing document compiles
    /// exactly the record it always did.
    /// </summary>
    internal DevelopParameters WithoutDisabledSections() =>
        DisabledSections == DevelopSections.None
            ? this
            : this with
            {
                WhiteBalance = IsDisabled(DevelopSections.WhiteBalance) ? new() : WhiteBalance,
                Tone = IsDisabled(DevelopSections.Tone) ? new() : Tone,
                Presence = IsDisabled(DevelopSections.Presence) ? new() : Presence,
                ToneCurve = IsDisabled(DevelopSections.ToneCurve) ? new() : ToneCurve,
                Hsl = IsDisabled(DevelopSections.Hsl) ? new() : Hsl,
                Detail = IsDisabled(DevelopSections.Detail) ? new() : Detail,
                Effects = IsDisabled(DevelopSections.Effects) ? new() : Effects,
                DisabledSections = DevelopSections.None,
            };

    private bool IsDisabled(DevelopSections section) => (DisabledSections & section) != 0;

    public void Validate()
    {
        WhiteBalance.Validate();
        Tone.Validate();
        Presence.Validate();
        ToneCurve.Validate();
        Hsl.Validate();
        Detail.Validate();
        Effects.Validate();
    }
}
