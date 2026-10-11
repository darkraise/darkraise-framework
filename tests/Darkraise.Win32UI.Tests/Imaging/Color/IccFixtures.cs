using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests.Color;

/// <summary>
/// The committed ICC profiles under <c>assets/verification/icc</c>, generated once by LittleCMS
/// (see that folder's README).
/// </summary>
internal static class IccFixtures
{
    internal static IReadOnlyList<string> All { get; } =
    [
        "srgb.icc",
        "gamma-1.8.icc",
        "gamma-2.2.icc",
        "gamma-2.6.icc",
        "v2-srgb.icc",
        "v2-gamma-2.2.icc",
        "table-256.icc",
        "para-type1.icc",
        "para-type2.icc",
        "para-type3.icc",
        "para-type4.icc",
        "gray.icc",
        "desc-non-ascii.icc",
        "desc-empty.icc",
        "desc-multilang-us.icc",
        "desc-multilang-gb.icc",
        "desc-multilang-none.icc",
        "bad-truncated.icc",
        "bad-magic.icc",
        "bad-too-many-tags.icc",
        "bad-trc-past-end.icc",
        "bad-trc-zero-size.icc",
        "bad-curve-count.icc",
        "bad-colorant-past-end.icc",
        "bad-colorspace.icc",
    ];

    internal static string Directory() => VerificationAssets.Path("icc");

    internal static string Path(string name) => System.IO.Path.Combine(Directory(), name);

    internal static byte[] Bytes(string name) => File.ReadAllBytes(Path(name));
}
