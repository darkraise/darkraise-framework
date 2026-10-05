namespace Darkraise.Imaging.Testing;

public sealed class VerificationAssets
{
    public string Root { get; }
    public AssetRegister Register { get; }
    public ToleranceTable Tolerances { get; }

    private VerificationAssets(string root, AssetRegister register, ToleranceTable tolerances)
    {
        Root = root;
        Register = register;
        Tolerances = tolerances;
    }

    public static VerificationAssets Locate()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            string candidate = Path.Combine(dir, "assets", "verification");
            if (File.Exists(Path.Combine(candidate, "register.json")))
                return new VerificationAssets(
                    candidate,
                    AssetRegister.Load(Path.Combine(candidate, "register.json")),
                    ToleranceTable.Load(Path.Combine(candidate, "tolerances.json"))
                );
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new MissingAssetException(
            "Could not locate assets/verification above the base directory."
        );
    }

    public string Resolve(string assetId, string? item = null)
    {
        var asset = Register.ById(assetId);
        string baseDir = asset.PathGlob.Contains('/')
            ? asset.PathGlob[..asset.PathGlob.LastIndexOf('/')]
            : "";
        string full = item is null
            ? Path.Combine(Root, asset.PathGlob)
            : Path.Combine(Root, baseDir, item);
        if (item is not null && !File.Exists(full))
            throw new MissingAssetException($"Asset '{assetId}' item '{item}' missing at {full}.");
        return Path.GetFullPath(full);
    }
}
