using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Tests.Data.Guards.Fixtures.CompilerOwn;
using Xunit;

namespace Darkraise.Tests.Data.Guards;

public sealed class LayerRuleTests
{
    private const string Layers = GuardFixtures.Root + ".Layers";
    private const string Sources = GuardFixtures.Root + ".Positions.Drivers.";
    private const string Targets = GuardFixtures.Root + ".Positions.Sql.";

    private static readonly string[] Ids =
    [
        "Root",
        "Drivers",
        "DriversPostgres",
        "DriversMySql",
        "Sql",
        "Metadata",
        "MetadataBuilders",
        "ChangeTracking",
        "Query",
        "Providers",
        "ProvidersPostgres",
        "ProvidersMySql",
        "Migrations",
        "Logging",
        "DependencyInjection",
        "Entities",
    ];

    // A literal copy of the layer table, written by hand so that a wrong row in LayerTable cannot agree with itself.
    private static readonly Dictionary<string, string[]> AllowedTargets = new()
    {
        ["Drivers"] = ["Logging"],
        ["DriversPostgres"] = ["Drivers", "Logging"],
        ["DriversMySql"] = ["Drivers", "Logging"],
        ["Sql"] = ["Drivers", "Logging"],
        ["Metadata"] = ["MetadataBuilders", "Drivers", "Logging"],
        ["MetadataBuilders"] = ["Metadata", "Drivers", "Logging"],
        ["ChangeTracking"] = ["Metadata", "MetadataBuilders", "Drivers", "Logging"],
        ["Query"] = ["Metadata", "MetadataBuilders", "Sql", "Drivers", "ChangeTracking", "Logging"],
        ["Providers"] = ["Drivers", "Sql", "Metadata", "MetadataBuilders", "Query", "ChangeTracking", "Logging"],
        ["ProvidersPostgres"] =
        [
            "Providers",
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "Query",
            "ChangeTracking",
            "Logging",
            "DriversPostgres",
        ],
        ["ProvidersMySql"] =
        [
            "Providers",
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "Query",
            "ChangeTracking",
            "Logging",
            "DriversMySql",
        ],
        ["Root"] =
        [
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "ChangeTracking",
            "Query",
            "Providers",
            "Logging",
            "DependencyInjection",
        ],
        ["Migrations"] = [],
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
            where violation.Rule == "G5" && violation.Type.EndsWith(".Calls", StringComparison.Ordinal)
            select (SourceId(violation.Type), violation.Member),
        ];

        Assert.Equal(138, expected.Count);
        Assert.Equal(expected, found);
    }

    [Fact]
    public void Scan_ExtensionTypeReachesOnlyItsOwnProvider()
    {
        IEnumerable<string> members =
            from violation in LayerScan()
            where violation.Rule == "G5" && violation.Type == Layers + ".PostgresDbContextOptionsExtensions"
            select violation.Member;

        Assert.Equal(["ToDriversMySql", "ToProvidersMySql"], members.Order(StringComparer.Ordinal));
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
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Positions"));

        Assert.Contains(new GuardViolation("G5", Sources + source, member, position, Targets + target), found);
    }

    // "…Fixtures.LayersOther" and "…Fixtures.Core.LoggingOther" start with the text of the root and of the logging
    // namespace without being under them.
    [Fact]
    public void Scan_TreatsANamespaceThatOnlySharesAPrefixAsOutside()
    {
        IReadOnlyList<GuardViolation> found = LayerScan();

        IEnumerable<string> members =
            from violation in found
            where violation.Rule == "G5" && violation.Type == Layers + ".SiblingCalls"
            select violation.Member;
        Assert.Equal(["ToLayersOther", "ToLoggingOther"], members.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(found, violation => violation.Type.StartsWith(Layers + "Other", StringComparison.Ordinal));
    }

    [Fact]
    public void Scan_ReportsAFileLocalType()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Positions"));

        Assert.Contains(
            found,
            violation =>
                violation.Rule == "G5"
                && violation.Type.StartsWith(Sources, StringComparison.Ordinal)
                && violation.Type.EndsWith("__FileLocalPosition", StringComparison.Ordinal)
                && violation.Target.StartsWith(Targets, StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Scan_DoesNotReportTheCompilersOwnTypes()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("CompilerOwn"));

        Assert.Empty(found);
        Assert.Contains(
            IlTypeReferences.Of(typeof(Uses)),
            type => type.Assembly == GuardFixtures.Assembly && type.Name.StartsWith('<')
        );
    }

    [Fact]
    public void Scan_ReportsAnEmitTypeOutsideAMethodBody()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Positions"));

        Assert.Contains(
            new GuardViolation("G1", Sources + "EmitFieldPosition", "Value", "field", "System.Reflection.Emit.OpCode"),
            found
        );
    }

    private static IReadOnlyList<GuardViolation> LayerScan() =>
        GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Layers"));

    // "…Layers.Drivers.Postgres.Calls" is the source "DriversPostgres"; the root's own Calls type is "Root".
    private static string SourceId(string type)
    {
        string relative = type[Layers.Length..^".Calls".Length].Replace(".", string.Empty, StringComparison.Ordinal);
        return relative.Length == 0 ? "Root" : relative;
    }
}
