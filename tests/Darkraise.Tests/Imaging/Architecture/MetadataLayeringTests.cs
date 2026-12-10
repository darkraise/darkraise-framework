using System.Reflection;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The metadata module sits above the codec module beside Resampling and Color: it names nothing of the document
// model, and the modules below it name nothing of it.
public sealed class MetadataLayeringTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string Metadata = "Darkraise.Imaging.Metadata";

    private static readonly string[] DocumentModel =
    [
        "Darkraise.Imaging.Documents",
        "Darkraise.Imaging.Formats",
        "Darkraise.Imaging.History",
        "Darkraise.Imaging.Develop",
        "Darkraise.Imaging.Rendering",
    ];

    private static readonly string[] Below =
    [
        "Darkraise.Imaging.Codecs",
        "Darkraise.Imaging.Resampling",
        "Darkraise.Imaging.Color",
    ];

    private static readonly Type[] CoreTypes = typeof(ImagingException).Assembly.GetTypes();

    [Fact]
    public void Metadata_references_no_document_model()
    {
        Type[] module = [.. CoreTypes.Where(type => In(type.Namespace, Metadata))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in References(type))
        {
            if (DocumentModel.Any(ns => In(referenced.Namespace, ns)))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }
        foreach (Type type in CoreTypes.Where(type => Below.Any(ns => In(type.Namespace, ns))))
        foreach (Type referenced in References(type))
        {
            if (In(referenced.Namespace, Metadata))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));

    private static HashSet<Type> References(Type type)
    {
        var found = new HashSet<Type>(IlTypeReferences.Of(type));
        IlTypeReferences.Add(type.BaseType, found);
        foreach (Type contract in type.GetInterfaces())
            IlTypeReferences.Add(contract, found);
        foreach (FieldInfo field in type.GetFields(Declared))
            IlTypeReferences.Add(field.FieldType, found);
        foreach (PropertyInfo property in type.GetProperties(Declared))
            IlTypeReferences.Add(property.PropertyType, found);
        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
        {
            if (method is MethodInfo info)
                IlTypeReferences.Add(info.ReturnType, found);
            foreach (ParameterInfo parameter in method.GetParameters())
                IlTypeReferences.Add(parameter.ParameterType, found);
        }
        return found;
    }
}
