using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

public sealed class RemoteSurfaceRuleTests
{
    private const string Surface = RemoteGuardRules.FixtureRoot + ".Surface";
    private const string Framework = RemoteGuardRules.FixtureRoot + ".Framework";
    private const string Cryptography = "System.Security.Cryptography.";

    [Fact]
    public void Scan_ReportsThePublicSurfaceRule()
    {
        IReadOnlyList<GuardViolation> found = Scan(RemoteGuardRules.Fixture("Surface"));

        Assert.Equal(
            [
                Mark(".Cryptography.PublicMarked"),
                new GuardViolation("RG5", Surface + ".Cryptography.PublicMarked", "", "namespace", Surface + ".Cryptography"),
                new GuardViolation("RG5", Surface + ".Cryptography.PublicUnmarked", "", "namespace", Surface + ".Cryptography"),
                Mark(".HiddenMarked"),
                Mark(".Marked"),
                Mark(".WithMarkedMembers", ".ctor"),
                Mark(".WithMarkedMembers", "Changed"),
                Mark(".WithMarkedMembers", "Constant"),
                Mark(".WithMarkedMembers", "Method"),
                Mark(".WithMarkedMembers", "Property"),
                Mark(".WithMarkedNested"),
            ],
            found
        );
    }

    [Fact]
    public void Scan_ReportsEveryForbiddenFrameworkType()
    {
        GuardRules rules = RemoteGuardRules.Fixture("Framework");
        GuardViolation hash = new("RG6", Framework + ".AllowListed", "Hash", "field", Cryptography + "MD5");
        HashSet<GuardViolation> expected =
        [
            Field("UsesDsa", Cryptography + "DSA"),
            Field("UsesMd5", Cryptography + "MD5"),
            Field("UsesHmacMd5", Cryptography + "HMACMD5"),
            Field("UsesTripleDes", Cryptography + "TripleDES"),
            Field("UsesDes", Cryptography + "DES"),
            Field("UsesRc2", Cryptography + "RC2"),
            Field("UsesDsaSubclass", Cryptography + "DSAOpenSsl"),
            Field("UsesCompression", "System.IO.Compression.ZLibStream"),
            hash,
            new GuardViolation("RG6", Framework + ".AllowListed", "Cipher", "field", Cryptography + "DES"),
        ];
        GuardRules allowing = rules with
        {
            FrameworkAllowed = new Dictionary<string, string>
            {
                [Framework + ".AllowListed -> " + Cryptography + "MD5"] = "fixture",
            },
        };

        IReadOnlyList<GuardViolation> found = Scan(rules);
        IReadOnlyList<GuardViolation> excused = Scan(allowing);

        Assert.Equal(10, found.Count);
        Assert.Equal(expected, found.ToHashSet());
        Assert.Equal(9, excused.Count);
        Assert.Equal(expected.Where(violation => violation != hash).ToHashSet(), excused.ToHashSet());
    }

    private static IReadOnlyList<GuardViolation> Scan(GuardRules rules) =>
        GuardScanner.Scan(typeof(RemoteGuardRules).Assembly, rules);

    private static GuardViolation Mark(string type, string member = "") =>
        new("RG5", Surface + type, member, "attribute", "FIXTURE001");

    private static GuardViolation Field(string type, string target) =>
        new("RG6", Framework + "." + type, "Value", "field", target);
}
