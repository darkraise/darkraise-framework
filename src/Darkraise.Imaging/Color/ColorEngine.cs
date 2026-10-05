using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Imaging.Color;

// One instance per EngineRuntime (doc 03 §Profiles and the ColorEngine): the built-in RGB working
// profiles, ICC profile loading through the managed IccProfileReader, and a cached transform between
// profiles. IDisposable so display transforms can own state behind the same type (a no-op today).
public sealed class ColorEngine : IDisposable
{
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
    public ColorProfile RegisterProfile(ReadOnlyMemory<byte> iccBytes)
    {
        var parsed = LoadProfile(iccBytes);
        return _loaded.GetOrAdd(parsed.Id, parsed);
    }

    /// <summary>
    /// Makes an already-parsed profile resolvable by its id, returning the instance the registry ends
    /// up holding. <see cref="LoadProfile"/> is public and static and does NOT register, while
    /// <c>Resolve</c> silently substitutes sRGB for an unknown id — so a caller that converts a
    /// document to a loaded-but-unregistered profile would convert every pixel into sRGB while tagging
    /// the document with the profile's id, and the wrong transform would then be cached under that key.
    /// </summary>
    internal ColorProfile EnsureRegistered(ColorProfile profile) =>
        profile.IccBytes.IsEmpty ? profile : _loaded.GetOrAdd(profile.Id, profile);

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
    /// Parses embedded ICC bytes into a profile (FR-COLR-02). Matrix-shaper RGB profiles only for
    /// now: LUT-based profiles carry no colorant tags and are reported as unsupported rather than
    /// silently resolved to sRGB.
    /// </summary>
    public static ColorProfile LoadProfile(ReadOnlyMemory<byte> iccBytes) =>
        IccProfileReader.Read(iccBytes);

    private ColorTransform Build(ColorTransformKey key)
    {
        var from = Resolve(key.From);
        var to = Resolve(key.To);
        if (from.Id == to.Id)
            return new ColorTransform(
                Matrix3.Identity,
                isIdentity: true,
                key.Layout,
                from.Trc,
                to.Trc
            ); // export fast path
        var srcToDst = to.RgbToXyz.Inverse().Multiply(from.RgbToXyz); // src-linear -> XYZ -> dest-linear
        return new ColorTransform(srcToDst, isIdentity: false, key.Layout, from.Trc, to.Trc);
    }

    // Registered ICC profiles win over the built-ins so a document tagged with an embedded profile
    // transforms through its real primaries. An id that is still unknown falls back to sRGB rather
    // than throwing, because a transform is requested on the render path where refusing to draw is
    // worse than drawing untagged.
    private ColorProfile Resolve(ColorProfileId id) =>
        TryGetProfile(id, out var profile) ? profile : ColorProfile.SRgb;

    public void Dispose() { }
}
