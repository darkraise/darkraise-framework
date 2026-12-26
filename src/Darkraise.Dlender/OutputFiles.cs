using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Dlender;

/// <summary>
/// Writes a command's files into its folder, each beside its target first; <see cref="Commit"/> puts all of them in place.
/// So a run that fails leaves the files of the last one whole.
/// </summary>
internal sealed class OutputFiles(string folder) : IDisposable
{
    private readonly List<(string Beside, string Target)> _waiting = [];

    /// <summary>What was written: a name for each file and its path.</summary>
    public Dictionary<string, string> Written { get; } = [];

    /// <summary>The whole path of the folder given with <c>--out</c>.</summary>
    public static string FolderOf(string? given) => Path.GetFullPath(given ?? "dlender-out");

    public void WritePicture(string name, string file, PixelBuffer picture) =>
        Write(
            name,
            file,
            stream => CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], stream, new EncoderOptions())
        );

    public void Write(string name, string file, Action<Stream> write)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, file);
        string beside = path + ".new";
        _waiting.Add((beside, path));
        using (FileStream stream = File.Create(beside))
            write(stream);
        Written[name] = path.Replace('\\', '/');
    }

    public void Commit()
    {
        foreach ((string beside, string target) in _waiting)
            File.Move(beside, target, overwrite: true);
        _waiting.Clear();
    }

    /// <summary>Takes away what was not put in place.</summary>
    public void Dispose()
    {
        foreach ((string beside, _) in _waiting)
            File.Delete(beside);
        _waiting.Clear();
    }

    /// <summary>A view's or part's name as a part of a file's name.</summary>
    public static string NameOf(string name) =>
        string.Concat(name.Select(sign => char.IsAsciiLetterOrDigit(sign) || sign is '-' or '_' or '.' ? sign : '_'));
}
