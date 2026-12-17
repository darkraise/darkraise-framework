using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Bits;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The portable codec module (Darkraise.IO, Darkraise.Imaging.Pixels, Darkraise.Imaging.Codecs*) depends on nothing else
// in the core assembly except the geometry it shares and the file-format failures it throws.
public sealed class CodecModuleBoundaryTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Assembly Core = typeof(ImagingException).Assembly;

    [Fact]
    public void CodecModule_ReferencesOnlyItsAllowlist()
    {
        Type[] module = [.. Core.GetTypes().Where(InModule)];
        Assert.Contains(module, type => type.Name == "CodecRegistry");

        var convictions = new List<string>();
        foreach (Type type in module)
        {
            foreach (Type referenced in References(type))
            {
                if (referenced.Assembly == Core && !InModule(referenced) && !Allowed(referenced))
                    convictions.Add($"{type.FullName} -> {referenced.FullName}");
            }
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void TheCheckCatchesABodyReference()
    {
        IReadOnlySet<Type> found = IlTypeReferences.Of(typeof(BodyProbe));

        Assert.Contains(typeof(TileFormat), found);
        Assert.Contains(typeof(DocumentLimits), found);
    }

    [Fact]
    public void IoSubNamespaces_AreInTheModule()
    {
        Assert.True(InModule(typeof(MsbBitReader)));
        Assert.True(InModule(typeof(LsbBitReader)));
        Assert.True(InModule(typeof(BitOrder)));
        Assert.True(InModuleNamespace("Darkraise.IO.Containers"));
        Assert.False(InModuleNamespace("Darkraise.IOx"));
        Assert.False(InModuleNamespace("Darkraise.Imaging.Kernels"));
    }

    [Fact]
    public void NewPrimitives_AreInTheModuleAndInternal()
    {
        Type[] primitives =
        [
            typeof(MsbBitReader),
            typeof(Darkraise.IO.Compression.LzwDecoder),
            typeof(Darkraise.IO.Containers.TiffReader),
            typeof(Darkraise.Imaging.Codecs.Dct.JpegIdct),
            typeof(Darkraise.Imaging.Pixels.JpegColor),
            typeof(Darkraise.Imaging.Pixels.YCbCrMatrix),
            typeof(Darkraise.Imaging.Pixels.SimdSupport),
            typeof(Darkraise.Imaging.Pixels.SimdOps),
            typeof(Darkraise.IO.AllocationHook),
        ];
        foreach (Type type in primitives)
            Assert.True(InModule(type), $"{type.FullName} is outside the codec module");

        string[] internalNamespaces =
        [
            "Darkraise.IO.Bits",
            "Darkraise.IO.Compression",
            "Darkraise.IO.Containers",
            "Darkraise.Imaging.Codecs.Dct",
        ];
        string[] internalTypes =
        [
            "Darkraise.IO.AllocationHook",
            "Darkraise.Imaging.Pixels.SimdSupport",
            "Darkraise.Imaging.Pixels.SimdOps",
            "Darkraise.Imaging.Pixels.JpegColor",
            "Darkraise.Imaging.Pixels.JpegResample",
            "Darkraise.Imaging.Pixels.YCbCrMatrix",
            "Darkraise.Imaging.Pixels.RgbLayout",
            "Darkraise.Imaging.Pixels.YCbCrStandard",
        ];
        Assert.All(internalTypes, name => Assert.NotNull(Core.GetType(name)));

        string[] visible =
        [
            .. Core.GetTypes()
                .Where(type => type.IsVisible)
                .Where(type =>
                {
                    Type outermost = type;
                    while (outermost.DeclaringType is { } declaring)
                        outermost = declaring;
                    return internalNamespaces.Contains(outermost.Namespace) || internalTypes.Contains(outermost.FullName);
                })
                .Select(type => type.FullName!)
                .Order(StringComparer.Ordinal),
        ];
        Assert.True(visible.Length == 0, "public: " + string.Join(", ", visible));
    }

    private static bool InModule(Type type) => InModuleNamespace(type.Namespace);

    private static bool InModuleNamespace(string? ns) =>
        ns is "Darkraise.IO" or "Darkraise.Imaging.Pixels" or "Darkraise.Imaging.Codecs"
        || ns?.StartsWith("Darkraise.IO.", StringComparison.Ordinal) == true
        || ns?.StartsWith("Darkraise.Imaging.Codecs.", StringComparison.Ordinal) == true;

    // Compiler-emitted helpers (<PrivateImplementationDetails>, embedded nullable attributes) belong to no namespace's
    // design and are excused through their outermost type.
    private static bool Allowed(Type type)
    {
        Type outermost = type;
        while (outermost.DeclaringType is { } declaring)
            outermost = declaring;
        return type == typeof(SizeI)
            || type == typeof(RectI)
            || type == typeof(PointI)
            || type == typeof(PointD)
            || typeof(FileFormatException).IsAssignableFrom(type)
            || outermost.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);
    }

    private static HashSet<Type> References(Type type)
    {
        var found = new HashSet<Type>(IlTypeReferences.Of(type));
        IlTypeReferences.Add(type.BaseType, found);
        foreach (Type contract in type.GetInterfaces())
            IlTypeReferences.Add(contract, found);
        foreach (Type parameter in type.IsGenericTypeDefinition ? type.GetGenericArguments() : [])
        foreach (Type constraint in parameter.GetGenericParameterConstraints())
            IlTypeReferences.Add(constraint, found);
        foreach (Type nested in type.GetNestedTypes(Declared))
            IlTypeReferences.Add(nested, found);
        AddAttributes(type.GetCustomAttributesData(), found);
        foreach (FieldInfo field in type.GetFields(Declared))
        {
            IlTypeReferences.Add(field.FieldType, found);
            AddAttributes(field.GetCustomAttributesData(), found);
        }
        foreach (PropertyInfo property in type.GetProperties(Declared))
        {
            IlTypeReferences.Add(property.PropertyType, found);
            AddAttributes(property.GetCustomAttributesData(), found);
        }
        foreach (EventInfo @event in type.GetEvents(Declared))
            IlTypeReferences.Add(@event.EventHandlerType, found);
        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
        {
            if (method is MethodInfo info)
                IlTypeReferences.Add(info.ReturnType, found);
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                IlTypeReferences.Add(parameter.ParameterType, found);
                AddAttributes(parameter.GetCustomAttributesData(), found);
            }
            foreach (Type argument in method.IsGenericMethodDefinition ? method.GetGenericArguments() : [])
            foreach (Type constraint in argument.GetGenericParameterConstraints())
                IlTypeReferences.Add(constraint, found);
            AddAttributes(method.GetCustomAttributesData(), found);
        }
        return found;
    }

    private static void AddAttributes(IEnumerable<CustomAttributeData> attributes, ISet<Type> found)
    {
        foreach (CustomAttributeData attribute in attributes)
        {
            IlTypeReferences.Add(attribute.AttributeType, found);
            foreach (CustomAttributeTypedArgument argument in attribute.ConstructorArguments)
                if (argument.Value is Type named)
                    IlTypeReferences.Add(named, found);
        }
    }

    // A discarded typeof is dropped by the compiler, so the probe stores it.
    private static class BodyProbe
    {
        public static object? Seen { get; private set; }

        public static void Touch()
        {
            Seen = typeof(TileFormat);
            DocumentLimits.CheckDimensions(1, 1);
        }
    }
}
