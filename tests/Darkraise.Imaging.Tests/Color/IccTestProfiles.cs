namespace Darkraise.Imaging.Tests.Color;

// Real ICC bytes from the committed LittleCMS-generated fixtures (assets/verification/icc), so the
// tests parse genuine profiles without a native dependency.
internal static class IccTestProfiles
{
    public static byte[] SRgb() => IccFixtures.Bytes("srgb.icc");

    /// <summary>
    /// An RGB profile with sRGB's published primaries and white point but a PURE GAMMA transfer
    /// curve. Sharing sRGB's primaries is the point: the matrix between this and the built-in sRGB is
    /// the identity, so a transform between them isolates the transfer curve from the matrix.
    /// </summary>
    public static byte[] SRgbPrimariesWithGamma(double gamma) =>
        gamma switch
        {
            1.8 => IccFixtures.Bytes("gamma-1.8.icc"),
            2.2 => IccFixtures.Bytes("gamma-2.2.icc"),
            2.6 => IccFixtures.Bytes("gamma-2.6.icc"),
            _ => throw new ArgumentOutOfRangeException(
                nameof(gamma),
                gamma,
                "No committed fixture has this gamma."
            ),
        };
}
