namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Text;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;

internal static class ScmlFixtures
{
    public const string FileName = "fixture.scml";

    public static string Write(string dir, string scmlText, params (string RelativePath, int Width, int Height)[] images)
    {
        Directory.CreateDirectory(dir);
        string scml = Path.Combine(dir, FileName);
        File.WriteAllText(scml, scmlText, new UTF8Encoding(false));
        for (int n = 0; n < images.Length; n++)
        {
            var (relative, width, height) = images[n];
            string path = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bgra = new byte[width * height * 4];
            for (int i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = 200;
                bgra[i + 1] = (byte)(60 + 20 * n);
                bgra[i + 2] = (byte)(255 - 30 * n);
                bgra[i + 3] = 255;
            }
            File.WriteAllBytes(path, PngEncoder.Encode(bgra, new SizeI(width, height), TileFormat.Bgra8));
        }
        return scml;
    }
}
