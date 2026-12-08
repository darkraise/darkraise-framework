using System.Diagnostics;
using System.Reflection;
using Darkraise.AotTests;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Remote;
using Darkraise.Tests.Aot;
using Darkraise.Tests.Data.Guards;
using Darkraise.Tests.Remote.Guards;
using Xunit;

namespace Darkraise.Tests.Remote;

// Acceptance tests of the Remote module design, written from its text: the layer table, the forbidden members and types,
// the allow-list behaviour and the fuzz rule are literals here, not read from the guards' own tables.
public sealed class RemoteModuleAcceptanceTests
{
    private const string A = "Darkraise.Tests.Remote.Acceptance";
    private const string LoggingStandIn = A + ".Core.Logging";
    private const string Layers = A + ".Layers";
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly Assembly Core = typeof(ServiceContainer).Assembly;
    private static readonly Assembly Tests = typeof(RemoteModuleAcceptanceTests).Assembly;

    private static GuardRules Rules(string root) =>
        RemoteGuardRules.Production with
        {
            Root = A + "." + root,
            Logging = LoggingStandIn,
        };

    private static IReadOnlyList<GuardViolation> ScanFixtures(string root) => GuardScanner.Scan(Tests, Rules(root));

    private static Dictionary<string, string> Listed(params string[] names) =>
        names.ToDictionary(name => name, _ => "acceptance");

    // A1

    [Fact]
    public void a1_core_assembly_has_no_violation_of_rg1_to_rg6_under_the_remote_namespaces()
    {
        GuardRules production = RemoteGuardRules.Production;
        Assert.Equal("Darkraise.Remote", production.Root);

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Core, production);

        Assert.True(found.Count == 0, string.Join("\n", found));
        string[] scanned = [.. GuardScanner.Scanned(Core, production)];
        Assert.Contains("Darkraise.Remote.RemoteException", scanned);
        foreach (
            string type in new[]
            {
                "ITerminalChannel",
                "TerminalSize",
                "TerminalExit",
                "RemoteEndpoint",
                "RemoteException",
                "RemoteConnectionException",
                "RemoteProtocolException",
                "RemoteHostKeyException",
                "RemoteAuthenticationException",
                "RemoteTimeoutException",
            }
        )
            Assert.Contains("Darkraise.Remote." + type, scanned);
        Assert.All(scanned, name => Assert.StartsWith("Darkraise.Remote", name, StringComparison.Ordinal));
    }

    // A2

    private static void AssertPlanted(string rule, (string Type, string Target)[] planted)
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Members");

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
    public void a2_rg1_reports_each_forbidden_member_by_type_and_member_name()
    {
        Assert.Empty(RemoteGuardRules.Production.CompileAllowed);

        AssertPlanted(
            "RG1",
            [
                ("UsesEmit", "System.Reflection.Emit.AssemblyBuilder"),
                ("UsesMakeGenericType", "Type.MakeGenericType"),
                ("UsesMakeGenericMethod", "MethodInfo.MakeGenericMethod"),
                ("UsesActivatorCreateInstance", "Activator.CreateInstance"),
                ("UsesTypeGetType", "Type.GetType"),
                ("UsesLambdaCompile", "LambdaExpression.Compile"),
                ("UsesExpressionCompile", "Expression`1.Compile"),
            ]
        );
    }

    [Fact]
    public void a2_rg2_reports_each_reflection_invoke_member_by_type_and_member_name()
    {
        Assert.Empty(RemoteGuardRules.Production.InvokeAllowed);

        AssertPlanted(
            "RG2",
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
    }

    [Fact]
    public void a2_rg3_reports_the_member_that_carries_the_suppression_and_nothing_else_is_reported()
    {
        Assert.Empty(RemoteGuardRules.Production.SuppressAllowed);

        IReadOnlyList<GuardViolation> found = ScanFixtures("Members");

        GuardViolation single = Assert.Single(found, violation => violation.Rule == "RG3");
        Assert.Equal(A + ".Members.UsesSuppressMessage", single.Type);
        Assert.Equal("Run", single.Member);
        Assert.Equal(7 + 9 + 1, found.Count);
        Assert.All(found, violation => Assert.Contains(violation.Rule, new[] { "RG1", "RG2", "RG3" }));
    }

    [Fact]
    public void a2_near_neighbours_of_the_forbidden_members_are_not_reported()
    {
        int fixtures = Tests.GetTypes().Count(type => type.Namespace == A + ".Near");
        Assert.Equal(14, fixtures);

        IReadOnlyList<GuardViolation> found = ScanFixtures("Near");

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void a2_an_unlisted_fixture_is_reported_and_a_listed_one_is_not_reported_for_the_member_the_list_allows()
    {
        const string root = A + ".Allow.";

        IReadOnlyList<GuardViolation> bare = ScanFixtures("Allow");

        Assert.Contains(bare, violation => violation.Rule == "RG2" && violation.Type == root + "Invoker");
        Assert.Contains(
            bare,
            violation => violation.Rule == "RG3" && violation.Type == root + "Suppressing" && violation.Member == "Run"
        );

        GuardRules allowing = Rules("Allow") with
        {
            InvokeAllowed = Listed(root + "Invoker", root + "InvokerAndGeneric"),
            SuppressAllowed = Listed(root + "Suppressing.Run"),
        };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Tests, allowing);

        Assert.Equal(
            [
                ("RG1", root + "InvokerAndGeneric", "Generic"),
                ("RG2", root + "InvokerAndOtherInvoker", "Other"),
                ("RG2", root + "InvokerAndOtherInvoker", "Run"),
                ("RG2", root + "Unlisted", "Invoke"),
                ("RG3", root + "Suppressing", "Other"),
                ("RG3", root + "Unlisted", "Suppress"),
            ],
            found.Select(violation => (violation.Rule, violation.Type, violation.Member)).Order()
        );
    }

    // A3 and A4: the rows of section 4.1, written out. A source may reference itself and the targets listed for it, and a
    // sub-namespace is its parent's row. Logging is allowed from every row but Cryptography; the other two core stand-ins
    // are listed for none.

    private static readonly (string Id, string Namespace, string Row)[] Sources =
    [
        ("Root", "", "Root"),
        ("Cryptography", "Cryptography", "Cryptography"),
        ("Connections", "Connections", "Connections"),
        ("SshTransport", "Ssh.Transport", "SshTransport"),
        ("SshKeys", "Ssh.Keys", "SshKeys"),
        ("SshKnownHosts", "Ssh.KnownHosts", "SshKnownHosts"),
        ("SshAgent", "Ssh.Agent", "SshAgent"),
        ("SshAuthentication", "Ssh.Authentication", "SshAuthentication"),
        ("SshChannels", "Ssh.Channels", "SshChannels"),
        ("SshForwarding", "Ssh.Forwarding", "SshForwarding"),
        ("SshConfiguration", "Ssh.Configuration", "SshConfiguration"),
        ("Ssh", "Ssh", "Ssh"),
        ("Sftp", "Sftp", "Sftp"),
        ("Telnet", "Telnet", "Telnet"),
        ("CryptographyCurves", "Cryptography.Curves", "Cryptography"),
        ("ConnectionsProxies", "Connections.Proxies", "Connections"),
        ("SshTransportPackets", "Ssh.Transport.Packets", "SshTransport"),
        ("SshKeysParsers", "Ssh.Keys.Parsers", "SshKeys"),
        ("SshAuthenticationMethods", "Ssh.Authentication.Methods", "SshAuthentication"),
        ("SshSessions", "Ssh.Sessions", "Ssh"),
        ("SftpTransfers", "Sftp.Transfers", "Sftp"),
        ("TelnetOptions", "Telnet.Options", "Telnet"),
    ];

    private static readonly string[] OutsideTargets = ["Logging", "Entities", "DependencyInjection"];

    private static readonly Dictionary<string, string[]> Table = new()
    {
        ["Root"] = [],
        ["Cryptography"] = [],
        ["Connections"] = ["Root"],
        ["SshTransport"] = ["Root", "Cryptography", "Connections", "SshKeys"],
        ["SshKeys"] = ["Root", "Cryptography"],
        ["SshKnownHosts"] = ["Root", "SshKeys"],
        ["SshAgent"] = ["Root", "SshKeys"],
        ["SshAuthentication"] = ["Root", "SshTransport", "SshKeys", "SshAgent"],
        ["SshChannels"] = ["Root", "SshTransport"],
        ["SshForwarding"] = ["Root", "SshChannels", "Connections"],
        ["SshConfiguration"] = ["Root"],
        ["Ssh"] =
        [
            "SshTransport",
            "SshKeys",
            "SshKnownHosts",
            "SshAgent",
            "SshAuthentication",
            "SshChannels",
            "SshForwarding",
            "SshConfiguration",
            "Root",
            "Connections",
        ],
        ["Sftp"] = ["Root", "Ssh"],
        ["Telnet"] = ["Root", "Connections"],
    };

    private static string RowOf(string id) => Sources.Single(source => source.Id == id).Row;

    private static bool IsAllowed(string source, string target)
    {
        string row = RowOf(source);
        if (target == "Logging")
            return row != "Cryptography";
        if (OutsideTargets.Contains(target))
            return false;
        string targetRow = RowOf(target);
        return targetRow == row || Table[row].Contains(targetRow);
    }

    private static string CallerType(string source)
    {
        string @namespace = Sources.Single(entry => entry.Id == source).Namespace;
        return (@namespace.Length == 0 ? Layers : Layers + "." + @namespace) + ".Caller";
    }

    private static IEnumerable<(string Type, string Member)> Pairs(bool allowed) =>
        from source in Sources
        from target in Sources.Select(entry => entry.Id).Concat(OutsideTargets)
        where IsAllowed(source.Id, target) == allowed
        select (CallerType(source.Id), "To_" + target);

    [Fact]
    public void a3_every_reference_the_table_does_not_allow_is_reported_when_made_by_a_call()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        GuardViolation[] callers = [.. found.Where(violation => violation.Type.EndsWith(".Caller", StringComparison.Ordinal))];
        Assert.Equal(Pairs(allowed: false).Order(), callers.Select(violation => (violation.Type, violation.Member)).Order());
        Assert.All(callers, violation => Assert.Equal("RG4", violation.Rule));
        Assert.All(callers, violation => Assert.Equal("body", violation.Position));
        Assert.Equal(callers.Length, found.Count);
        Assert.True(Pairs(allowed: false).Count() > 350);
    }

    [Fact]
    public void a3_a_row_does_not_inherit_what_the_rows_it_lists_may_reference()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        Assert.Contains((CallerType("SshAuthentication"), "To_Cryptography"), reported);
        Assert.Contains((CallerType("SshAuthentication"), "To_Connections"), reported);
        Assert.Contains((CallerType("SshChannels"), "To_SshKeys"), reported);
        Assert.Contains((CallerType("Sftp"), "To_SshKeys"), reported);
        Assert.Contains((CallerType("Cryptography"), "To_Root"), reported);
        Assert.Contains((CallerType("Root"), "To_Ssh"), reported);
    }

    [Fact]
    public void a3_telnet_and_the_ssh_rows_never_reference_each_other_and_nothing_references_sftp()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        foreach ((string id, _, _) in Sources.Where(source => source.Row.StartsWith("Ssh", StringComparison.Ordinal)))
        {
            Assert.Contains((CallerType("Telnet"), "To_" + id), reported);
            Assert.Contains((CallerType(id), "To_Telnet"), reported);
        }
        foreach ((string id, _, _) in Sources.Where(source => source.Row != "Sftp"))
            Assert.Contains((CallerType(id), "To_Sftp"), reported);
    }

    [Fact]
    public void a3_one_forbidden_pair_is_reported_in_every_metadata_position()
    {
        const string telnet = A + ".Positions.Telnet.";
        const string keys = A + ".Positions.Ssh.Keys.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Positions");

        Assert.All(found, violation => Assert.Equal("RG4", violation.Rule));
        Assert.All(found, violation => Assert.StartsWith(keys, violation.Target, StringComparison.Ordinal));
        HashSet<(string, string, string)> reported = [.. found.Select(v => (v.Type, v.Member, v.Position))];
        (string Type, string Member, string Position)[] positions =
        [
            ("BaseHolder", "", "base"),
            ("InterfaceHolder", "", "interface"),
            ("ConstraintHolder`1", "", "constraint"),
            ("AttributeHolder", "", "attribute"),
            ("Members", "Field", "field"),
            ("Members", "Property", "property"),
            ("Members", "Occurred", "event"),
            ("Members", "ParameterSignature", "signature"),
            ("Members", "ReturnSignature", "signature"),
            ("Members", "Local", "local"),
            ("Members", "Constraint", "constraint"),
            ("Members", "Catch", "catch"),
            ("Members", "Call", "body"),
            ("Members", "Creation", "body"),
            ("Members", "Cast", "body"),
            ("Members", "TypeOf", "body"),
            ("Members", "Tagged", "attribute"),
            ("Members", "Linked", "attribute"),
        ];
        foreach ((string type, string member, string position) in positions)
            Assert.True(reported.Contains((telnet + type, member, position)), $"{type}.{member} is not reported at {position}");
    }

    [Fact]
    public void a3_a_string_attribute_argument_that_names_a_forbidden_type_is_reported_and_an_allowed_one_is_not()
    {
        const string telnet = A + ".Positions.Telnet.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Positions");

        GuardViolation named = Assert.Single(found, violation => violation.Member == "Named");
        Assert.Equal(telnet + "Members", named.Type);
        Assert.Equal(A + ".Positions.Ssh.Keys.Marker", named.Target);
        Assert.DoesNotContain(found, violation => violation.Member is "NamedOutside" or "NamedAllowed");
    }

    [Fact]
    public void a4_every_reference_the_table_allows_is_not_reported()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        (string Type, string Member)[] allowed = [.. Pairs(allowed: true)];
        Assert.True(allowed.Length > 100);
        foreach ((string type, string member) in allowed)
        {
            Assert.NotNull(Tests.GetType(type)?.GetMethod(member, Declared));
            Assert.DoesNotContain((type, member), reported);
        }
    }

    [Fact]
    public void a4_a_sub_namespace_is_checked_as_its_parents_row()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        HashSet<(string, string)> reported = [.. found.Select(violation => (violation.Type, violation.Member))];
        Assert.DoesNotContain((CallerType("SshTransportPackets"), "To_SshTransport"), reported);
        Assert.DoesNotContain((CallerType("SshTransportPackets"), "To_SshKeysParsers"), reported);
        Assert.DoesNotContain((CallerType("SshTransport"), "To_SshKeysParsers"), reported);
        Assert.DoesNotContain((CallerType("SshAuthentication"), "To_SshTransportPackets"), reported);
        Assert.DoesNotContain((CallerType("SshAuthenticationMethods"), "To_SshTransport"), reported);
        Assert.DoesNotContain((CallerType("Ssh"), "To_SshTransportPackets"), reported);
        Assert.DoesNotContain((CallerType("SshSessions"), "To_SshTransport"), reported);
        Assert.DoesNotContain((CallerType("Sftp"), "To_SshSessions"), reported);
        Assert.DoesNotContain((CallerType("TelnetOptions"), "To_ConnectionsProxies"), reported);
        Assert.Contains((CallerType("SshTransportPackets"), "To_SshAuthentication"), reported);
        Assert.Contains((CallerType("SshKeysParsers"), "To_SshTransport"), reported);
        Assert.Contains((CallerType("SshSessions"), "To_Sftp"), reported);
        Assert.Contains((CallerType("TelnetOptions"), "To_SshKeysParsers"), reported);
        Assert.Contains((CallerType("CryptographyCurves"), "To_Root"), reported);
        Assert.DoesNotContain((CallerType("SshTransportPackets"), "To_Logging"), reported);
    }

    [Fact]
    public void a4_logging_is_allowed_from_every_row_but_cryptography_and_reported_from_that_one()
    {
        Assert.Equal("Darkraise.Logging", RemoteGuardRules.Production.Logging);

        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        string[] fromCryptography = ["Cryptography", "CryptographyCurves"];
        Assert.Equal(
            fromCryptography.Select(CallerType).Order(),
            found.Where(violation => violation.Member == "To_Logging").Select(violation => violation.Type).Order()
        );
        Assert.Equal(Sources.Length - 2, Sources.Count(source => IsAllowed(source.Id, "Logging")));
    }

    [Fact]
    public void a4_a_reference_from_any_row_to_another_core_namespace_is_reported()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Layers");

        string[] everyCaller = [.. Sources.Select(source => CallerType(source.Id)).Order()];
        Assert.Equal(everyCaller, found.Where(violation => violation.Member == "To_Entities").Select(v => v.Type).Order());
        Assert.Equal(
            everyCaller,
            found.Where(violation => violation.Member == "To_DependencyInjection").Select(v => v.Type).Order()
        );
    }

    // A5

    [Fact]
    public void a5_rg5_reports_unmarked_and_wrongly_marked_public_types_and_every_public_type_in_cryptography()
    {
        const string surface = A + ".Surface.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Surface");

        Assert.All(found, violation => Assert.Equal("RG5", violation.Rule));
        Assert.Equal(
            [
                surface + "Cryptography.PublicMarked",
                surface + "Cryptography.PublicUnmarked",
                surface + "DataId",
                surface + "Unmarked",
                surface + "WrongId",
            ],
            found
                .Select(violation => violation.Type)
                .Where(type => !type.Contains("Curves", StringComparison.Ordinal))
                .Distinct()
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void a5_a_non_public_type_and_a_public_nested_type_inside_an_attributed_type_are_not_reported()
    {
        const string surface = A + ".Surface.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Surface");

        string[] reported = [.. found.Select(violation => violation.Type).Distinct()];
        Assert.DoesNotContain(surface + "Marked", reported);
        Assert.DoesNotContain(surface + "InternalUnmarked", reported);
        Assert.DoesNotContain(surface + "Cryptography.InternalUnmarked", reported);
        Assert.DoesNotContain(surface + "Cryptography.InternalMarked", reported);
        Assert.DoesNotContain(reported, type => type.StartsWith(surface + "Outer", StringComparison.Ordinal));
    }

    [Fact]
    public void a5_a_public_type_in_a_sub_namespace_of_cryptography_is_reported_even_with_the_attribute()
    {
        IReadOnlyList<GuardViolation> found = ScanFixtures("Surface");

        GuardViolation single = Assert.Single(found, violation => violation.Type.Contains("Curves", StringComparison.Ordinal));
        Assert.Equal("RG5", single.Rule);
        Assert.Equal(A + ".Surface.Cryptography.Curves.DeepPublicMarked", single.Type);
    }

    // A6

    [Fact]
    public void a6_each_forbidden_type_and_a_subclass_of_dsa_and_zlibstream_are_reported_by_rg6()
    {
        const string framework = A + ".Framework.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Framework");

        GuardViolation[] ofRule = [.. found.Where(violation => violation.Rule == "RG6")];
        (string Type, string Target)[] planted =
        [
            ("UsesDsa", "System.Security.Cryptography.DSA"),
            ("UsesMd5", "System.Security.Cryptography.MD5"),
            ("UsesHmacMd5", "System.Security.Cryptography.HMACMD5"),
            ("UsesTripleDes", "System.Security.Cryptography.TripleDES"),
            ("UsesDes", "System.Security.Cryptography.DES"),
            ("UsesRc2", "System.Security.Cryptography.RC2"),
            ("UsesDsaSubclass", A + ".FrameworkSupport.FixtureDsa"),
            ("UsesZLibStream", "System.IO.Compression.ZLibStream"),
        ];
        foreach ((string type, string target) in planted)
        {
            GuardViolation[] own = [.. ofRule.Where(violation => violation.Type == framework + type)];
            Assert.True(own.Length >= 1, $"{type} is not reported by RG6");
            Assert.Contains(own, violation => violation.Member == "Run" && violation.Target == target);
        }
    }

    [Fact]
    public void a6_any_other_type_of_system_io_compression_is_reported()
    {
        const string framework = A + ".Framework.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Framework");

        foreach (string type in new[] { "UsesGZipStream", "UsesCompressionLevel" })
            Assert.Contains(found, violation => violation.Rule == "RG6" && violation.Type == framework + type);
    }

    [Fact]
    public void a6_sha256_aes_and_hmacsha1_are_not_reported()
    {
        const string framework = A + ".Framework.";

        IReadOnlyList<GuardViolation> found = ScanFixtures("Framework");

        Assert.NotNull(Tests.GetType(framework + "UsesSha256AesHmacSha1"));
        Assert.DoesNotContain(found, violation => violation.Type == framework + "UsesSha256AesHmacSha1");
        Assert.DoesNotContain(found, violation => violation.Type == framework + "UsesOtherAllowedAlgorithms");
        Assert.All(found.Where(violation => violation.Rule != "RG4"), violation => Assert.Equal("RG6", violation.Rule));
    }

    [Fact]
    public void a6_a_fixture_on_the_allow_list_is_not_reported_for_the_type_the_list_allows()
    {
        const string framework = A + ".Framework.";
        GuardRules allowing = Rules("Framework") with
        {
            FrameworkAllowed = Listed(
                framework + "ListedForMd5 -> System.Security.Cryptography.MD5",
                framework + "ListedForMd5Only -> System.Security.Cryptography.MD5"
            ),
        };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Tests, allowing);

        Assert.DoesNotContain(found, violation => violation.Type == framework + "ListedForMd5Only");
        GuardViolation single = Assert.Single(found, violation => violation.Type == framework + "ListedForMd5");
        Assert.Equal("Other", single.Member);
        Assert.Equal("System.Security.Cryptography.DES", single.Target);
        Assert.Contains(found, violation => violation.Type == framework + "UsesMd5");
        Assert.Empty(RemoteGuardRules.Production.FrameworkAllowed);
    }

    // A7

    [Fact]
    public void a7_planted_sources_are_reported_and_the_module_folder_is_clean()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "Darkraise", "Remote");
        Assert.True(Directory.Exists(folder), folder);
        string copy = Path.Combine(Path.GetTempPath(), "darkraise-remote-acceptance-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(folder, path);
                string target = Path.Combine(copy, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path, target);
            }
            Assert.Empty(RemoteNamespaceRule.Faults(copy));

            Plant(copy, "Planted/OutsideRemote.cs", "namespace Darkraise.Net;\n\ninternal sealed class Planted;\n");
            Plant(
                copy,
                "Planted/TwoNamespaces.cs",
                "namespace Darkraise.Remote;\n\nnamespace Darkraise.Remote.Ssh;\n\ninternal sealed class Planted;\n"
            );
            Plant(copy, "Planted/NoNamespace.cs", "internal sealed class Planted;\n");
            Plant(copy, "Planted/BlockScoped.cs", "namespace Darkraise.Remote\n{\n    internal sealed class Planted;\n}\n");

            IReadOnlyList<string> faults = RemoteNamespaceRule.Faults(copy);

            Assert.Equal(4, faults.Count);
            foreach (string name in new[] { "OutsideRemote.cs", "TwoNamespaces.cs", "NoNamespace.cs", "BlockScoped.cs" })
                Assert.Single(faults, fault => fault.Contains(name, StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(copy))
                Directory.Delete(copy, recursive: true);
        }

        IReadOnlyList<string> own = RemoteNamespaceRule.Faults(folder);

        Assert.True(own.Count == 0, string.Join("\n", own));
    }

    private static void Plant(string directory, string relative, string text)
    {
        string path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // A8

    private static readonly string[] ParsingNamespaces =
    [
        "Connections",
        "Ssh.Transport",
        "Ssh.Keys",
        "Ssh.KnownHosts",
        "Ssh.Agent",
        "Ssh.Authentication",
        "Ssh.Channels",
        "Ssh.Forwarding",
        "Ssh.Configuration",
        "Sftp",
        "Telnet",
    ];

    private static string FuzzPrefix(string parsing) => "remote-" + parsing.ToLowerInvariant().Replace('.', '-') + "-";

    [Fact]
    public void a8_a_namespace_that_holds_a_type_and_has_no_target_is_reported_for_each_of_the_eleven()
    {
        Assert.Equal(11, ParsingNamespaces.Length);

        foreach (string parsing in ParsingNamespaces)
        {
            IReadOnlyList<string> direct = RemoteFuzzRule.Missing(["Darkraise.Remote." + parsing], [], []);
            IReadOnlyList<string> viaSub = RemoteFuzzRule.Missing(["Darkraise.Remote." + parsing + ".Inner"], [], []);

            Assert.True(direct.Count == 1, $"{parsing}: {direct.Count} lines reported");
            Assert.Contains("Darkraise.Remote." + parsing, direct[0], StringComparison.Ordinal);
            Assert.True(viaSub.Count == 1, $"{parsing} through a sub-namespace: {viaSub.Count} lines reported");
        }
    }

    [Fact]
    public void a8_the_three_failures_are_reported_and_the_namespaces_that_pass_are_not()
    {
        string[] namespaces =
        [
            "Darkraise.Remote",
            "Darkraise.Remote.Cryptography",
            "Darkraise.Remote.Ssh.Transport",
            "Darkraise.Remote.Ssh.Authentication.Methods",
            "Darkraise.Remote.Ssh.Forwarding",
            "Darkraise.Remote.Sftp",
        ];
        string[] targets =
        [
            "remote-ssh-transport-packets",
            "remote-ssh-forwarding-socks",
            "remote-ssh-keys-parser",
            "png-decode",
        ];
        string[] assets = ["fuzz.remote-ssh-transport-packets", "fuzz.png-decode"];

        IReadOnlyList<string> missing = RemoteFuzzRule.Missing(namespaces, targets, assets);

        Assert.Equal(3, missing.Count);
        Assert.Single(missing, line => line.Contains("Ssh.Authentication", StringComparison.Ordinal));
        Assert.Single(missing, line => line.Contains("Ssh.Forwarding", StringComparison.Ordinal));
        Assert.Single(missing, line => line.Contains("Sftp", StringComparison.Ordinal));
        Assert.Contains(missing, line => line.Contains("remote-ssh-forwarding-socks", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, line => line.Contains("Cryptography", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, line => line.Contains("Ssh.Transport", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, line => line.Contains("Ssh.Keys", StringComparison.Ordinal));
    }

    [Fact]
    public void a8_a_target_of_another_namespace_does_not_count_and_neither_does_an_id_without_the_trailing_hyphen()
    {
        IReadOnlyList<string> other = RemoteFuzzRule.Missing(
            ["Darkraise.Remote.Sftp"],
            ["remote-ssh-transport-packets"],
            ["fuzz.remote-ssh-transport-packets"]
        );
        Assert.Single(other);

        IReadOnlyList<string> noHyphen = RemoteFuzzRule.Missing(
            ["Darkraise.Remote.Ssh.Keys"],
            ["remote-ssh-keys", "remote-ssh-keysx-parse"],
            ["fuzz.remote-ssh-keys", "fuzz.remote-ssh-keysx-parse"]
        );
        Assert.Single(noHyphen);

        IReadOnlyList<string> noPrefixOnAsset = RemoteFuzzRule.Missing(
            ["Darkraise.Remote.Ssh.Keys"],
            ["remote-ssh-keys-parse"],
            ["remote-ssh-keys-parse"]
        );
        Assert.Single(noPrefixOnAsset);

        Assert.Empty(
            RemoteFuzzRule.Missing(["Darkraise.Remote.Ssh.Keys"], ["remote-ssh-keys-parse"], ["fuzz.remote-ssh-keys-parse"])
        );
        foreach (string parsing in ParsingNamespaces)
        {
            string id = FuzzPrefix(parsing) + "target";
            Assert.Empty(RemoteFuzzRule.Missing(["Darkraise.Remote." + parsing], [id], ["fuzz." + id]));
        }
    }

    [Fact]
    public void a8_a_namespace_without_a_type_and_cryptography_and_the_root_are_never_reported()
    {
        Assert.Empty(RemoteFuzzRule.Missing([], [], []));
        Assert.Empty(RemoteFuzzRule.Missing(["Darkraise.Remote.Cryptography", "Darkraise.Remote"], [], []));
        Assert.Empty(RemoteFuzzRule.Missing(["Darkraise.Remote.Cryptography.Curves", "Darkraise.Remote.Ssh"], [], []));
        Assert.Empty(RemoteFuzzRule.Missing(["Darkraise.Other.Sftp"], [], []));
        Assert.Empty(RemoteFuzzRule.Missing(["Darkraise.Remote.Sftpx", "Darkraise.RemoteSftp"], [], []));
    }

    [Fact]
    public void a8_over_the_core_assembly_the_fuzz_targets_and_the_register_nothing_is_reported()
    {
        IEnumerable<string> namespaces = Core.GetTypes().Select(type => type.Namespace).OfType<string>().Distinct();
        IEnumerable<string> targets = FuzzTargets.All.Select(target => target.Id);
        IEnumerable<string> assets = VerificationAssets.Locate().Register.Assets.Select(asset => asset.Id);

        IReadOnlyList<string> missing = RemoteFuzzRule.Missing(namespaces, targets, assets);

        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    // A9

    [Fact]
    public void a9_only_the_four_scanner_files_of_the_data_guards_changed_on_this_branch()
    {
        string root = RepositoryRoot();
        string? mergeBase = Git(root, "merge-base", "HEAD", "master")?.Trim();
        if (string.IsNullOrEmpty(mergeBase))
            Assert.Skip("the merge base with master is not available in this checkout");

        string? changed = Git(root, "diff", "--name-only", mergeBase, "--", "tests/Darkraise.Tests/Data/Guards");

        Assert.NotNull(changed);
        string[] files = [.. changed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        string[] allowed =
        [
            "tests/Darkraise.Tests/Data/Guards/GuardScanner.cs",
            "tests/Darkraise.Tests/Data/Guards/LayerTable.cs",
            "tests/Darkraise.Tests/Data/Guards/GuardRules.cs",
            "tests/Darkraise.Tests/Data/Guards/GuardFixtures.cs",
        ];
        Assert.Empty(files.Except(allowed));
        Assert.DoesNotContain(files, file => file.EndsWith("Tests.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.EndsWith(".acceptance.cs", StringComparison.Ordinal));
    }

    private static string? Git(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using Process process = Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            Task.WaitAll(output, error);
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // A10

    [Fact]
    public void a10_the_core_project_turns_warnings_into_errors_and_the_module_has_no_native_import()
    {
        string project = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Darkraise.csproj"));
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", project, StringComparison.Ordinal);
        Assert.DoesNotContain("<WarningsNotAsErrors>", project, StringComparison.Ordinal);

        Type[] remote =
        [
            .. Core.GetTypes().Where(type => type.Namespace?.StartsWith("Darkraise.Remote", StringComparison.Ordinal) == true),
        ];
        Assert.NotEmpty(remote);
        const BindingFlags all =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static;
        Assert.DoesNotContain(
            remote.SelectMany(type => type.GetMethods(all)),
            method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl)
        );
    }

    // A12

    [Fact]
    public void a12_the_module_editorconfig_makes_cs1591_an_error_and_the_check_guard_sees_the_folder()
    {
        string source = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        string config = Path.Combine(source, "Remote", ".editorconfig");
        Assert.True(File.Exists(config), config);

        string[] severities =
        [
            .. File.ReadLines(config)
                .Select(line => line.Split('#', ';')[0].Split('=', 2))
                .Where(pair =>
                    pair.Length == 2
                    && pair[0].Trim().Equals("dotnet_diagnostic.CS1591.severity", StringComparison.OrdinalIgnoreCase)
                )
                .Select(pair => pair[1].Trim()),
        ];
        Assert.Equal(["error"], severities);
        Assert.Contains("Remote", ModuleGuard.Folders(source));
    }

    // A15

    private static string? FirstFencedBlockWith(string[] lines, string needle)
    {
        for (int open = 0; open < lines.Length; open++)
        {
            if (!lines[open].TrimStart().StartsWith("```", StringComparison.Ordinal))
                continue;
            int close = Array.FindIndex(lines, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
            if (close < 0)
                return null;
            string block = string.Join("\n", lines[(open + 1)..close].Select(line => line.Trim()));
            if (block.Contains(needle, StringComparison.Ordinal))
                return block;
            open = close;
        }
        return null;
    }

    private static string[] MarkedBlock(string[] lines, string start, string end)
    {
        int first = Array.FindIndex(lines, line => line.Trim() == start);
        Assert.True(first >= 0, "no " + start);
        int last = Array.FindIndex(lines, first + 1, line => line.Trim() == end);
        Assert.True(last > first, "no " + end);
        return [.. lines[(first + 1)..last].Select(line => line.Trim())];
    }

    [Fact]
    public void a15_the_readme_sample_equals_the_body_of_a_test_in_the_remote_test_folder()
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Remote", "README.md"));
        string? sample = FirstFencedBlockWith(readme, "ReadAsync(");
        Assert.NotNull(sample);

        bool equal = false;
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "tests", "Darkraise.Tests", "Remote"), "*.cs"))
        {
            string[] lines = File.ReadAllLines(path);
            int marker = Array.FindIndex(
                lines,
                line => line.Trim().StartsWith("// README:", StringComparison.Ordinal) && line.Trim() != "// README:end"
            );
            if (marker < 0)
                continue;
            int end = Array.FindIndex(lines, marker + 1, line => line.Trim() == "// README:end");
            if (end > marker && string.Join("\n", lines[(marker + 1)..end].Select(line => line.Trim())) == sample)
                equal = true;
        }

        Assert.True(equal, "no test body between // README:<name> and // README:end equals the README sample");
    }

    [Fact]
    public async Task a15_the_sample_reads_every_byte_before_an_orderly_end_and_then_zero()
    {
        string[] own = File.ReadAllLines(
            Path.Combine(RepositoryRoot(), "tests", "Darkraise.Tests", "Remote", "remote-module.acceptance.cs")
        );
        string[] readme = File.ReadAllLines(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Remote", "README.md"));
        Assert.Equal(
            FirstFencedBlockWith(readme, "ReadAsync("),
            string.Join("\n", MarkedBlock(own, "// QA:sample-begin", "// QA:sample-end"))
        );

        byte[] payload = [.. Enumerable.Range(0, 10_000).Select(index => (byte)(index * 7))];
        var channel = new ScriptedChannel([payload[..3000], payload[3000..4097], payload[4097..]], failure: null, exitCode: 7);
        using var output = new MemoryStream();

        TerminalExit exit = await RunSample(channel, output, TestContext.Current.CancellationToken);

        Assert.Equal(payload, output.ToArray());
        Assert.Equal(new TerminalExit(7), exit);
        Assert.Equal(0, await channel.ReadAsync(new byte[16], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task a15_for_a_failing_channel_the_sample_reads_what_arrived_then_sees_the_completion_fault()
    {
        byte[] payload = [.. Enumerable.Range(0, 5000).Select(index => (byte)(index * 3))];
        var failure = new RemoteConnectionException("link lost", isTransient: true, new RemoteEndpoint("example.org", 22));
        var channel = new ScriptedChannel([payload[..2500], payload[2500..]], failure, exitCode: 0);
        using var output = new MemoryStream();

        RemoteException thrown = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            RunSample(channel, output, TestContext.Current.CancellationToken)
        );

        Assert.Equal(payload, output.ToArray());
        Assert.Same(failure, thrown);
        RemoteException faulted = await Assert.ThrowsAnyAsync<RemoteException>(() => channel.Completion);
        Assert.Same(failure, faulted);
    }

    private static async Task<TerminalExit> RunSample(
        ITerminalChannel channel,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        // QA:sample-begin
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await channel.ReadAsync(buffer, cancellationToken)) > 0)
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        return await channel.Completion;
        // QA:sample-end
    }

    private sealed class ScriptedChannel(byte[][] chunks, Exception? failure, int exitCode) : ITerminalChannel
    {
        private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _chunk;
        private int _offset;

        public Task<TerminalExit> Completion => _completion.Task;

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_chunk < chunks.Length)
            {
                ReadOnlyMemory<byte> rest = chunks[_chunk].AsMemory(_offset);
                int count = Math.Min(rest.Length, buffer.Length);
                rest[..count].CopyTo(buffer);
                _offset += count;
                if (_offset == chunks[_chunk].Length)
                {
                    _chunk++;
                    _offset = 0;
                }
                return ValueTask.FromResult(count);
            }
            if (failure is not null)
            {
                _completion.TrySetException(failure);
                return ValueTask.FromException<int>(failure);
            }

            _completion.TrySetResult(new TerminalExit(exitCode));
            return ValueTask.FromResult(0);
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // A16

    private static readonly string[] ExceptionTypes =
    [
        "RemoteException",
        "RemoteConnectionException",
        "RemoteProtocolException",
        "RemoteHostKeyException",
        "RemoteAuthenticationException",
        "RemoteTimeoutException",
    ];

    [Fact]
    public void a16_a_check_is_registered_under_remote_and_the_guard_asks_for_no_allow_list_entry_for_the_folder()
    {
        string source = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        IReadOnlyList<string> folders = ModuleGuard.Folders(source);
        string[] modules = [.. CheckRegistry.All.Select(check => check.Module).Distinct()];

        Assert.Contains("Remote", modules);
        string[] remoteFolders =
        [
            .. folders.Where(folder => folder == "Remote" || folder.StartsWith("Remote/", StringComparison.Ordinal)),
        ];
        Assert.Contains("Remote", remoteFolders);
        Assert.Empty(ModuleGuard.Problems(remoteFolders, modules, new Dictionary<string, string>()));
    }

    [Fact]
    public void a16_the_remote_checks_pass_and_construct_an_endpoint_and_each_exception_type()
    {
        Check[] remote = [.. CheckRegistry.All.Where(check => check.Module == "Remote")];
        Assert.NotEmpty(remote);

        foreach (Check check in remote)
        {
            using StringWriter output = new();
            using StringWriter error = new();

            int exit = CheckHost.Run([], [check], Platform.Current(), output, error, () => DateTimeOffset.UtcNow);

            Assert.True(exit == 0, output.ToString());
        }

        string text = File.ReadAllText(
            Path.Combine(RepositoryRoot(), "tests", "Darkraise.AotTests", "Modules", "RemoteChecks.cs")
        );
        Assert.Contains("new RemoteEndpoint(", text, StringComparison.Ordinal);
        foreach (string type in ExceptionTypes)
            Assert.Contains("new " + type + "(", text, StringComparison.Ordinal);
        foreach (string literal in new[] { "example.org:22", "[::1]:22", "65536", "65535", "IsTransient" })
            Assert.Contains(literal, text, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
