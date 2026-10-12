namespace Darkraise.Win32UI.Tests.Generators;

using System.Xml.Linq;
using System.Xml.Schema;
using Darkraise.Win32UI.Generators;

/// <summary>
/// DruiSchema.xsd is hand-maintained and nothing in the compiler loads it — the generator validates
/// markup against <see cref="DramlEmitSchema"/> alone. Without these tests the two drift silently, and a
/// developer trusting the XSD's IntelliSense writes markup that passes editor validation and then fails
/// the real build with DRUI002 (unknown element) or DRUI005 (unknown attribute).
/// </summary>
public class DruiSchemaParityTests
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private static XDocument LoadSchema()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Generators", "DruiSchema.xsd");
        Assert.True(File.Exists(path), $"DruiSchema.xsd was not copied to the test output ({path})");
        return XDocument.Load(path);
    }

    /// <summary>Element name → the complexType name it is declared with, from the ControlElements choice.</summary>
    private static Dictionary<string, string> ControlElements(XDocument schema) =>
        schema
            .Descendants(XName.Get("group", Xs))
            .Single(g => (string?)g.Attribute("name") == "ControlElements")
            .Descendants(XName.Get("element", Xs))
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Attribute("type")!, StringComparer.Ordinal);

    private static XElement ComplexType(XDocument schema, string name) =>
        schema.Root!.Elements(XName.Get("complexType", Xs)).Single(t => (string?)t.Attribute("name") == name);

    /// <summary>
    /// The only (element, attribute) pairs allowed to carry an enum as an unconstrained <c>xs:</c> built-in.
    /// Both are <c>IconKind</c>, whose ~1900 values would swamp the schema. The allowlist must stay exhaustive:
    /// a blanket "skip every xs:-typed attribute" rule would let a future edit downgrade a real enum attribute
    /// (say Button/Variant) to xs:string and silently switch off the value-set comparison below.
    /// </summary>
    private static readonly HashSet<(string Element, string Attribute)> UnconstrainedEnumAttributes =
    [
        ("Button", "Icon"),
        ("Icon", "Kind"),
    ];

    [Fact]
    public void Xsd_IsAValidSchema()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Generators", "DruiSchema.xsd");
        var set = new XmlSchemaSet();
        var errors = new List<string>();
        set.ValidationEventHandler += (_, e) => errors.Add(e.Message);
        set.Add(null, path);
        set.Compile();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EveryEmitSchemaElement_IsDeclaredInTheXsd()
    {
        var declared = ControlElements(LoadSchema());
        var missing = DramlEmitSchema.Elements.Keys.Where(name => !declared.ContainsKey(name)).ToList();
        Assert.True(
            missing.Count == 0,
            $"declared in DramlEmitSchema but missing from DruiSchema.xsd: {string.Join(", ", missing)}"
        );
    }

    [Fact]
    public void EveryXsdElement_ExistsInTheEmitSchema()
    {
        var declared = ControlElements(LoadSchema());
        var extra = declared.Keys.Where(name => !DramlEmitSchema.Elements.ContainsKey(name)).ToList();
        Assert.True(
            extra.Count == 0,
            $"declared in DruiSchema.xsd but unknown to the generator (would raise DRUI002): {string.Join(", ", extra)}"
        );
    }

    [Fact]
    public void XsdAttributes_MatchTheEmitSchemaAttributeSet()
    {
        var schema = LoadSchema();
        var declared = ControlElements(schema);
        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            if (!declared.TryGetValue(name, out var typeName))
                continue; // reported by EveryEmitSchemaElement_IsDeclaredInTheXsd
            var attributes = ComplexType(schema, typeName)
                .Elements(XName.Get("attribute", Xs))
                .Select(a => (string)a.Attribute("name")!)
                .ToHashSet(StringComparer.Ordinal);

            // GridPanel's Rows/Columns are emitter special cases, not AttrSpec entries.
            if (name == "GridPanel")
                attributes.ExceptWith(["Rows", "Columns"]);

            var missing = spec.Attrs.Keys.Where(a => !attributes.Contains(a)).ToList();
            var extra = attributes.Where(a => !spec.Attrs.ContainsKey(a)).ToList();
            Assert.True(missing.Count == 0, $"<{name}>: attributes missing from the XSD: {string.Join(", ", missing)}");
            Assert.True(
                extra.Count == 0,
                $"<{name}>: attributes in the XSD the generator rejects with DRUI005: {string.Join(", ", extra)}"
            );
        }
    }

    [Fact]
    public void XsdContentModel_MatchesTheEmitSchemaContainerFlag()
    {
        var schema = LoadSchema();
        var declared = ControlElements(schema);
        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            if (!declared.TryGetValue(name, out var typeName))
                continue;
            var acceptsChildren = ComplexType(schema, typeName)
                .Elements(XName.Get("sequence", Xs))
                .Elements(XName.Get("group", Xs))
                .Any(g => (string?)g.Attribute("ref") == "ControlElements");
            Assert.True(
                spec.Container == acceptsChildren,
                $"<{name}>: DramlEmitSchema.Container={spec.Container} but the XSD "
                    + $"{(acceptsChildren ? "accepts" : "rejects")} free control children"
            );
        }
    }

    [Fact]
    public void XsdEnumerations_MatchTheirWin32UiEnums()
    {
        var schema = LoadSchema();
        var declared = ControlElements(schema);
        var assembly = typeof(Darkraise.Win32UI.Draml.DramlRegistry).Assembly;

        foreach (var (name, spec) in DramlEmitSchema.Elements)
        {
            if (!declared.TryGetValue(name, out var typeName))
                continue;
            var complexType = ComplexType(schema, typeName);
            foreach (var (attrName, attr) in spec.Attrs)
            {
                if (attr.EnumType is null)
                    continue;
                var xsdAttribute = complexType
                    .Elements(XName.Get("attribute", Xs))
                    .FirstOrDefault(a => (string?)a.Attribute("name") == attrName);
                if (xsdAttribute is null)
                    continue; // reported by XsdAttributes_MatchTheEmitSchemaAttributeSet
                var xsdType = (string?)xsdAttribute.Attribute("type");
                var isBuiltIn = xsdType?.StartsWith("xs:", StringComparison.Ordinal) == true;

                if (UnconstrainedEnumAttributes.Contains((name, attrName)))
                {
                    Assert.True(
                        isBuiltIn,
                        $"<{name}> {attrName}: allowlisted as an unconstrained enum but the XSD types it as "
                            + $"'{xsdType ?? "(none)"}' — remove it from UnconstrainedEnumAttributes so its values are compared"
                    );
                    continue;
                }

                Assert.True(
                    xsdType is not null && !isBuiltIn,
                    $"<{name}> {attrName}: enum attributes must use a named simpleType so this test can compare their "
                        + $"values against the CLR enum, but the XSD types it as '{xsdType ?? "(none)"}'"
                );

                var simpleType = schema
                    .Root!.Elements(XName.Get("simpleType", Xs))
                    .FirstOrDefault(t => (string?)t.Attribute("name") == xsdType);
                Assert.True(simpleType is not null, $"<{name}> {attrName}: XSD type '{xsdType}' is not defined");

                var xsdValues = simpleType!
                    .Descendants(XName.Get("enumeration", Xs))
                    .Select(e => (string)e.Attribute("value")!)
                    .ToHashSet(StringComparer.Ordinal);
                var clrType = assembly.GetType(attr.EnumType) ?? assembly.GetType(ReplaceLastDot(attr.EnumType));
                Assert.True(clrType is not null, $"<{name}> {attrName}: enum type '{attr.EnumType}' not found");

                var clrValues = Enum.GetNames(clrType!).ToHashSet(StringComparer.Ordinal);
                Assert.True(
                    xsdValues.SetEquals(clrValues),
                    $"<{name}> {attrName}: '{xsdType}' lists [{string.Join(", ", xsdValues.Order())}] "
                        + $"but {clrType!.Name} is [{string.Join(", ", clrValues.Order())}]"
                );
            }
        }
    }

    private static string ReplaceLastDot(string typeName)
    {
        var index = typeName.LastIndexOf('.');
        return index < 0 ? typeName : string.Concat(typeName.AsSpan(0, index), "+", typeName.AsSpan(index + 1));
    }
}
