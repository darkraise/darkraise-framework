using System.Collections.ObjectModel;
using Darkraise.Tests.Data.Guards;

namespace Darkraise.Tests.Remote.Guards;

// The Remote module's values for the shared scanner: its root, its experimental diagnostic id, its layer table and the
// names RG1 to RG6 the scanner's rules are reported under.
internal static class RemoteGuardRules
{
    public const string FixtureRoot = "Darkraise.Tests.Remote.Guards.Fixtures";

    private static readonly ReadOnlyDictionary<string, string> None = ReadOnlyDictionary<string, string>.Empty;

    public static IReadOnlyDictionary<string, string> Names { get; } =
        new Dictionary<string, string>
        {
            ["G1"] = "RG1",
            ["G2"] = "RG1",
            ["G3"] = "RG2",
            ["G4"] = "RG3",
            ["G5"] = "RG4",
            ["G6"] = "RG5",
            ["G9"] = "RG6",
        };

    public static GuardRules Production { get; } =
        new("Darkraise.Remote", "Darkraise.Logging", "Darkraise.DependencyInjection", None, None, None)
        {
            ExperimentalId = "DRREMOTE001",
            RuleNames = Names,
            Layers = RemoteLayerTable.Instance,
            NoPublicTypeNamespaces = ["Cryptography"],
            ForbiddenFrameworkTypes =
            [
                "System.Security.Cryptography.DSA",
                "System.Security.Cryptography.MD5",
                "System.Security.Cryptography.HMACMD5",
                "System.Security.Cryptography.TripleDES",
                "System.Security.Cryptography.DES",
                "System.Security.Cryptography.RC2",
            ],
            ForbiddenFrameworkNamespaces = ["System.IO.Compression"],
            FrameworkAllowed = new Dictionary<string, string>
            {
                ["Darkraise.Remote.Ssh.Keys.Parsers.TraditionalPemKey -> System.Security.Cryptography.MD5"] =
                    "derives the key of traditional encrypted PEM files, which are only read and which ssh-keygen wrote until 2018",
            },
        };

    // The production rules over one fixture namespace of this assembly, with the fixtures' stand-in for logging.
    public static GuardRules Fixture(string root) =>
        Production with
        {
            Root = FixtureRoot + "." + root,
            Logging = FixtureRoot + ".Core.Logging",
        };
}
