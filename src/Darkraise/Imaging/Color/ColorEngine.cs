using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Imaging.Color;

// One instance per EngineRuntime (doc 03 §Profiles and the ColorEngine): the built-in RGB working
// profiles, ICC profile loading through ColorProfile.Parse, and a cached transform between
// profiles. IDisposable so display transforms can own state behind the same type (a no-op today).
public sealed class ColorEngine : IDisposable
{
    // What a document's transform has always been: the source's curves, one matrix and the target's curves. Between
    // two working profiles ColorTransform.Create computes exactly that for this intent without compensation.
    private static readonly ColorConversionOptions WorkingOptions = new()
    {
        Intent = RenderingIntent.RelativeColorimetric,
        BlackPointCompensation = false,
    };

    private readonly ConcurrentDictionary<ColorTransformKey, ColorTransform> _cache = new();

    // Profiles parsed from embedded ICC bytes, keyed by their own id. Without this every loaded
    // profile resolves to sRGB below and its primaries are silently discarded.
    private readonly ConcurrentDictionary<ColorProfileId, ColorProfile> _loaded = new();

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the ColorEngine instance API (callers write Runtime.Color.SRgb)."
    )]
    public ColorProfile SRgb => ColorProfile.SRgb;

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the ColorEngine instance API (callers write Runtime.Color.AdobeRgbCompatible)."
    )]
    public ColorProfile AdobeRgbCompatible => ColorProfile.AdobeRgbCompatible;

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the ColorEngine instance API (callers write Runtime.Color.DisplayP3)."
    )]
    public ColorProfile DisplayP3 => ColorProfile.DisplayP3;

    public ColorTransform GetTransform(ColorTransformKey key) => _cache.GetOrAdd(key, Build);

    /// <summary>
    /// Parses embedded ICC bytes and registers the profile so its id resolves in later transforms.
    /// Re-registering the same profile returns the first instance rather than replacing it, keeping
    /// cached transforms consistent with the profile they were built from.
    /// </summary>
    /// <exception cref="UnsupportedFormatException">
    /// The profile is not a matrix RGB profile, the only kind a document works in.
    /// </exception>
    public ColorProfile RegisterProfile(ReadOnlyMemory<byte> iccBytes) => EnsureRegistered(LoadProfile(iccBytes));

    /// <summary>
    /// Makes an already-parsed profile resolvable by its id, returning the instance the registry ends
    /// up holding. <see cref="LoadProfile"/> is public and static and does NOT register, while
    /// <c>Resolve</c> silently substitutes sRGB for an unknown id — so a caller that converts a
    /// document to a loaded-but-unregistered profile would convert every pixel into sRGB while tagging
    /// the document with the profile's id, and the wrong transform would then be cached under that key.
    /// A profile that is not a matrix RGB profile is refused: every transform here reads the matrix and
    /// the tone curves of both its profiles.
    /// </summary>
    internal ColorProfile EnsureRegistered(ColorProfile profile)
    {
        if (!profile.IsMatrixShaper)
        {
            throw new UnsupportedFormatException(
                $"'{profile.Description}' is not a matrix RGB profile, so it cannot be a document's working profile."
            );
        }
        return profile.IccBytes.IsEmpty ? profile : _loaded.GetOrAdd(profile.Id, profile);
    }

    /// <summary>Looks up a registered or built-in profile by id.</summary>
    public bool TryGetProfile(ColorProfileId id, [NotNullWhen(true)] out ColorProfile? profile)
    {
        if (_loaded.TryGetValue(id, out profile))
        {
            return true;
        }

        profile =
            id == ColorProfile.SRgb.Id ? ColorProfile.SRgb
            : id == ColorProfile.AdobeRgbCompatible.Id ? ColorProfile.AdobeRgbCompatible
            : id == ColorProfile.DisplayP3.Id ? ColorProfile.DisplayP3
            : null;
        return profile is not null;
    }

    /// <summary>
    /// Parses embedded ICC bytes into a profile (FR-COLR-02), as <see cref="ColorProfile.Parse"/> does. It
    /// does not register the profile, and reads kinds that cannot be registered: only a matrix RGB profile
    /// (<see cref="ColorProfile.IsMatrixShaper"/>) can be a document's working profile.
    /// </summary>
    public static ColorProfile LoadProfile(ReadOnlyMemory<byte> iccBytes) => ColorProfile.Parse(iccBytes);

    private ColorTransform Build(ColorTransformKey key) =>
        ColorTransform.Create(Resolve(key.From), key.Format, Resolve(key.To), key.Format, WorkingOptions);

    // Registered ICC profiles win over the built-ins so a document tagged with an embedded profile
    // transforms through its real primaries. An id that is still unknown falls back to sRGB rather
    // than throwing, because a transform is requested on the render path where refusing to draw is
    // worse than drawing untagged.
    private ColorProfile Resolve(ColorProfileId id) => TryGetProfile(id, out var profile) ? profile : ColorProfile.SRgb;

    public void Dispose() { }
}
