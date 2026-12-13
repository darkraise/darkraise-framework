using System.Reflection;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// A31: nothing outside Serving names it, and it names only the modules below it (so nothing of the document model or
// the editor); the AVIF codec names only Darkraise.IO, the codec module's root, Pixels, Primitives and the engine's
// exception types.
public sealed class ServingLayeringTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string Serving = "Darkraise.Imaging.Serving";
    private const string Avif = "Darkraise.Imaging.Codecs.Avif";

    // Serving names only the codec module (codecs and their options included), the pixel and primitive types, the
    // resampling, colour and metadata modules, the engine's root types and Darkraise.IO, so it can never reach the
    // document model, the formats or the editor.
    private static readonly string[] ServingUnder =
    [
        Serving,
        "Darkraise.Imaging.Codecs",
        "Darkraise.Imaging.Pixels",
        "Darkraise.Imaging.Primitives",
        "Darkraise.Imaging.Resampling",
        "Darkraise.Imaging.Color",
        "Darkraise.Imaging.Metadata",
        "Darkraise.IO",
    ];

    private static readonly string[] AvifUnder =
    [
        "Darkraise.IO",
        Avif,
        "Darkraise.Imaging.Pixels",
        "Darkraise.Imaging.Primitives",
    ];

    private static readonly Type[] CoreTypes = typeof(ImagingException).Assembly.GetTypes();

    [Fact]
    public void Layering()
    {
        var convictions = new List<string>();
        Type[] serving = [.. CoreTypes.Where(type => In(type.Namespace, Serving))];
        Type[] avif = [.. CoreTypes.Where(type => In(type.Namespace, Avif))];
        Assert.NotEmpty(serving);
        Assert.NotEmpty(avif);

        foreach (Type type in CoreTypes.Where(type => !In(type.Namespace, Serving)))
        foreach (Type referenced in References(type))
        {
            if (In(referenced.Namespace, Serving))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        foreach (Type type in serving)
        foreach (Type referenced in References(type))
        {
            if (!ServingMayName(referenced))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        foreach (Type type in avif)
        foreach (Type referenced in References(type))
        {
            if (!AvifMayName(referenced))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool ServingMayName(Type type)
    {
        string? ns = type.Namespace;
        if (ns is null || !In(ns, "Darkraise"))
            return true;
        return ns == "Darkraise.Imaging" || ServingUnder.Any(root => In(ns, root));
    }

    private static bool AvifMayName(Type type)
    {
        string? ns = type.Namespace;
        if (ns is null || !In(ns, "Darkraise"))
            return true;
        if (ns == "Darkraise.Imaging.Codecs" || AvifUnder.Any(root => In(ns, root)))
            return true;
        return ns == "Darkraise.Imaging" && typeof(Exception).IsAssignableFrom(type);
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
