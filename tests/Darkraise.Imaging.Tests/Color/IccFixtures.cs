using System.IO;

namespace Darkraise.Imaging.Tests.Color;

/// <summary>
/// The committed ICC profiles under <c>assets/verification/icc</c>, generated once by LittleCMS
/// (see that folder's README). Located by walking up to <c>assets</c>, as the corpus helpers do.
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

    internal static string Directory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            dir is not null
            && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "assets"))
        )
            dir = dir.Parent;
        return System.IO.Path.Combine(dir!.FullName, "assets", "verification", "icc");
    }

    internal static string Path(string name) => System.IO.Path.Combine(Directory(), name);

    internal static byte[] Bytes(string name) => File.ReadAllBytes(Path(name));
}
