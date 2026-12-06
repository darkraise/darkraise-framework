using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Darkraise.Tests.Data.Porting;

// The sample's uses of the data module, read from its metadata (spec §3.4): member references, overrides and data
// annotations, each named as the guide's Darkraise cells name members.
internal static class SampleUsage
{
    private const string Annotations = "System.ComponentModel.DataAnnotations";

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly string[] AccessorPrefixes = ["get_", "set_", "add_", "remove_"];

    public static IReadOnlyList<string> Read(string assemblyPath, Assembly darkraise)
    {
        using FileStream file = File.OpenRead(assemblyPath);
        using PEReader pe = new(file);
        MetadataReader metadata = pe.GetMetadataReader();
        string darkraiseName = darkraise.GetName().Name!;
        SortedSet<string> uses = new(StringComparer.Ordinal);

        // Explicit implementations (MethodImplementation rows) point at member references, so this loop reads them too.
        foreach (MemberReferenceHandle handle in metadata.MemberReferences)
        {
            MemberReference reference = metadata.GetMemberReference(handle);
            Type? type = DarkraiseType(metadata, reference.Parent, darkraise, darkraiseName);
            if (type is not null)
                AddMember(uses, type, metadata.GetString(reference.Name));
        }

        foreach (TypeDefinitionHandle typeHandle in metadata.TypeDefinitions)
        {
            TypeDefinition definition = metadata.GetTypeDefinition(typeHandle);
            foreach (MethodDefinitionHandle methodHandle in definition.GetMethods())
            {
                MethodDefinition method = metadata.GetMethodDefinition(methodHandle);
                bool overrides =
                    method.Attributes.HasFlag(MethodAttributes.Virtual) && !method.Attributes.HasFlag(MethodAttributes.NewSlot);
                if (!overrides)
                    continue;
                Type? baseType = BaseDarkraiseType(metadata, definition, darkraise, darkraiseName);
                if (baseType is not null)
                    AddMember(uses, baseType, metadata.GetString(method.Name));
            }
        }

        foreach (CustomAttributeHandle handle in metadata.CustomAttributes)
        {
            CustomAttribute attribute = metadata.GetCustomAttribute(handle);
            if (
                attribute.Parent.Kind
                    is not (
                        HandleKind.TypeDefinition
                        or HandleKind.MethodDefinition
                        or HandleKind.PropertyDefinition
                        or HandleKind.FieldDefinition
                        or HandleKind.Parameter
                    )
                || attribute.Constructor.Kind != HandleKind.MemberReference
            )
                continue;
            EntityHandle parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference)
                continue;
            TypeReference attributeType = metadata.GetTypeReference((TypeReferenceHandle)parent);
            string ns = metadata.GetString(attributeType.Namespace);
            if (ns is Annotations or Annotations + ".Schema")
                uses.Add(ns + "." + metadata.GetString(attributeType.Name));
        }
        return [.. uses];
    }

    public static IReadOnlyList<string> Unoffered(IReadOnlyList<string> uses, PortingGuide guide)
    {
        IReadOnlySet<string> offered = PortingRules.Offered(guide);
        IReadOnlyDictionary<string, string> attributes = PortingRules.AttributeStatuses(guide);
        return
        [
            .. uses.Where(use =>
                use.StartsWith(Annotations + ".", StringComparison.Ordinal)
                    ? !attributes.TryGetValue(use, out string? status) || status is not ("supported" or "different")
                    : !offered.Contains(use)
            ),
        ];
    }

    // An accessor counts as its property or event, and a member is named on the Darkraise type that declares it.
    private static void AddMember(SortedSet<string> uses, Type type, string name)
    {
        string member = name;
        if (name != ".ctor" && name != ".cctor")
        {
            string? prefix = AccessorPrefixes.FirstOrDefault(p => name.StartsWith(p, StringComparison.Ordinal));
            if (prefix is not null && Declaring(type, name[prefix.Length..], accessor: true) is not null)
                member = name[prefix.Length..];
        }
        Type? declaring = Declaring(type, member, accessor: member != name);
        if (declaring is not null && InDataNamespace(declaring))
            uses.Add(DarkraiseMembers.NameOf(declaring) + "." + member);
    }

    private static Type? Declaring(Type type, string member, bool accessor)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            Type definition = current.IsGenericType ? current.GetGenericTypeDefinition() : current;
            bool declares = accessor
                ? definition.GetProperties(Declared).Any(p => p.Name == member)
                    || definition.GetEvents(Declared).Any(e => e.Name == member)
                : definition.GetMember(member, Declared).Length > 0;
            if (declares)
                return definition;
        }
        return null;
    }

    private static bool InDataNamespace(Type type) =>
        type.Namespace is { } ns && (ns == "Darkraise.Data" || ns.StartsWith("Darkraise.Data.", StringComparison.Ordinal));

    // The first base type outside the sample: a Darkraise type, or null when the chain leaves the sample elsewhere.
    private static Type? BaseDarkraiseType(MetadataReader metadata, TypeDefinition definition, Assembly darkraise, string name)
    {
        EntityHandle baseHandle = definition.BaseType;
        while (baseHandle.Kind == HandleKind.TypeDefinition)
            baseHandle = metadata.GetTypeDefinition((TypeDefinitionHandle)baseHandle).BaseType;
        return baseHandle.IsNil ? null : DarkraiseType(metadata, baseHandle, darkraise, name);
    }

    // A type reference into Darkraise, or a generic instantiation of one decoded to its definition (DbSet<Book> is
    // DbSet<TEntity>); null for anything else.
    private static Type? DarkraiseType(MetadataReader metadata, EntityHandle handle, Assembly darkraise, string name)
    {
        if (handle.Kind == HandleKind.TypeSpecification)
        {
            BlobReader signature = metadata.GetBlobReader(
                metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature
            );
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                return null;
            signature.ReadSignatureTypeCode();
            handle = signature.ReadTypeHandle();
        }
        if (handle.Kind != HandleKind.TypeReference)
            return null;
        string? fullName = FullName(metadata, (TypeReferenceHandle)handle, name);
        if (fullName is null)
            return null;
        return darkraise.GetType(fullName, throwOnError: false)
            ?? throw new InvalidOperationException($"the sample references {fullName}, which {name} does not declare");
    }

    // The metadata name of a type reference whose outermost scope is the named assembly ("Outer+Inner" when nested).
    private static string? FullName(MetadataReader metadata, TypeReferenceHandle handle, string assembly)
    {
        TypeReference reference = metadata.GetTypeReference(handle);
        string name = metadata.GetString(reference.Name);
        EntityHandle scope = reference.ResolutionScope;
        if (scope.Kind == HandleKind.TypeReference)
        {
            string? outer = FullName(metadata, (TypeReferenceHandle)scope, assembly);
            return outer is null ? null : outer + "+" + name;
        }
        if (scope.Kind != HandleKind.AssemblyReference)
            return null;
        if (metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) != assembly)
            return null;
        string ns = metadata.GetString(reference.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
}
