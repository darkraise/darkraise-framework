using System.Globalization;
using System.IO;
using Darkraise.Imaging.Formats.Raw;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// The Sony ILCE-6400 corpus frame's camera colour as LibRaw 0.21.2 read it (D-IM13), stored as exact
/// float bit patterns so a test compares the same numbers LibRaw produced.
/// </summary>
internal static class RawCameraFixture
{
    internal static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(
            dir!.FullName,
            "assets",
            "verification",
            "raw-fixtures",
            "sony-ilce6400.camera.txt"
        );
    }

    internal static RawCameraColor Read(string path)
    {
        var fields = File.ReadAllLines(path)
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1]);
        static float[] Floats(string text) =>
            [
                .. text.Split(' ')
                    .Select(h =>
                        BitConverter.Int32BitsToSingle(
                            int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                        )
                    ),
            ];
        return new RawCameraColor(
            Floats(fields["camMul"]),
            Floats(fields["preMul"]),
            Floats(fields["rgbCam"]),
            fields["make"],
            fields["model"]
        );
    }
}
