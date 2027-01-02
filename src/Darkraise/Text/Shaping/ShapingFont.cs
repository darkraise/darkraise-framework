using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>
/// A font instance ready for <see cref="TextShaper.Shape"/>: its layout tables are read and checked once, after which it
/// is immutable and may be shared by any number of threads.
/// </summary>
public sealed class ShapingFont
{
    // Plans are cached by script, language, direction and features, at most this many (shaping plan D5).
    private const int MaxCachedPlans = 32;

    private readonly Lock _plansLock = new();
    private readonly Dictionary<string, ShapePlan> _plans = new(StringComparer.Ordinal);
    private readonly Queue<string> _planOrder = new();
    private readonly NominalGlyphs _nominal;

    private ShapingFont(FontInstance instance, ShapingLimits limits, CancellationToken cancellationToken)
    {
        Instance = instance;
        Limits = limits;
        _nominal = new NominalGlyphs(instance.Face);
        var warnings = new List<ShapingWarning>();
        TableReader gsub = Sanitize(
            "GSUB",
            warnings,
            static (s, p) => LayoutTable.Sanitize(s, p, SubstitutionLookups.Sanitize, SubstitutionLookups.Extension),
            cancellationToken
        );
        TableReader gpos = Sanitize(
            "GPOS",
            warnings,
            static (s, p) => LayoutTable.Sanitize(s, p, PositioningLookups.Sanitize, PositioningLookups.Extension),
            cancellationToken
        );
        TableReader gdef = Sanitize("GDEF", warnings, GlyphDefinitionTable.Sanitize, cancellationToken);
        Gsub = Build("GSUB", warnings, () => LayoutTable.Create(gsub)) ?? LayoutTable.Empty;
        Gpos = Build("GPOS", warnings, () => LayoutTable.Create(gpos)) ?? LayoutTable.Empty;
        Gdef =
            Build("GDEF", warnings, () => GlyphDefinitionTable.Create(gdef, gsub.Length, gpos.Length))
            ?? GlyphDefinitionTable.Empty;
        Kern = KernTable.Load(
            Face.TryGetTable("kern", out ReadOnlyMemory<byte> kern) ? kern : default,
            Face.GlyphCount,
            warnings,
            cancellationToken
        );
        Deltas = CreateDeltas(gdef, warnings, cancellationToken);
        GsubVariations = FindVariations("GSUB", Gsub, warnings, cancellationToken);
        GposVariations = FindVariations("GPOS", Gpos, warnings, cancellationToken);
        Warnings = warnings;
    }

    /// <summary>The font instance glyphs and advances come from.</summary>
    public FontInstance Instance { get; }

    /// <summary>The limits shaping with this font works under.</summary>
    public ShapingLimits Limits { get; }

    /// <summary>The tables, or parts of them, left out because they are damaged.</summary>
    public IReadOnlyList<ShapingWarning> Warnings { get; }

    internal FontFace Face => Instance.Face;

    internal GlyphDefinitionTable Gdef { get; }

    internal LayoutTable Gsub { get; }

    internal LayoutTable Gpos { get; }

    // The instance's location in 2.14 units and the deltas GDEF's variation store gives there.
    internal VariationDeltas Deltas { get; }

    // hb_ot_shape_plan_key_t::variations_index: the FeatureVariations record each table applies at the location.
    internal int GsubVariations { get; }

    internal int GposVariations { get; }

    // The legacy kern table (D10), Empty when the font has none or it is damaged.
    internal KernTable Kern { get; }

    internal bool HasKerning => Kern.HasData;

    /// <summary>
    /// Reads and checks a font instance's <c>GDEF</c>, <c>GSUB</c>, <c>GPOS</c> and <c>kern</c> tables. A damaged table is left out
    /// with a <see cref="ShapingWarning"/>, so text still shapes with the rest.
    /// </summary>
    /// <param name="instance">The font instance, at the variation location to shape at.</param>
    /// <param name="limits">The limits, or null for <see cref="ShapingLimits.Default"/>.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The font.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static ShapingFont Create(
        FontInstance instance,
        ShapingLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(instance);
        cancellationToken.ThrowIfCancellationRequested();
        return new ShapingFont(instance, limits ?? ShapingLimits.Default, cancellationToken);
    }

    // get_nominal_glyph: the glyph of a character, through the cmap HarfBuzz picks.
    internal bool TryGetNominalGlyph(int codePoint, out int glyph) => _nominal.TryGetNominal(codePoint, out glyph);

    internal bool HasGlyph(int codePoint) => _nominal.TryGetNominal(codePoint, out _);

    internal bool TryGetVariationGlyph(int codePoint, int variationSelector, out int glyph)
    {
        if (_nominal.TryGetVariation(codePoint, variationSelector, out glyph))
        {
            return true;
        }

        return false;
    }

    // The plan for a run, from the cache or built under the call's budget; a plan with features over part of the text
    // is not cached, as HarfBuzz's.
    internal ShapePlan GetPlan(
        ShapingDirection direction,
        UnicodeScript script,
        string? language,
        IReadOnlyList<FontFeature> features,
        ShapingBuffer budget
    )
    {
        bool cacheable = true;
        var key = new System.Text.StringBuilder();
        key.Append((int)direction).Append('|').Append((uint)script).Append('|').Append(language).Append('|');
        foreach (FontFeature feature in features)
        {
            cacheable &= feature.IsGlobal;
            key.Append(feature.Tag).Append('=').Append(feature.Value).Append(';');
        }

        string name = key.ToString();
        if (cacheable)
        {
            lock (_plansLock)
            {
                if (_plans.TryGetValue(name, out ShapePlan? cached))
                {
                    return cached;
                }
            }
        }

        ShapePlan plan = ShapePlan.Create(this, direction, script, language, features, budget);
        if (cacheable)
        {
            lock (_plansLock)
            {
                if (_plans.TryAdd(name, plan))
                {
                    _planOrder.Enqueue(name);
                    if (_planOrder.Count > MaxCachedPlans)
                    {
                        _plans.Remove(_planOrder.Dequeue());
                    }
                }
            }
        }

        return plan;
    }

    // The accelerator's reference_table: the sanitized table, or an empty one when it is absent or dropped.
    private TableReader Sanitize(
        string tag,
        List<ShapingWarning> warnings,
        SanitizeFunc root,
        CancellationToken cancellationToken
    )
    {
        if (!Face.TryGetTable(tag, out ReadOnlyMemory<byte> data) || data.IsEmpty)
        {
            return new TableReader(ReadOnlyMemory<byte>.Empty, tag);
        }

        ReadOnlyMemory<byte>? sane = Sanitizer.Run(
            data,
            tag,
            Limits.SanitizeCap(data.Length),
            root,
            out int repairs,
            cancellationToken
        );
        if (sane is null)
        {
            warnings.Add(new ShapingWarning(tag, $"The {tag.TrimEnd()} table is damaged and was left out."));
            return new TableReader(ReadOnlyMemory<byte>.Empty, tag);
        }

        if (repairs != 0)
        {
            warnings.Add(new ShapingWarning(tag, $"{repairs} damaged offsets of the {tag.TrimEnd()} table were set to Null."));
        }

        return new TableReader(sane.Value, tag);
    }

    // The deltas at the instance's location: GDEF's ItemVariationStore through the font module's reader, its region
    // pass under the token. A store that is damaged or passes the table's budget is left out with a warning, and its
    // VariationIndex tables and ConditionValue conditions then read a delta of 0, as with no store.
    private VariationDeltas CreateDeltas(TableReader gdef, List<ShapingWarning> warnings, CancellationToken cancellationToken)
    {
        ReadOnlySpan<float> location = Instance.Location;
        if (location.IsEmpty)
        {
            return VariationDeltas.None;
        }

        int[] coords = new int[location.Length];
        float[] rounded = new float[location.Length];
        for (int i = 0; i < coords.Length; i++)
        {
            coords[i] = VariationDeltas.ToF2Dot14(location[i]);
            rounded[i] = coords[i] / 16384f;
        }

        int offset = Gdef.VariationStoreOffset;
        if (offset == 0)
        {
            return new VariationDeltas(coords, null, []);
        }

        try
        {
            // The store is held to the budget the table is checked under: MaxSanitizeFactor times the table's length.
            var budget = new FontLimits
            {
                MaxDecompressedBytes = (int)Math.Min(int.MaxValue, Limits.SanitizeCap(gdef.Data.Length)),
            };
            var store = Fonts.Variations.ItemVariationStore.Parse(
                gdef.Data[offset..],
                new LoadContext(budget, cancellationToken)
            );
            return new VariationDeltas(coords, store, store.GetScales(rounded, cancellationToken));
        }
        catch (Exception exception) when (exception is MalformedFileException or LimitExceededException)
        {
            warnings.Add(new ShapingWarning("GDEF", $"The variation store of the GDEF table was left out: {exception.Message}"));
            return new VariationDeltas(coords, null, []);
        }
    }

    private int FindVariations(string tag, LayoutTable table, List<ShapingWarning> warnings, CancellationToken cancellationToken)
    {
        try
        {
            return table.FindVariationsIndex(Deltas, cancellationToken);
        }
        catch (MalformedFileException exception)
        {
            warnings.Add(new ShapingWarning(tag, exception.Message));
            return LayoutTable.NoVariations;
        }
    }

    private static T? Build<T>(string tag, List<ShapingWarning> warnings, Func<T> build)
        where T : class
    {
        try
        {
            return build();
        }
        catch (MalformedFileException exception)
        {
            warnings.Add(new ShapingWarning(tag, exception.Message));
            return null;
        }
    }
}
