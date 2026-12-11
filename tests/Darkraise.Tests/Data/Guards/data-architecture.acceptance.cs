using System.Reflection;
using System.Xml.Linq;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Tests.Data.Guards;

// Acceptance tests A1 to A9 and A11 of the data architecture spec, written from its text: the expected rows of the layer
// table, the forbidden members and the allow-list behaviour are literals here, not read from the scanner's own tables.
public sealed class DataArchitectureAcceptanceTests
{
    private const string A = "Darkraise.Tests.Data.Guards.Acceptance";
    private const string LoggingStandIn = A + ".Core.Logging";
    private const string InjectionStandIn = A + ".Core.DependencyInjection";
    private const string Layers = A + ".Layers";
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly Dictionary<string, string> Nothing = [];

    private static GuardRules Rules(
        string root,
        Dictionary<string, string>? compile = null,
        Dictionary<string, string>? invoke = null,
        Dictionary<string, string>? suppress = null
    ) => new(root, LoggingStandIn, InjectionStandIn, compile ?? Nothing, invoke ?? Nothing, suppress ?? Nothing);

    private static IReadOnlyList<GuardViolation> ScanFixtures(
        string root,
        Dictionary<string, string>? compile = null,
        Dictionary<string, string>? invoke = null,
        Dictionary<string, string>? suppress = null
    ) => GuardScanner.Scan(typeof(DataArchitectureAcceptanceTests).Assembly, Rules(root, compile, invoke, suppress));

    private static Dictionary<string, string> Listed(params string[] names) =>
        names.ToDictionary(name => name, _ => "acceptance");

    // A1

    [Fact]
    public void a1_core_assembly_has_no_violation_of_g1_to_g6_under_the_data_namespaces()
    {
        var rules = new GuardRules(
            "Darkraise.Data",
            "Darkraise.Logging",
            "Darkraise.DependencyInjection",
            Listed("Darkraise.Data.Query.ParameterEvaluator"),
            Listed("Darkraise.Data.SetDiscovery", "Darkraise.Data.Query.InvokerBinding", "Darkraise.Data.Query.NewShaper`1"),
            Nothing
        );

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(typeof(ServiceContainer).Assembly, rules);

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    // A2

    private static void AssertPlanted(string rule, (string Type, string Target)[] planted)
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Members");

        GuardViolation[] ofRule = [.. found.Where(violation => violation.Rule == rule)];
        Assert.Equal(
            planted.Select(item => A + ".Members." + item.Type).Order(StringComparer.Ordinal),
            ofRule.Select(violation => violation.Type).Distinct().Order(StringComparer.Ordinal)
        );
        foreach ((string type, string target) in planted)
        {
            GuardViolation[] own = [.. ofRule.Where(violation => violation.Type == A + ".Members." + type)];
            Assert.True(own.Length == 1, $"{type} is reported {own.Length} times by {rule}");
            Assert.Equal("Run", own[0].Member);
            Assert.EndsWith(target, own[0].Target, StringComparison.Ordinal);
        }
        Assert.Equal(planted.Length, ofRule.Length);
    }

    [Fact]
    public void a2_g1_reports_each_forbidden_member_and_no_other_fixture() =>
        AssertPlanted(
            "G1",
            [
                ("UsesEmit", "System.Reflection.Emit.AssemblyBuilder"),
                ("UsesMakeGenericType", "Type.MakeGenericType"),
                ("UsesMakeGenericMethod", "MethodInfo.MakeGenericMethod"),
                ("UsesActivatorCreateInstance", "Activator.CreateInstance"),
                ("UsesTypeGetType", "Type.GetType"),
            ]
        );

    [Fact]
    public void a2_g2_reports_each_forbidden_member_and_no_other_fixture() =>
        AssertPlanted(
            "G2",
            [("UsesLambdaCompile", "LambdaExpression.Compile"), ("UsesExpressionCompile", "Expression`1.Compile")]
        );

    [Fact]
    public void a2_g3_reports_each_forbidden_member_and_no_other_fixture() =>
        AssertPlanted(
            "G3",
            [
                ("UsesPropertyGetValue", "PropertyInfo.GetValue"),
                ("UsesPropertySetValue", "PropertyInfo.SetValue"),
                ("UsesFieldSetValue", "FieldInfo.SetValue"),
                ("UsesMethodBaseInvoke", "MethodBase.Invoke"),
                ("UsesConstructorInfoInvoke", "ConstructorInfo.Invoke"),
                ("UsesMethodInvokerInvoke", "MethodInvoker.Invoke"),
                ("UsesConstructorInvokerInvoke", "ConstructorInvoker.Invoke"),
                ("UsesDelegateDynamicInvoke", "Delegate.DynamicInvoke"),
                ("UsesTypeInvokeMember", "Type.InvokeMember"),
            ]
        );

    [Fact]
    public void a2_g4_reports_the_member_that_carries_the_attribute_and_no_other_fixture()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Members");

        GuardViolation[] ofRule = [.. found.Where(violation => violation.Rule == "G4")];
        GuardViolation single = Assert.Single(ofRule);
        Assert.Equal(A + ".Members.UsesSuppressMessage", single.Type);
        Assert.Equal("Run", single.Member);
        Assert.Equal(17, found.Count);
    }

    // A3

    [Fact]
    public void a3_near_neighbours_of_the_forbidden_members_are_not_reported()
    {
        int fixtures = typeof(DataArchitectureAcceptanceTests).Assembly.GetTypes().Count(type => type.Namespace == A + ".Near");
        Assert.Equal(6, fixtures);

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Near");

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    // A4

    [Fact]
    public void a4_an_allow_list_excuses_only_its_own_rule_for_the_member_it_names()
    {
        const string allow = A + ".Allow.";
        Dictionary<string, string> compile = Listed(allow + "Compiler", allow + "CompilerAndGeneric");
        Dictionary<string, string> invoke = Listed(allow + "Invoker", allow + "InvokerAndCompiler");
        Dictionary<string, string> suppress = Listed(allow + "Suppressing.Run");

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Allow", compile, invoke, suppress);

        Assert.Equal(
            [
                ("G1", allow + "CompilerAndGeneric", "Generic"),
                ("G1", allow + "Suppressing", "Run"),
                ("G2", allow + "InvokerAndCompiler", "Compile"),
                ("G2", allow + "Unlisted", "Compile"),
                ("G3", allow + "Unlisted", "Invoke"),
                ("G4", allow + "Suppressing", "Other"),
            ],
            found.Select(violation => (violation.Rule, violation.Type, violation.Member)).Order()
        );
    }

    [Fact]
    public void a4_without_allow_lists_every_fixture_is_reported()
    {
        const string allow = A + ".Allow.";

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Allow");

        Assert.Equal(
            [
                ("G1", allow + "CompilerAndGeneric", "Generic"),
                ("G1", allow + "Suppressing", "Run"),
                ("G2", allow + "Compiler", "Run"),
                ("G2", allow + "CompilerAndGeneric", "Run"),
                ("G2", allow + "InvokerAndCompiler", "Compile"),
                ("G2", allow + "Unlisted", "Compile"),
                ("G3", allow + "Invoker", "Run"),
                ("G3", allow + "InvokerAndCompiler", "Run"),
                ("G3", allow + "Unlisted", "Invoke"),
                ("G4", allow + "Suppressing", "Other"),
                ("G4", allow + "Suppressing", "Run"),
            ],
            found.Select(violation => (violation.Rule, violation.Type, violation.Member)).Order()
        );
    }

    // A5 and A6: the rows of section 3.1, written out. A source may reference itself and the targets listed for it. Logging is
    // listed for Drivers and so for every namespace that may reference Drivers, which is every one of these; the injection
    // namespace is listed for the root only; the entities stand-in for none. The Migrations row is fixed by its own epic and
    // is not part of the table here.

    private static readonly string[] Sources =
    [
        "Drivers",
        "DriversPostgres",
        "DriversMySql",
        "DriversSqlServer",
        "DriversSqlite",
        "Sql",
        "Metadata",
        "MetadataBuilders",
        "ChangeTracking",
        "Query",
        "Providers",
        "ProvidersPostgres",
        "ProvidersMySql",
        "ProvidersSqlServer",
        "ProvidersSqlite",
        "Root",
    ];

    private static readonly string[] Targets = [.. Sources, "Logging", "DependencyInjection", "Entities"];

    private static readonly Dictionary<string, string> RelativeNamespace = new()
    {
        ["Drivers"] = "Drivers",
        ["DriversPostgres"] = "Drivers.Postgres",
        ["DriversMySql"] = "Drivers.MySql",
        ["DriversSqlServer"] = "Drivers.SqlServer",
        ["DriversSqlite"] = "Drivers.Sqlite",
        ["Sql"] = "Sql",
        ["Metadata"] = "Metadata",
        ["MetadataBuilders"] = "Metadata.Builders",
        ["ChangeTracking"] = "ChangeTracking",
        ["Query"] = "Query",
        ["Providers"] = "Providers",
        ["ProvidersPostgres"] = "Providers.Postgres",
        ["ProvidersMySql"] = "Providers.MySql",
        ["ProvidersSqlServer"] = "Providers.SqlServer",
        ["ProvidersSqlite"] = "Providers.Sqlite",
        ["Root"] = "",
    };

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["Drivers"] = ["Drivers", "Logging"],
        ["DriversPostgres"] = ["DriversPostgres", "Drivers", "Logging"],
        ["DriversMySql"] = ["DriversMySql", "Drivers", "Logging"],
        ["DriversSqlServer"] = ["DriversSqlServer", "Drivers", "Logging"],
        ["DriversSqlite"] = ["DriversSqlite", "Drivers", "Logging"],
        ["Sql"] = ["Sql", "Drivers", "Logging"],
        ["Metadata"] = ["Metadata", "MetadataBuilders", "Drivers", "Logging"],
        ["MetadataBuilders"] = ["Metadata", "MetadataBuilders", "Drivers", "Logging"],
        ["ChangeTracking"] = ["ChangeTracking", "Metadata", "MetadataBuilders", "Drivers", "Logging"],
        ["Query"] = ["Query", "Metadata", "MetadataBuilders", "Sql", "Drivers", "ChangeTracking", "Logging"],
        ["Providers"] = ["Providers", "Drivers", "Sql", "Metadata", "MetadataBuilders", "Query", "ChangeTracking", "Logging"],
        ["ProvidersPostgres"] =
        [
            "ProvidersPostgres",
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
            "ProvidersMySql",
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
        ["ProvidersSqlServer"] =
        [
            "ProvidersSqlServer",
            "Providers",
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "Query",
            "ChangeTracking",
            "Logging",
            "DriversSqlServer",
        ],
        ["ProvidersSqlite"] =
        [
            "ProvidersSqlite",
            "Providers",
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "Query",
            "ChangeTracking",
            "Logging",
            "DriversSqlite",
        ],
        ["Root"] =
        [
            "Root",
            "Drivers",
            "Sql",
            "Metadata",
            "MetadataBuilders",
            "ChangeTracking",
            "Query",
            "Providers",
            "DependencyInjection",
            "Logging",
        ],
    };

    private static string CallerType(string source) =>
        (RelativeNamespace[source].Length == 0 ? Layers : Layers + "." + RelativeNamespace[source]) + ".Caller";

    private static IEnumerable<(string Type, string Member)> Pairs(bool allowed) =>
        from source in Sources
        from target in Targets
        where Allowed[source].Contains(target) == allowed
        select (CallerType(source), "To_" + target);

    [Fact]
    public void a5_every_reference_the_table_does_not_allow_is_reported_when_made_by_a_call()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(Layers);

        (string, string)[] reported =
        [
            .. found
                .Where(violation => violation.Type.EndsWith(".Caller", StringComparison.Ordinal))
                .Select(violation => (violation.Type, violation.Member)),
        ];
        Assert.Equal(Pairs(allowed: false).Order(), reported.Order());
        Assert.All(
            found.Where(violation => violation.Type.EndsWith(".Caller", StringComparison.Ordinal)),
            violation => Assert.Equal("G5", violation.Rule)
        );
        Assert.True(Pairs(allowed: false).Count() > 200);
    }

    [Fact]
    public void a5_the_entities_stand_in_outside_the_table_is_reported_from_every_namespace()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(Layers);

        Assert.Equal(
            Sources.Select(source => CallerType(source)).Order(),
            found.Where(violation => violation.Member == "To_Entities").Select(violation => violation.Type).Order()
        );
    }

    [Fact]
    public void a5_a_driver_never_references_another_driver_and_a_provider_never_another_provider()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(Layers);

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        foreach (
            string[] pair in new[]
            {
                new[] { "Postgres", "MySql" },
                ["MySql", "Postgres"],
                ["SqlServer", "Sqlite"],
                ["Sqlite", "SqlServer"],
            }
        )
        {
            Assert.Contains((CallerType("Drivers" + pair[0]), "To_Drivers" + pair[1]), reported);
            Assert.Contains((CallerType("Providers" + pair[0]), "To_Providers" + pair[1]), reported);
            Assert.Contains((CallerType("Providers" + pair[0]), "To_Drivers" + pair[1]), reported);
            Assert.Contains((CallerType("Root"), "To_Drivers" + pair[0]), reported);
            Assert.Contains((CallerType("Root"), "To_Providers" + pair[0]), reported);
        }
    }

    [Fact]
    public void a5_one_forbidden_pair_is_reported_in_every_position_g5_lists()
    {
        string sql = A + ".Positions.Sql.";
        string metadata = A + ".Positions.Metadata.";

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Positions");

        Assert.All(found, violation => Assert.Equal("G5", violation.Rule));
        Assert.All(found, violation => Assert.StartsWith(metadata, violation.Target, StringComparison.Ordinal));
        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        (string Type, string Member)[] positions =
        [
            ("BaseHolder", ""),
            ("InterfaceHolder", ""),
            ("Members", "Field"),
            ("Members", "Property"),
            ("Members", "Occurred"),
            ("Members", "Signature"),
            ("Members", "Local"),
            ("Members", "GenericArgument"),
            ("Members", "Constraint"),
            ("Members", "Catch"),
            ("Members", "Call"),
            ("Members", "Creation"),
            ("Members", "Cast"),
            ("Members", "TypeOf"),
            ("Members", "Tagged"),
            ("Members", "Linked"),
            ("Members", "Named"),
        ];
        foreach ((string type, string member) in positions)
            Assert.True(reported.Contains((sql + type, member)), $"{type}.{member} is not reported");
        Assert.DoesNotContain((sql + "Members", "NamedOutside"), reported);
        Assert.DoesNotContain((sql + "Members", "NamedAllowed"), reported);
    }

    [Fact]
    public void a5_the_attribute_positions_report_the_typeof_argument_and_the_string_argument_themselves()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Positions");

        GuardViolation[] linked = [.. found.Where(violation => violation.Member == "Linked")];
        GuardViolation[] named = [.. found.Where(violation => violation.Member == "Named")];
        Assert.Equal(A + ".Positions.Metadata.Marker", Assert.Single(linked).Target);
        Assert.Equal(A + ".Positions.Metadata.Marker", Assert.Single(named).Target);
    }

    [Fact]
    public void a6_every_reference_the_table_allows_is_not_reported()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(Layers);

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        (string Type, string Member)[] allowed = [.. Pairs(allowed: true)];
        Assert.True(allowed.Length > 90);
        foreach ((string type, string member) in allowed)
        {
            Assert.NotNull(typeof(DataArchitectureAcceptanceTests).Assembly.GetType(type)?.GetMethod(member, Declared));
            Assert.DoesNotContain((type, member), reported);
        }
    }

    [Fact]
    public void a6_the_provider_extension_type_is_not_reported_for_its_own_provider_and_driver()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(Layers);

        foreach (string provider in new[] { "Postgres", "MySql", "SqlServer", "Sqlite" })
        {
            string type = Layers + "." + provider + "DbContextOptionsExtensions";
            Assert.NotNull(typeof(DataArchitectureAcceptanceTests).Assembly.GetType(type));
            Assert.DoesNotContain(found, violation => violation.Type == type);
        }
    }

    [Fact]
    public void a6_a_second_type_and_an_extension_type_reaching_the_wrong_provider_or_driver_are_reported()
    {
        const string root = A + ".ExtBad.";

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".ExtBad");

        Assert.Equal(
            [root + "OtherRootType", root + "PostgresDbContextOptionsExtensions", root + "SqlServerDbContextOptionsExtensions"],
            found.Select(violation => violation.Type).Distinct().Order(StringComparer.Ordinal)
        );
        Assert.All(found, violation => Assert.Equal("G5", violation.Rule));
    }

    [Fact]
    public void a6_nullable_annotations_a_u8_literal_and_a_collection_expression_are_not_reported()
    {
        Assembly assembly = typeof(DataArchitectureAcceptanceTests).Assembly;
        Type holder = assembly.GetType(A + ".Compiler.Holder")!;
        Assert.Contains(
            IlTypeReferences.Of(holder),
            named => named.Assembly == assembly && named.Namespace?.StartsWith(A + ".Compiler", StringComparison.Ordinal) != true
        );

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Compiler");

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    // A7

    [Fact]
    public void a7_a_public_type_without_the_marking_or_with_another_id_is_reported_by_g6_and_nothing_else_is()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Experimental");

        Assert.All(found, violation => Assert.Equal("G6", violation.Rule));
        Assert.Equal(
            [A + ".Experimental.Unmarked", A + ".Experimental.WrongId"],
            found.Select(violation => violation.Type).Order(StringComparer.Ordinal)
        );
    }

    // A8

    [Fact]
    public void a8_g7_passes_for_the_core_assembly()
    {
        string[] names = [.. typeof(ServiceContainer).Assembly.GetReferencedAssemblies().Select(reference => reference.Name!)];
        Assert.NotEmpty(names);

        IReadOnlyList<GuardViolation> found = GuardScanner.AssemblyReferences(names);

        Assert.True(found.Count == 0, string.Join("\n", found.Select(violation => violation.Target)));
    }

    [Fact]
    public void a8_g7_reports_the_two_planted_assembly_names_and_no_other()
    {
        string[] real = [.. typeof(ServiceContainer).Assembly.GetReferencedAssemblies().Select(reference => reference.Name!)];

        IReadOnlyList<GuardViolation> found = GuardScanner.AssemblyReferences([
            .. real,
            "Newtonsoft.Json",
            "Microsoft.Extensions.Logging.Abstractions",
        ]);

        Assert.All(found, violation => Assert.Equal("G7", violation.Rule));
        Assert.Equal(
            ["Microsoft.Extensions.Logging.Abstractions", "Newtonsoft.Json"],
            found.Select(violation => violation.Target).Order(StringComparer.Ordinal)
        );
    }

    // A9

    // The tests run against the assembly this project file built, so a build that these settings govern and that
    // produced it had no warning: warnings are errors without exception, the AOT and trim analyzers are on, and no
    // analyzer warning is switched off.
    [Fact]
    public void a9_the_core_project_turns_warnings_into_errors()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "src", "Darkraise", "Darkraise.csproj")))
            directory = Path.GetDirectoryName(directory);
        Assert.NotNull(directory);

        XDocument project = XDocument.Load(Path.Combine(directory, "src", "Darkraise", "Darkraise.csproj"));

        Assert.Equal("true", Unconditional(project, "TreatWarningsAsErrors"), ignoreCase: true);
        Assert.Equal("true", Unconditional(project, "IsAotCompatible"), ignoreCase: true);
        Assert.Equal("latest-recommended", Unconditional(project, "AnalysisLevel"), ignoreCase: true);
        Assert.Empty(project.Descendants("WarningsNotAsErrors"));
        IEnumerable<string> silenced =
            from element in project.Descendants("NoWarn")
            from code in element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            where code != "$(NoWarn)" && code != "CS1591"
            select code;
        Assert.Empty(silenced);
    }

    // The value of a property the project sets exactly once, with no condition on it or on its group.
    private static string Unconditional(XDocument project, string property)
    {
        XElement element = Assert.Single(project.Descendants(property));
        Assert.Null(element.Attribute("Condition"));
        Assert.Null(element.Parent!.Attribute("Condition"));
        return element.Value.Trim();
    }

    // A11

    [Fact]
    public void a11_a_reference_in_a_lambda_an_async_method_an_iterator_and_a_nested_type_is_attributed_to_the_outermost_type()
    {
        const string nested = A + ".Nested.";

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Nested");

        Assert.DoesNotContain(found, violation => violation.Type.Contains('+'));
        string[] reportedByG1 =
        [
            .. found
                .Where(violation => violation.Rule == "G1")
                .Select(violation => violation.Type)
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(
            [
                nested + "ByCallMakeGenericType",
                nested + "ByGroupMakeGenericType",
                nested + "InAsync",
                nested + "InIterator",
                nested + "InLambda",
                nested + "InNestedType",
            ],
            reportedByG1
        );
        Assert.Empty(ScanFixtures(A + ".NotAFixtureRoot"));
    }

    [Fact]
    public void a11_a_nested_type_is_selected_by_the_namespace_of_its_outermost_type()
    {
        IReadOnlyList<GuardViolation> inside = ScanFixtures(A + ".Nested");
        IReadOnlyList<GuardViolation> beside = ScanFixtures(A + ".Nest");

        Assert.Contains(inside, violation => violation.Type == A + ".Nested.InNestedType");
        Assert.Empty(beside);
    }

    [Fact]
    public void a11_an_allow_list_naming_the_outermost_type_excuses_its_lambda_async_iterator_and_nested_code()
    {
        const string nested = A + ".Nested.";
        string[] shapes = ["InLambda", "InAsync", "InIterator", "InNestedType"];

        IReadOnlyList<GuardViolation> bare = ScanFixtures(A + ".Nested");
        IReadOnlyList<GuardViolation> listed = ScanFixtures(
            A + ".Nested",
            compile: Listed(shapes.Select(shape => nested + "Compiles" + shape).ToArray()),
            invoke: Listed(shapes.Select(shape => nested + "Invokes" + shape).ToArray()),
            suppress: Listed(nested + "SuppressesInNestedType.Run")
        );

        foreach (string shape in shapes)
        {
            Assert.Contains(bare, violation => violation.Type == nested + "Compiles" + shape && violation.Rule == "G2");
            Assert.Contains(bare, violation => violation.Type == nested + "Invokes" + shape && violation.Rule == "G3");
            Assert.DoesNotContain(listed, violation => violation.Type == nested + "Compiles" + shape);
            Assert.DoesNotContain(listed, violation => violation.Type == nested + "Invokes" + shape);
        }
        Assert.Single(bare, violation => violation.Type == nested + "SuppressesInNestedType" && violation.Rule == "G4");
        Assert.DoesNotContain(listed, violation => violation.Type == nested + "SuppressesInNestedType");
        Assert.Contains(listed, violation => violation.Type == nested + "ByCallCompile" && violation.Rule == "G2");
        Assert.Contains(listed, violation => violation.Type == nested + "ByCallInvoke" && violation.Rule == "G3");
    }

    [Theory]
    [InlineData("MakeGenericType", "G1")]
    [InlineData("Compile", "G2")]
    [InlineData("Invoke", "G3")]
    public void a11_a_method_group_is_reported_like_a_call(string member, string rule)
    {
        const string nested = A + ".Nested.";

        IReadOnlyList<GuardViolation> found = ScanFixtures(A + ".Nested");

        (string, string)[] byCall =
        [
            .. found
                .Where(violation => violation.Type == nested + "ByCall" + member)
                .Select(violation => (violation.Rule, violation.Target)),
        ];
        (string, string)[] byGroup =
        [
            .. found
                .Where(violation => violation.Type == nested + "ByGroup" + member)
                .Select(violation => (violation.Rule, violation.Target)),
        ];
        Assert.NotEmpty(byCall);
        Assert.Equal(rule, byCall[0].Item1);
        Assert.Equal(byCall, byGroup);
    }
}
