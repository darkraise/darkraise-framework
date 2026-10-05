using System.IO;
using Darkraise.Imaging.Formats.Raw;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Raw inputs for engine tests (D-IM13). <see cref="SonyArw"/> and <see cref="SonyArwPath"/> are a
/// stand-in that <see cref="FixtureRawDecoder"/> decodes to the Sony frame's real camera colour; the real
/// frame stays in darkfoto with LibRaw (D-IM8).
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
}
