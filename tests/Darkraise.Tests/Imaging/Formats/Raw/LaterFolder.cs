using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// Formats/Raw/LibRaw can be left out of a build. The facts of these cases are numbers that only LibRaw has, so a build
// without the folder gives them by dcraw's rules.
internal static class LaterFolder
{
    private static readonly HashSet<string> s_cases =
    [
        "canon-eos-250d",
        "canon-eos-5d-mark-ii",
        "canon-eos-5ds",
        "canon-powershot-g12",
        "canon-powershot-sx70-hs",
        "fujifilm-finepix-s2pro",
        "fujifilm-finepix-s5000",
        "fujifilm-x-t10",
        "fujifilm-x-t3",
        "fujifilm-x-t50",
        "hasselblad-x1d",
        "kodak-dcs520c",
        "kodak-dcs760c",
        "kodak-p880",
        "nikon-coolpix-p7700",
        "pentax-k-1-mark-ii",
        "sony-ilce-7s",
    ];

    public static bool IsPresent { get; } = CameraTable.TryFind("Kodak", "PIXPRO AZ901", out _);

    public static void SkipWithout(string id) =>
        Assert.SkipUnless(IsPresent || !s_cases.Contains(id), "The build has none of LibRaw's numbers.");
}
