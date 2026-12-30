using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Xml.Linq;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// What every public type of the Remote module's Windows half carries. The rules for its shape are in RemoteSurfaceTests.
public sealed class RemoteMarkingTests
{
    private const string Root = "Darkraise.Win32UI.Remote";

    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly WindowsHalf = typeof(SerialTerminal).Assembly;

    private static readonly Type[] Types =
    [
        .. WindowsHalf.GetExportedTypes().Where(type => $"{type.Namespace}.".StartsWith(Root + ".", StringComparison.Ordinal)),
    ];

    // The tests below would find no fault in a list without types.
    [Fact]
    public void These_types_are_public_and_no_others() =>
        Assert.Equal(
            [
                "PageantConnector",
                "SerialFlowControl",
                "SerialParity",
                "SerialStopBits",
                "SerialTerminal",
                "SerialTerminalOptions",
                "WindowsSecretStore",
            ],
            Types.Select(type => type.Name).Order(StringComparer.Ordinal)
        );

    [Fact]
    public void Nothing_is_marked_experimental()
    {
        Assert.False(WindowsHalf.IsDefined(typeof(ExperimentalAttribute)));
        Assert.Empty(
            Types
                .SelectMany(type => type.GetMembers(Declared).Prepend(type))
                .Where(member => member.IsDefined(typeof(ExperimentalAttribute), inherit: false))
                .Select(member => $"{member.DeclaringType?.Name}.{member.Name}")
        );
    }

    // A program that is trimmed or published with NativeAOT may call all of it.
    [Fact]
    public void Nothing_asks_for_reflection_or_for_code_made_at_run_time() =>
        Assert.Empty(
            Types
                .SelectMany(type => type.GetMembers(Declared).Prepend(type))
                .Where(member =>
                    member
                        .GetCustomAttributesData()
                        .Any(data => data.AttributeType.Name.StartsWith("Requires", StringComparison.Ordinal))
                )
                .Select(member => $"{member.DeclaringType?.Name}.{member.Name}")
        );

    [Fact]
    public void Each_type_and_each_public_member_is_documented()
    {
        string[] documented =
        [
            .. XDocument
                .Load(Path.ChangeExtension(WindowsHalf.Location, ".xml"))
                .Descendants("member")
                .Where(IsDocumented)
                .Select(member => (string)member.Attribute("name")!),
        ];
        List<string> missing = [];
        foreach (Type type in Types)
        {
            if (!documented.Contains($"T:{type.FullName}"))
            {
                missing.Add($"T:{type.FullName}");
            }

            foreach ((string id, int overloads) in type.GetMembers(Declared).Select(IdOf).OfType<string>().CountBy(name => name))
            {
                int found = documented.Count(name => name == id || name.StartsWith(id + "(", StringComparison.Ordinal));
                if (found < overloads)
                {
                    missing.Add($"{id}: {found} of {overloads}");
                }
            }
        }

        Assert.Empty(missing);
    }

    // The compiler writes an inheritdoc as it stands. A tool that shows the documentation puts the text of the contract there.
    private static bool IsDocumented(XElement member) =>
        member.Element("inheritdoc") is not null || !string.IsNullOrWhiteSpace(member.Element("summary")?.Value);

    // The name of a member in the documentation file, without its parameters, or null for one that nobody writes: an accessor,
    // and the number behind an enum.
    private static string? IdOf(MemberInfo member)
    {
        string name = $"{member.DeclaringType!.FullName}.{member.Name}";
        return member switch
        {
            ConstructorInfo => $"M:{member.DeclaringType.FullName}.#ctor",
            MethodInfo { IsSpecialName: false } => $"M:{name}",
            PropertyInfo => $"P:{name}",
            FieldInfo { IsSpecialName: false } => $"F:{name}",
            EventInfo => $"E:{name}",
            _ => null,
        };
    }
}
