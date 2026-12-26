using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Dlender;

/// <summary>
/// Writes a command's files into its folder, each beside its target first; <see cref="Commit"/> puts all of them in place
/// and <see cref="Keep"/> says that they stay. So a run that fails leaves the files of the last one whole.
/// </summary>
internal sealed class OutputFiles(string folder) : IDisposable
{
    private readonly List<Waiting> _files = [];

    /// <summary>What was written: a name for each file and its path.</summary>
    public Dictionary<string, string> Written { get; } = [];

    /// <summary>The whole path of the folder given with <c>--out</c>.</summary>
    public static string FolderOf(string? given) => Path.GetFullPath(given ?? "dlender-out");

    public void WritePicture(string name, string file, PixelBuffer picture, CancellationToken cancellationToken) =>
        Write(
            name,
            file,
            stream =>
                CodecRegistry
                    .CreateDefault()
                    .Encode("png", [new EncodeFrame(picture)], stream, new EncoderOptions(), cancellationToken)
        );

    public void Write(string name, string file, Action<Stream> write)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, file);
        // Two names that differ in their case alone are one file on Windows.
        for (int i = 2; _files.Exists(other => other.Target.Equals(path, StringComparison.OrdinalIgnoreCase)); i++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(file)}.{i}{Path.GetExtension(file)}");
        // Another run may write into the folder at the same time.
        var waiting = new Waiting(path, $"{path}.{Environment.ProcessId}-{Environment.CurrentManagedThreadId}");
        _files.Add(waiting);
        using (FileStream stream = File.Create(waiting.New))
            write(stream);
        Written[name] = path.Replace('\\', '/');
    }

    /// <summary>Puts every file in place; until <see cref="Keep"/> the ones that were there are kept beside them.</summary>
    /// <exception cref="IOException">One cannot be put in place, so none stays there; the message names it.</exception>
    public void Commit()
    {
        foreach (Waiting file in _files)
        {
            try
            {
                if (File.Exists(file.Target))
                {
                    File.Move(file.Target, file.Old, overwrite: true);
                    file.HasOld = true;
                }

                File.Move(file.New, file.Target);
                file.IsPlaced = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"{file.Target} cannot be written, is it open elsewhere? {error.Message}", error);
            }
        }
    }

    /// <summary>The files stay, and those they replaced go.</summary>
    public void Keep()
    {
        foreach (Waiting file in _files)
            if (file.HasOld)
                Try(() => File.Delete(file.Old));
        _files.Clear();
    }

    /// <summary>Takes away what is not to be kept, and puts back what was there.</summary>
    public void Dispose()
    {
        foreach (Waiting file in _files)
        {
            Try(() => File.Delete(file.New));
            if (file.IsPlaced)
                Try(() => File.Delete(file.Target));
            if (file.HasOld)
                Try(() => File.Move(file.Old, file.Target, overwrite: true));
        }

        _files.Clear();
    }

    /// <summary>
    /// A view's or part's name as a part of a file's name: letters and digits of any script stay. Where another sign than
    /// a space had to go, four digits tell the name from others that would look the same.
    /// </summary>
    public static string NameOf(string name)
    {
        string plain = string.Concat(name.Select(sign => char.IsLetterOrDigit(sign) || sign is '-' or '_' or '.' ? sign : '_'));
        bool isSame = !name.Where((sign, i) => sign != plain[i] && sign != ' ').Any();
        return isSame ? plain : $"{plain}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 2))}";
    }

    /// <summary>Clears up; what cannot be cleared must not hide why.</summary>
    private static void Try(Action clear)
    {
        try
        {
            clear();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Waiting(string target, string beside)
    {
        public string Target => target;

        public string New => beside + ".new";

        public string Old => beside + ".old";

        public bool HasOld { get; set; }

        public bool IsPlaced { get; set; }
    }
}
