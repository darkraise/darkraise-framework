using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

public sealed class RemoteLayerRuleTests
{
    private const string Layers = RemoteGuardRules.FixtureRoot + ".Layers";
    private const string Sources = RemoteGuardRules.FixtureRoot + ".Positions.Telnet.";
    private const string Targets = RemoteGuardRules.FixtureRoot + ".Positions.Sftp.";

    private static readonly string[] Ids =
    [
        "Root",
        "Cryptography",
        "Connections",
        "SshTransport",
        "SshTransportKex",
        "SshKeys",
        "SshKnownHosts",
        "SshAgent",
        "SshAuthentication",
        "SshChannels",
        "SshForwarding",
        "SshConfiguration",
        "Ssh",
        "Sftp",
        "Telnet",
        "Logging",
        "Entities",
    ];

    // A literal copy of the layer table, written by hand so that a wrong row in RemoteLayerTable cannot agree with
    // itself. A sub-namespace is its parent's row: SshTransportKex stands wherever SshTransport does.
    private static readonly Dictionary<string, string[]> AllowedTargets = new()
    {
        ["Root"] = ["Logging"],
        ["Cryptography"] = [],
        ["Connections"] = ["Root", "Logging"],
        ["SshTransport"] = ["Root", "Cryptography", "Connections", "SshKeys", "SshTransportKex", "Logging"],
        ["SshTransportKex"] = ["Root", "Cryptography", "Connections", "SshKeys", "SshTransport", "Logging"],
        ["SshKeys"] = ["Root", "Cryptography", "Logging"],
        ["SshKnownHosts"] = ["Root", "SshKeys", "Logging"],
        ["SshAgent"] = ["Root", "SshKeys", "Logging"],
        ["SshAuthentication"] = ["Root", "SshTransport", "SshTransportKex", "SshKeys", "SshAgent", "Logging"],
        ["SshChannels"] = ["Root", "SshTransport", "SshTransportKex", "Logging"],
        ["SshForwarding"] = ["Root", "SshChannels", "Connections", "Logging"],
        ["SshConfiguration"] = ["Root", "Logging"],
        ["Ssh"] =
        [
            "SshTransport",
            "SshTransportKex",
            "SshKeys",
            "SshKnownHosts",
            "SshAgent",
            "SshAuthentication",
            "SshChannels",
            "SshForwarding",
            "SshConfiguration",
            "Root",
            "Connections",
            "Logging",
        ],
        ["Sftp"] = ["Root", "Ssh", "Logging"],
        ["Telnet"] = ["Root", "Connections", "Logging"],
    };

    [Fact]
    public void Scan_ReportsExactlyTheCallsTheTableForbids()
    {
        HashSet<(string, string)> expected =
        [
            .. from source in AllowedTargets
            from target in Ids
            where target != source.Key && !source.Value.Contains(target)
            select (source.Key, "To" + target),
        ];

        HashSet<(string, string)> found =
        [
            .. from violation in LayerScan()
            where violation.Rule == "RG4" && violation.Type.EndsWith(".Calls", StringComparison.Ordinal)
            select (SourceId(violation.Type), violation.Member),
        ];

        Assert.Equal(182, expected.Count);
        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData("BaseTypePosition", "", "base", "Thing")]
    [InlineData("InterfacePosition", "", "interface", "IThing")]
    [InlineData("FieldPosition", "Value", "field", "Thing")]
    [InlineData("PropertyPosition", "Value", "property", "Thing")]
    [InlineData("EventPosition", "Raised", "event", "ThingHandler")]
    [InlineData("SignaturePosition", "Take", "signature", "Thing")]
    [InlineData("GenericArgumentPosition", "Values", "field", "Thing")]
    [InlineData("LocalPosition", "Run", "local", "Thing")]
    [InlineData("ConstraintPosition`1", "", "constraint", "Thing")]
    [InlineData("CatchPosition", "Run", "catch", "ThingException")]
    [InlineData("CallPosition", "Run", "body", "Thing")]
    [InlineData("CreationPosition", "Run", "body", "Thing")]
    [InlineData("CastPosition", "Run", "body", "Thing")]
    [InlineData("TypeOfPosition", "Run", "body", "Thing")]
    [InlineData("AttributeTypePosition", "", "attribute", "ThingAttribute")]
    [InlineData("AttributeTypeOfPosition", "", "attribute", "Thing")]
    [InlineData("AttributeStringPosition", "", "attribute", "Thing")]
    [InlineData("ReturnPosition", "Make", "signature", "Thing")]
    [InlineData("MethodConstraintPosition", "Take", "constraint", "Thing")]
    [InlineData("GenericCallPosition", "Run", "body", "Thing")]
    [InlineData("ReturnAttributePosition", "Run", "attribute", "ThingAttribute")]
    [InlineData("GenericParameterAttributePosition`1", "", "attribute", "ThingAttribute")]
    [InlineData("FunctionPointerPosition", "Value", "field", "Thing")]
    [InlineData("FunctionPointerReturnPosition", "Value", "field", "Thing")]
    public void Scan_ReportsAReferenceInEveryPosition(string source, string member, string position, string target)
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Assembly, RemoteGuardRules.Fixture("Positions"));

        Assert.Contains(new GuardViolation("RG4", Sources + source, member, position, Targets + target), found);
    }

    // "…Layers.SshOther" starts with the text of the Ssh row without being under it, so it is the root's row, which
    // the Telnet row may reference.
    [Fact]
    public void Scan_TreatsANamespaceThatOnlySharesAPrefixAsItsParentsRow()
    {
        IReadOnlyList<GuardViolation> found = LayerScan();

        Assert.Contains(
            typeof(Fixtures.Layers.SshOther.Marker),
            IlTypeReferences.Of(typeof(Fixtures.Layers.Telnet.SiblingCalls))
        );
        Assert.DoesNotContain(found, violation => violation.Type == Layers + ".Telnet.SiblingCalls");
        Assert.DoesNotContain(found, violation => violation.Type.StartsWith(Layers + ".SshOther", StringComparison.Ordinal));
    }

    private static System.Reflection.Assembly Assembly => typeof(RemoteGuardRules).Assembly;

    private static IReadOnlyList<GuardViolation> LayerScan() => GuardScanner.Scan(Assembly, RemoteGuardRules.Fixture("Layers"));

    // "…Layers.Ssh.Transport.Kex.Calls" is the source "SshTransportKex"; the root's own Calls type is "Root".
    private static string SourceId(string type)
    {
        string relative = type[Layers.Length..^".Calls".Length].Replace(".", string.Empty, StringComparison.Ordinal);
        return relative.Length == 0 ? "Root" : relative;
    }
}
