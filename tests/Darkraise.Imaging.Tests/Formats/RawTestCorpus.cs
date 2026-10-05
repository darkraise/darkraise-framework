using System.IO;
using Darkraise.Imaging.Formats.Raw;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Raw inputs for engine tests (D-IM13). <see cref="SonyArw"/> and <see cref="SonyArwPath"/> are a
/// stand-in that <see cref="FixtureRawDecoder"/> decodes to the Sony frame's real camera colour; tests
/// of LibRaw itself use <see cref="RealSonyArw"/>, the tracked 25 MB frame.
/// </summary>
internal static class RawTestCorpus
{
    private static readonly Lazy<string> StandInPath = new(() =>
    {
        string path = Path.Combine(AppContext.BaseDirectory, "raw-standin-sony-ilce6400.arw");
        File.WriteAllBytes(path, SonyArw());
        return path;
    });

    internal static byte[] SonyArw() => FixtureRawDecoder.StandIn("sony-ilce6400");

    internal static string SonyArwPath() => StandInPath.Value;

    internal static RawCameraColor Camera => FixtureRawDecoder.Camera;

    internal static byte[] RealSonyArw() => File.ReadAllBytes(RealSonyArwPath());

    internal static string RealSonyArwPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets/verification/corpus/raw/sony-ilce6400.arw");
    }
}
