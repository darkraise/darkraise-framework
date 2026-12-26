using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Dlender;

/// <summary>Writes a command's files into its folder, each beside its target first, so that a failed run leaves the last one whole.</summary>
internal sealed class OutputFiles(string? folder)
{
    private readonly string _folder = Path.GetFullPath(folder ?? "dlender-out");

    /// <summary>What was written: a name for each file and its path.</summary>
    public Dictionary<string, string> Written { get; } = [];

    public void WritePicture(string name, string file, PixelBuffer picture) =>
        Write(
            name,
            file,
            stream => CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], stream, new EncoderOptions())
        );

    public void Write(string name, string file, Action<Stream> write)
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, file);
        string beside = path + ".new";
        using (FileStream stream = File.Create(beside))
            write(stream);
        File.Move(beside, path, overwrite: true);
        Written[name] = path.Replace('\\', '/');
    }

    /// <summary>A view's name as a part of a file's name.</summary>
    public static string NameOf(string view) =>
        string.Concat(view.Select(sign => char.IsAsciiLetterOrDigit(sign) || sign is '-' or '_' ? sign : '_'));
}
