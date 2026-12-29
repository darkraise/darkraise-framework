using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Dlender;

/// <summary>
/// Writes a command's files into its folder, each beside its target first; <see cref="Commit"/> puts all of them in place
/// and <see cref="Keep"/> says that they stay. So a run that fails leaves the files of the last one whole.
/// </summary>
/// <param name="folder">
/// The folder all files go into, which another run waits for; or null when each file is given with its own path.
/// </param>
internal sealed class OutputFiles(string? folder) : IDisposable
{
    // Files with paths of their own share so many locks, which lie with the temporary files and not beside them.
    private const int SharedLocks = 64;

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);
    private static int s_count;
    private readonly List<Waiting> _files = [];
    private readonly List<FileStream> _held = [];

    /// <summary>What was written: a name for each file and its path.</summary>
    public Dictionary<string, string> Written { get; } = [];

    /// <summary>The whole path of the folder given with <c>--out</c>, or of the usual one.</summary>
    public static string FolderOf(string? given, string usual = "dlender-out") => Path.GetFullPath(given ?? usual);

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
        string path = folder is null ? Path.GetFullPath(file) : Path.Combine(folder, file);
        string beside = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(beside);
        // Two names that differ in their case alone are one file on Windows.
        for (int i = 2; _files.Exists(other => other.Target.Equals(path, StringComparison.OrdinalIgnoreCase)); i++)
            path = Path.Combine(beside, $"{Path.GetFileNameWithoutExtension(file)}.{i}{Path.GetExtension(file)}");
        // Another run may write into the folder at the same time.
        var waiting = new Waiting(path, $"{path}.{Environment.ProcessId}-{Interlocked.Increment(ref s_count)}");
        _files.Add(waiting);
        using (FileStream stream = File.Create(waiting.New))
            write(stream);
        Written[name] = path.Replace('\\', '/');
    }

    /// <summary>
    /// Puts every file in place; until <see cref="Keep"/> the ones that were there are kept beside them, and another run
    /// that wants to put files into this folder waits.
    /// </summary>
    /// <exception cref="IOException">One cannot be put in place, so none stays there; the message names it.</exception>
    public void Commit(CancellationToken cancellationToken)
    {
        foreach (string path in Locks())
            _held.Add(Hold(path, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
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
        LetGo();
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
        LetGo();
    }

    private void LetGo()
    {
        foreach (FileStream held in _held)
            held.Dispose();
        _held.Clear();
    }

    /// <summary>What has to be held while the files are put in place, always in the same order.</summary>
    private string[] Locks()
    {
        if (folder is not null)
            return [Path.Combine(folder, "dlender.lock")];
        string locks = Directory
            .CreateDirectory(Path.Combine(Path.GetTempPath(), $"dlender-locks-{Environment.UserName}"))
            .FullName;
        return _files
            .Select(file => SHA256.HashData(Encoding.UTF8.GetBytes(file.Target.ToUpperInvariant()))[0] % SharedLocks)
            .Distinct()
            .Order()
            .Select(number => Path.Combine(locks, $"{number}.lock"))
            .ToArray();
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

    /// <summary>
    /// Whether a file can have a name, as it is and on every system: a clip's is what a game goes by, so it is not changed.
    /// </summary>
    public static bool CanBeNamed(string name)
    {
        string first = name.Split('.')[0].TrimEnd();
        bool isDevice =
            first.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
            || (
                first.Length == 4
                && char.IsAsciiDigit(first[3])
                && (
                    first.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || first.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)
                )
            );
        return name.Length > 0
            && !isDevice
            && name[^1] is not ('.' or ' ')
            && !name.Any(sign => char.IsControl(sign) || char.IsSurrogate(sign) || "<>:\"/\\|?*".Contains(sign));
    }

    /// <summary>Opens a file no other run can open meanwhile. It stays: to delete it would let two hold it.</summary>
    private static FileStream Hold(string path, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Stopwatch.GetElapsedTime(started) < LongestWait)
            {
                cancellationToken.WaitHandle.WaitOne(20);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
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
