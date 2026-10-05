using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class IccProfileRegistryTests
{
    [Fact]
    public void ARegisteredProfile_ResolvesToItself_NotToBuiltInSRgb()
    {
        // The discriminator: a registered profile carries its ICC bytes, and the built-in sRGB that
        // the unknown-id fallback returns does not. Without the registry the lookup silently hands
        // back the built-in and the embedded profile's primaries are lost.
        using var engine = new ColorEngine();
        var registered = engine.RegisterProfile(IccTestProfiles.SRgb());

        Assert.True(engine.TryGetProfile(registered.Id, out var resolved));
        Assert.False(resolved.IccBytes.IsEmpty);
        Assert.Same(registered, resolved);
    }

    [Fact]
    public void TheBuiltIns_StillResolveByTheirOwnIds()
    {
        using var engine = new ColorEngine();

        Assert.True(engine.TryGetProfile(ColorProfile.SRgb.Id, out var srgb));
        Assert.Same(ColorProfile.SRgb, srgb);
        Assert.True(engine.TryGetProfile(ColorProfile.DisplayP3.Id, out var p3));
        Assert.Same(ColorProfile.DisplayP3, p3);
    }

    [Fact]
    public void AnUnknownId_IsReportedMissing_RatherThanQuietlySubstituted()
    {
        using var engine = new ColorEngine();

        Assert.False(engine.TryGetProfile(new ColorProfileId("no such profile"), out var missing));
        Assert.Null(missing);
    }

    [Fact]
    public void TwoProfilesSharingADescription_AreStillTwoProfiles()
    {
        // S7-04e. Identity is a CONTENT hash of the ICC bytes (doc 03), not the description tag —
        // because the description is not unique. lcms2 calls every profile it synthesises
        // "RGB built-in", and plenty of real-world vendors ship non-identical profiles all described
        // "sRGB IEC61966-2.1". Keyed on the description, the second registration silently handed back
        // the FIRST profile and the document rendered and exported through the wrong primaries and the
        // wrong curve — a silent wrong answer, measured before this was fixed.
        using var engine = new ColorEngine();

        var soft = engine.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(1.8));
        var hard = engine.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));

        Assert.Equal(soft.Description, hard.Description); // the collision the old id had
        Assert.NotEqual(soft.Id, hard.Id);
        Assert.True(engine.TryGetProfile(soft.Id, out var resolvedSoft));
        Assert.True(engine.TryGetProfile(hard.Id, out var resolvedHard));
        Assert.Same(soft, resolvedSoft);
        Assert.Same(hard, resolvedHard);
    }

    [Fact]
    public void TheIdIsDerivedFromTheBytes_NotFromTheDescription()
    {
        // The dedup the registry depends on still has to work: byte-identical profiles must share one
        // id, or every re-open of the same document would register a new entry and a new transform.
        using var engine = new ColorEngine();
        byte[] bytes = IccTestProfiles.SRgb();

        var first = ColorEngine.LoadProfile(bytes);
        var second = ColorEngine.LoadProfile(bytes.ToArray()); // a distinct array, same content

        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(first.Description, first.Id.Name); // the id is not the display name
    }

    [Fact]
    public void RegisteringTheSameProfileTwice_KeepsTheFirstInstance()
    {
        // Replacing it would leave already-cached transforms built from an instance the registry no
        // longer hands out, so the same id could mean two different matrices.
        using var engine = new ColorEngine();

        var first = engine.RegisterProfile(IccTestProfiles.SRgb());
        var second = engine.RegisterProfile(IccTestProfiles.SRgb());

        Assert.Same(first, second);
    }

    [Fact]
    public void ARegisteredProfile_IsUsableAsATransformEndpoint()
    {
        using var engine = new ColorEngine();
        var registered = engine.RegisterProfile(IccTestProfiles.SRgb());

        var transform = engine.GetTransform(
            new ColorTransformKey(
                registered.Id,
                ColorProfile.DisplayP3.Id,
                PixelLayout.Bgra8Straight
            )
        );

        // Registered sRGB to Display P3 is a real conversion, so it must not collapse to identity.
        Assert.False(transform.IsIdentity);
    }
}
