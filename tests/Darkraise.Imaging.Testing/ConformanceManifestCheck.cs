namespace Darkraise.Imaging.Testing;

public static class ConformanceManifestCheck
{
    public static IReadOnlyList<string> Check(string verificationRoot, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(verificationRoot);
        ArgumentNullException.ThrowIfNull(repositoryRoot);
        return [];
    }
}
