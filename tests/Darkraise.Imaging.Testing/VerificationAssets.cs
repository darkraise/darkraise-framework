namespace Darkraise.Imaging.Testing;

/// <summary>
/// The shared verification assets under <c>tests/assets/verification</c>: the first <c>assets/verification</c>
/// directory holding a <c>register.json</c> above the test output. Every test reaches an asset through this type,
/// so no test stops in another <c>assets</c> folder on the way up.
/// </summary>
public sealed class VerificationAssets
{
    private static string? s_root;

    public string Root { get; }
    public AssetRegister Register { get; }
    public ToleranceTable Tolerances { get; }

    private VerificationAssets(string root, AssetRegister register, ToleranceTable tolerances)
    {
        Root = root;
        Register = register;
        Tolerances = tolerances;
    }

    /// <summary>The <c>assets/verification</c> directory.</summary>
    public static string LocateRoot()
    {
        if (s_root is not null)
            return s_root;
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            string candidate = System.IO.Path.Combine(dir, "assets", "verification");
            if (File.Exists(System.IO.Path.Combine(candidate, "register.json")))
                return s_root = candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new MissingAssetException("Could not locate assets/verification above the base directory.");
    }

    /// <summary>The full path of an asset named relative to <c>assets/verification</c>, such as <c>icc/srgb.icc</c>
    /// or <c>corpus/psd</c>.</summary>
    public static string Path(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string full = System.IO.Path.Combine(LocateRoot(), relativePath);
        if (File.Exists(full) && IsLfsPointer(full))
        {
            string asset = "tests/assets/verification/" + relativePath.Replace('\\', '/');
            throw new MissingAssetException($"asset not fetched: {asset} — run git lfs pull --include {asset}");
        }
        return full;
    }

    private static ReadOnlySpan<byte> LfsPointerLine => "version https://git-lfs.github.com/spec/v1"u8;

    private static bool IsLfsPointer(string path)
    {
        Span<byte> head = stackalloc byte[64];
        int read;
        using (var stream = File.OpenRead(path))
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        ReadOnlySpan<byte> first = head[..read];
        int newline = first.IndexOf((byte)'\n');
        if (newline >= 0)
            first = first[..newline];
        return first.TrimEnd((byte)'\r').SequenceEqual(LfsPointerLine);
    }

    public static VerificationAssets Locate()
    {
        string root = LocateRoot();
        return new VerificationAssets(
            root,
            AssetRegister.Load(System.IO.Path.Combine(root, "register.json")),
            ToleranceTable.Load(System.IO.Path.Combine(root, "tolerances.json"))
        );
    }

    public string Resolve(string assetId, string? item = null)
    {
        var asset = Register.ById(assetId);
        string baseDir = asset.PathGlob.Contains('/') ? asset.PathGlob[..asset.PathGlob.LastIndexOf('/')] : "";
        string full = item is null ? System.IO.Path.Combine(Root, asset.PathGlob) : System.IO.Path.Combine(Root, baseDir, item);
        if (item is not null && !File.Exists(full))
            throw new MissingAssetException($"Asset '{assetId}' item '{item}' missing at {full}.");
        return System.IO.Path.GetFullPath(full);
    }
}
