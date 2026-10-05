namespace Darkraise.Imaging.Develop;

/// <summary>Which groups a preset carries. Flags rather than four bools so a capture request and a
/// preset's contents are the same shape and can be compared directly.</summary>
[Flags]
public enum DevelopPresetGroups
{
    None = 0,
    WhiteBalance = 1,
    Tone = 2,
    Presence = 4,
    CameraProfile = 8,

    /// <summary>
    /// Exposure, deliberately SEPARATE from <see cref="Tone"/> even though
    /// <see cref="ToneSettings.ExposureEv"/> lives inside that record.
    ///
    /// <para>Exposure is a per-photograph correction, not a look. When it rode along inside Tone, every
    /// shipped starter reset it to zero on apply — they omit it, and an omitted value deserialises to
    /// the default — so a person who had corrected exposure and then clicked Vivid watched that
    /// correction vanish with no notice. Splitting it makes a tone capture structurally incapable of
    /// carrying exposure, and lets someone who genuinely wants a push-two-stops preset ask for one.</para>
    /// </summary>
    Exposure = 16,

    /// <summary>The tone curve: parametric sliders, split points and all four point curves, replaced as
    /// one group (D46, D66).</summary>
    ToneCurve = 32,

    /// <summary>HSL across all eight bands, replaced as one group (D66).</summary>
    Hsl = 64,

    /// <summary>Sharpening and noise reduction, replaced as one group (D107).</summary>
    Detail = 128,

    /// <summary>Post-crop vignetting, replaced as one group (D118).</summary>
    Effects = 256,
}

/// <summary>
/// The source kind a preset's white balance was captured from (spec §3.8). Not cosmetic, and not for
/// the reason first written here: both kinds read the stored temperature and tint as a STATED
/// ILLUMINANT — a raw source neutralises through <c>RawColorMath.GainsFor</c> over its own camera
/// matrix, a rendered source through a Bradford adaptation (<c>WhiteBalanceMath.AdaptationFor</c>,
/// which never runs on raw) — and neither derives the number from camera gains. What makes the same
/// number a different picture is that tint zero sits on the Planckian locus for raw
/// (<c>RobertsonLocus</c>) and on the daylight locus for rendered above roughly 4000 K, about nine tint
/// units apart, and that camera-space gains and an adaptation of rendered pixels do not agree on a
/// neutral even where the loci do. Raw-to-raw across different camera bodies is fine: the gains are
/// re-derived through the target document's own matrix.
/// </summary>
public enum DevelopPresetSourceKind
{
    /// <summary>Carries no white balance, so no kind can conflict.</summary>
    Any,
    Raw,
    Rendered,
}

/// <summary>
/// A profile chosen by a preset. Nullable as a whole AND nullable in its <see cref="Id"/>, and the two
/// mean different things: an absent slot does not touch the document's profile, while a present slot
/// with a null id selects the camera's own embedded matrix — a choice the picker offers today and one
/// a preset would otherwise have no way to express.
/// </summary>
public sealed record DevelopPresetCameraProfile(string? Id, long? Bytes);

/// <summary>
/// The tone controls a preset's Tone group carries — every member of <see cref="ToneSettings"/> EXCEPT
/// <see cref="ToneSettings.ExposureEv"/>, which is its own group (<see cref="DevelopPresetGroups.Exposure"/>).
///
/// <para>A separate record rather than a nullable field inside the parameters' own: this way a tone
/// capture CANNOT carry exposure by construction, so the reset that shipped in v0.24 cannot come back
/// through a future edit that forgets the rule. The cost is one small record shaped like five sixths of
/// its neighbour, which is the honest price of the guarantee.</para>
/// </summary>
public sealed record DevelopPresetTone
{
    public double Contrast { get; init; }
    public double Highlights { get; init; }
    public double Shadows { get; init; }
    public double Whites { get; init; }
    public double Blacks { get; init; }

    public static DevelopPresetTone From(ToneSettings tone)
    {
        ArgumentNullException.ThrowIfNull(tone);
        return new()
        {
            Contrast = tone.Contrast,
            Highlights = tone.Highlights,
            Shadows = tone.Shadows,
            Whites = tone.Whites,
            Blacks = tone.Blacks,
        };
    }

    /// <summary><paramref name="current"/> with these five substituted. Exposure is untouched because
    /// this record has none to give — which is the whole point.</summary>
    public ToneSettings AppliedTo(ToneSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return current with
        {
            Contrast = Contrast,
            Highlights = Highlights,
            Shadows = Shadows,
            Whites = Whites,
            Blacks = Blacks,
        };
    }

    /// <summary>Validated through <see cref="ToneSettings"/>'s own ranges rather than a second copy of
    /// them, against a record whose exposure is the default — the exposure a preset carries is range
    /// checked separately, where it now lives.</summary>
    internal void Validate() => AppliedTo(new ToneSettings()).Validate();
}

/// <summary>
/// A named subset of <see cref="DevelopParameters"/> (FR-DEV-04, decision D46). A null group slot means
/// "does not touch this group" — the whole of the subset semantics, with no parallel presence flags to
/// drift out of step with the values beside them.
/// </summary>
public sealed record DevelopPreset
{
    public int SchemaVersion { get; init; } = 1;
    public string Name { get; init; } = "";
    public WhiteBalanceSettings? WhiteBalance { get; init; }
    public DevelopPresetTone? Tone { get; init; }
    public PresenceSettings? Presence { get; init; }
    public DevelopPresetCameraProfile? CameraProfile { get; init; }
    public ToneCurveSettings? ToneCurve { get; init; }
    public HslSettings? Hsl { get; init; }
    public DetailSettings? Detail { get; init; }
    public EffectsSettings? Effects { get; init; }

    /// <summary>The exposure this preset sets, or null when it does not touch exposure at all. Its own
    /// slot rather than a member of <see cref="Tone"/> — see <see cref="DevelopPresetGroups.Exposure"/>
    /// for why. Nulls are omitted on the wire, so a preset that does not carry exposure has no
    /// exposure key, and an older file that never had one reads as "do not touch".</summary>
    public double? ExposureEv { get; init; }

    public DevelopPresetSourceKind SourceKind { get; init; } = DevelopPresetSourceKind.Any;

    public DevelopPresetGroups Groups =>
        (WhiteBalance is null ? 0 : DevelopPresetGroups.WhiteBalance)
        | (Tone is null ? 0 : DevelopPresetGroups.Tone)
        | (Presence is null ? 0 : DevelopPresetGroups.Presence)
        | (CameraProfile is null ? 0 : DevelopPresetGroups.CameraProfile)
        | (ExposureEv is null ? 0 : DevelopPresetGroups.Exposure)
        | (ToneCurve is null ? 0 : DevelopPresetGroups.ToneCurve)
        | (Hsl is null ? 0 : DevelopPresetGroups.Hsl)
        | (Detail is null ? 0 : DevelopPresetGroups.Detail)
        | (Effects is null ? 0 : DevelopPresetGroups.Effects);

    /// <summary>
    /// <paramref name="current"/> with each carried group substituted. Total and pure: no session, no
    /// document, no file — which is what lets the subset semantics be proved directly rather than
    /// inferred from what the canvas did.
    /// </summary>
    public DevelopParameters AppliedTo(DevelopParameters current) =>
        AppliedTo(current, DevelopPresetSourceKind.Any).Parameters;

    /// <summary>
    /// As <see cref="AppliedTo(DevelopParameters)"/>, but refuses the white-balance group when the
    /// preset and the document disagree about source kind (spec §3.8).
    /// </summary>
    public DevelopPresetApplication AppliedTo(
        DevelopParameters current,
        DevelopPresetSourceKind documentKind
    )
    {
        ArgumentNullException.ThrowIfNull(current);
        // Any on either side means nothing can conflict: a preset carrying no white balance has no
        // kind, and a caller that does not know the document's kind must not silently refuse.
        bool skip =
            WhiteBalance is not null
            && SourceKind != DevelopPresetSourceKind.Any
            && documentKind != DevelopPresetSourceKind.Any
            && SourceKind != documentKind;

        var next = current;
        if (WhiteBalance is { } wb && !skip)
            next = next with { WhiteBalance = wb };
        // Tone first, then exposure: the tone substitution preserves whatever exposure the document
        // holds, and an explicitly captured exposure then overrides it. Reversing these would let a
        // tone group silently undo the exposure the person asked the preset to set.
        if (Tone is { } tone)
            next = next with { Tone = tone.AppliedTo(next.Tone) };
        if (ExposureEv is { } exposure)
            next = next with { Tone = next.Tone with { ExposureEv = exposure } };
        if (Presence is { } presence)
            next = next with { Presence = presence };
        if (CameraProfile is { } profile)
            next = next with { CameraProfileId = profile.Id, CameraProfileBytes = profile.Bytes };
        if (ToneCurve is { } toneCurve)
            next = next with { ToneCurve = toneCurve };
        if (Hsl is { } hsl)
            next = next with { Hsl = hsl };
        if (Detail is { } detail)
            next = next with { Detail = detail };
        if (Effects is { } effects)
            next = next with { Effects = effects };
        return new(next, skip);
    }

    public static DevelopPreset Capture(
        DevelopParameters parameters,
        DevelopPresetGroups groups,
        string name,
        DevelopPresetSourceKind sourceKind
    )
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(name);
        return new DevelopPreset
        {
            Name = name,
            SourceKind = groups.HasFlag(DevelopPresetGroups.WhiteBalance)
                ? sourceKind
                : DevelopPresetSourceKind.Any,
            WhiteBalance = groups.HasFlag(DevelopPresetGroups.WhiteBalance)
                ? parameters.WhiteBalance
                : null,
            Tone = groups.HasFlag(DevelopPresetGroups.Tone)
                ? DevelopPresetTone.From(parameters.Tone)
                : null,
            ExposureEv = groups.HasFlag(DevelopPresetGroups.Exposure)
                ? parameters.Tone.ExposureEv
                : null,
            Presence = groups.HasFlag(DevelopPresetGroups.Presence) ? parameters.Presence : null,
            CameraProfile = groups.HasFlag(DevelopPresetGroups.CameraProfile)
                ? new DevelopPresetCameraProfile(
                    parameters.CameraProfileId,
                    parameters.CameraProfileBytes
                )
                : null,
            ToneCurve = groups.HasFlag(DevelopPresetGroups.ToneCurve) ? parameters.ToneCurve : null,
            Hsl = groups.HasFlag(DevelopPresetGroups.Hsl) ? parameters.Hsl : null,
            Detail = groups.HasFlag(DevelopPresetGroups.Detail) ? parameters.Detail : null,
            Effects = groups.HasFlag(DevelopPresetGroups.Effects) ? parameters.Effects : null,
        };
    }

    /// <summary>
    /// Validates only the groups this preset carries, through the same per-group validators the
    /// parameters already use — so a preset can never hold a value the engine would reject, including
    /// the finiteness check v0.23 put ahead of the white-balance mode gate.
    /// </summary>
    public void Validate()
    {
        WhiteBalance?.Validate();
        Tone?.Validate();
        Presence?.Validate();
        ToneCurve?.Validate();
        Hsl?.Validate();
        Detail?.Validate();
        Effects?.Validate();
        if (ExposureEv is { } exposure)
            DevelopParameterException.Range(nameof(ExposureEv), exposure, -5, 5);
    }
}

/// <summary>The outcome of applying a preset: the parameters, and whether the white-balance group was
/// refused because the preset and the document disagree about source kind (spec §3.8). A bool rather
/// than a thrown exception because skipping one group is a partial success the person is told about,
/// not a failure to apply the preset.</summary>
public readonly record struct DevelopPresetApplication(
    DevelopParameters Parameters,
    bool WhiteBalanceSkipped
);
