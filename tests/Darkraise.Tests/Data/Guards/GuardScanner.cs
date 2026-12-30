using System.Reflection;
using Darkraise.Imaging.Tests.Architecture;

namespace Darkraise.Tests.Data.Guards;

// Reads an assembly through reflection and reports where the types under a root namespace break the data module's
// guard rules. Code the compiler moves into a nested type is charged to the outermost type that wrote it.
internal static class GuardScanner
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string EmitNamespace = "System.Reflection.Emit";
    private const string SuppressAttribute = "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute";
    private const string ExperimentalAttribute = "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";

    private static readonly HashSet<string> CompileMembers =
    [
        "System.Linq.Expressions.LambdaExpression.Compile",
        "System.Linq.Expressions.Expression`1.Compile",
    ];

    private static readonly HashSet<string> InvokeMembers =
    [
        "System.Reflection.PropertyInfo.GetValue",
        "System.Reflection.PropertyInfo.SetValue",
        "System.Reflection.FieldInfo.SetValue",
        "System.Reflection.MethodBase.Invoke",
        "System.Reflection.ConstructorInfo.Invoke",
        "System.Reflection.MethodInvoker.Invoke",
        "System.Reflection.ConstructorInvoker.Invoke",
        "System.Delegate.DynamicInvoke",
        "System.Type.InvokeMember",
    ];

    // G3's members, for the test that pins the list.
    internal static IReadOnlySet<string> InvokeMemberNames => InvokeMembers;

    public static IReadOnlyList<GuardViolation> Scan(Assembly assembly, GuardRules rules)
    {
        var found = new HashSet<GuardViolation>();
        foreach ((Type type, Type outermost) in Selected(assembly, rules))
            new TypeScan(type, outermost.FullName!, rules, found).Run();
        GlobalSuppressions(assembly, rules, found);
        GlobalMarks(assembly, rules, found);

        return
        [
            .. found
                .OrderBy(violation => violation.Rule, StringComparer.Ordinal)
                .ThenBy(violation => violation.Type, StringComparer.Ordinal)
                .ThenBy(violation => violation.Member, StringComparer.Ordinal)
                .ThenBy(violation => violation.Position, StringComparer.Ordinal)
                .ThenBy(violation => violation.Target, StringComparer.Ordinal),
        ];
    }

    // The outermost types a scan reads: a module's test compares them with the types it expects under its root.
    public static IReadOnlyList<string> Scanned(Assembly assembly, GuardRules rules) =>
        [
            .. Selected(assembly, rules)
                .Select(selected => selected.Outermost.FullName!)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

    private static IEnumerable<(Type Type, Type Outermost)> Selected(Assembly assembly, GuardRules rules) =>
        from type in assembly.GetTypes()
        let outermost = Outermost(type)
        where InRoot(outermost.Namespace, rules.Root)
        select (type, outermost);

    // A module reports the scanner's rules under its own names.
    private static string Name(GuardRules rules, string rule) => rules.RuleNames.GetValueOrDefault(rule, rule);

    // Rule G7: an assembly the shared framework directory does not hold is a dependency the core must not have.
    public static IReadOnlyList<GuardViolation> AssemblyReferences(IEnumerable<string> referencedAssemblyNames)
    {
        string framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return
        [
            .. referencedAssemblyNames
                .Where(name => !File.Exists(Path.Combine(framework, name + ".dll")))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(name => new GuardViolation("G7", string.Empty, string.Empty, string.Empty, name)),
        ];
    }

    // An assembly- or module-level suppression silences a warning without sitting on the member it names: it counts
    // when it names nothing (the whole module) or something under the root, and its allow-list key is its Target.
    private static void GlobalSuppressions(Assembly assembly, GuardRules rules, HashSet<GuardViolation> found)
    {
        IEnumerable<CustomAttributeData> attributes =
        [
            .. assembly.GetCustomAttributesData(),
            .. assembly.ManifestModule.GetCustomAttributesData(),
        ];
        foreach (CustomAttributeData attribute in attributes)
        {
            if (attribute.AttributeType.FullName != SuppressAttribute)
                continue;
            string target =
                attribute.NamedArguments.FirstOrDefault(argument => argument.MemberName == "Target").TypedValue.Value as string
                ?? string.Empty;
            // A documentation id starts with its kind and a colon, "M:Namespace.Type.Member", and Roslyn's global
            // suppression files write a '~' before it.
            string id = target.TrimStart('~');
            string named = id.Length > 1 && id[1] == ':' ? id[2..] : id;
            if ((named.Length == 0 || InRoot(named, rules.Root)) && !rules.SuppressAllowed.ContainsKey(target))
                found.Add(new GuardViolation(Name(rules, "G4"), string.Empty, string.Empty, "attribute", CheckId(attribute)));
        }
    }

    // Rule G6 where nothing may be marked: a mark on the assembly or its module marks each type in it.
    private static void GlobalMarks(Assembly assembly, GuardRules rules, HashSet<GuardViolation> found)
    {
        if (rules.ExperimentalId.Length > 0)
            return;
        foreach (
            CustomAttributeData attribute in (IEnumerable<CustomAttributeData>)
                [.. assembly.GetCustomAttributesData(), .. assembly.ManifestModule.GetCustomAttributesData()]
        )
        {
            if (attribute.AttributeType.FullName == ExperimentalAttribute)
                found.Add(new GuardViolation(Name(rules, "G6"), string.Empty, string.Empty, "attribute", MarkId(attribute)));
        }
    }

    private static string MarkId(CustomAttributeData? marking) =>
        marking?.ConstructorArguments is [{ Value: string declared }, ..] ? declared : string.Empty;

    private static string CheckId(CustomAttributeData suppression) =>
        suppression.ConstructorArguments is [_, { Value: string checkId }, ..] ? checkId : string.Empty;

    internal static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static bool InRoot(string? @namespace, string root) =>
        @namespace is not null
        && @namespace.StartsWith(root, StringComparison.Ordinal)
        && (@namespace.Length == root.Length || @namespace[root.Length] == '.');

    private static (string Rule, string Target)? ForbiddenCall(MethodBase called, string owner, GuardRules rules)
    {
        if (called.DeclaringType is not { } declaring)
            return null;
        if (declaring.IsGenericType)
            declaring = declaring.GetGenericTypeDefinition();
        string target = $"{declaring.FullName}.{called.Name}";
        if (IsRuntimeGeneration(called, target))
            return ("G1", target);
        if (CompileMembers.Contains(target) && !rules.CompileAllowed.ContainsKey(owner))
            return ("G2", target);
        if (InvokeMembers.Contains(target) && !rules.InvokeAllowed.ContainsKey(owner))
            return ("G3", target);
        return null;
    }

    private static bool IsRuntimeGeneration(MethodBase called, string target) =>
        target switch
        {
            "System.Type.MakeGenericType" or "System.Reflection.MethodInfo.MakeGenericMethod" => true,
            "System.Activator.CreateInstance" => !called.IsGenericMethod && FirstParameterIs(called, typeof(Type)),
            "System.Type.GetType" => called.IsStatic && FirstParameterIs(called, typeof(string)),
            _ => false,
        };

    private static bool FirstParameterIs(MethodBase method, Type type) =>
        method.GetParameters() is [var first, ..] && first.ParameterType == type;

    // Rule G9: a framework type the rules name, a type derived from one, or a type in a namespace they name.
    private static bool IsForbiddenFramework(Type target, GuardRules rules)
    {
        if (rules.ForbiddenFrameworkNamespaces.Any(forbidden => InRoot(target.Namespace, forbidden)))
            return true;
        if (rules.ForbiddenFrameworkTypes.Count == 0)
            return false;
        for (Type? candidate = target; candidate is not null; candidate = candidate.BaseType)
        {
            if (candidate.FullName is { } name && rules.ForbiddenFrameworkTypes.Contains(name))
                return true;
        }
        return false;
    }

    // Every position of one type in which it can name another type, each reported with the member that holds it.
    private sealed class TypeScan(Type type, string owner, GuardRules rules, HashSet<GuardViolation> found)
    {
        public void Run()
        {
            Marking();
            Reference(type.BaseType, string.Empty, "base");
            foreach (Type contract in type.GetInterfaces())
                Reference(contract, string.Empty, "interface");
            Constraints(type.IsGenericTypeDefinition, type.GetGenericArguments(), string.Empty);
            Attributes(type.GetCustomAttributesData(), string.Empty, suppressible: true);

            foreach (FieldInfo field in type.GetFields(Declared))
            {
                Reference(field.FieldType, field.Name, "field");
                Attributes(field.GetCustomAttributesData(), field.Name, suppressible: true);
            }
            foreach (PropertyInfo property in type.GetProperties(Declared))
            {
                Reference(property.PropertyType, property.Name, "property");
                Attributes(property.GetCustomAttributesData(), property.Name, suppressible: true);
            }
            foreach (EventInfo declared in type.GetEvents(Declared))
            {
                Reference(declared.EventHandlerType, declared.Name, "event");
                Attributes(declared.GetCustomAttributesData(), declared.Name, suppressible: true);
            }

            IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
            foreach (MethodBase method in methods)
            {
                Signature(method);
                Body(method);
            }
        }

        // Rule G6: a public top-level type ships only under the module's experimental diagnostic id, where it has one, and
        // never in a namespace the rules keep internal. Where it has none, Attributes reports each mark.
        private void Marking()
        {
            if (type.DeclaringType is not null || !type.IsPublic)
                return;
            CustomAttributeData? marking = type.GetCustomAttributesData()
                .FirstOrDefault(attribute => attribute.AttributeType.FullName == ExperimentalAttribute);
            string id = MarkId(marking);
            if (rules.ExperimentalId.Length > 0 && id != rules.ExperimentalId)
                found.Add(new GuardViolation(Name(rules, "G6"), type.FullName!, string.Empty, string.Empty, id));
            if (rules.NoPublicTypeNamespaces.Any(entry => InRoot(type.Namespace, rules.Root + "." + entry)))
                found.Add(new GuardViolation(Name(rules, "G6"), type.FullName!, string.Empty, "namespace", type.Namespace!));
        }

        private void Signature(MethodBase method)
        {
            if (method is MethodInfo info)
            {
                Reference(info.ReturnType, method.Name, "signature");
                Attributes(info.ReturnParameter.GetCustomAttributesData(), method.Name, suppressible: false);
            }
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                Reference(parameter.ParameterType, method.Name, "signature");
                Attributes(parameter.GetCustomAttributesData(), method.Name, suppressible: false);
            }
            Constraints(
                method.IsGenericMethodDefinition,
                method.IsGenericMethod ? method.GetGenericArguments() : [],
                method.Name
            );
            Attributes(method.GetCustomAttributesData(), method.Name, suppressible: true);
        }

        private void Body(MethodBase method)
        {
            if (method.GetMethodBody() is not { } body)
                return;
            foreach (LocalVariableInfo local in body.LocalVariables)
                Reference(local.LocalType, method.Name, "local");
            foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
            {
                if (clause.Flags == ExceptionHandlingClauseOptions.Clause)
                    Reference(clause.CatchType, method.Name, "catch");
            }

            foreach (MemberInfo member in IlTypeReferences.Members(method))
            {
                foreach (Type? named in Named(member))
                    Reference(named, method.Name, "body");
                if (member is MethodBase called && ForbiddenCall(called, owner, rules) is var (rule, target))
                    found.Add(new GuardViolation(Name(rules, rule), owner, method.Name, "body", target));
            }
        }

        // A member reference names the member's declaring type and the types of its signature.
        private static IEnumerable<Type?> Named(MemberInfo member)
        {
            switch (member)
            {
                case Type named:
                    return [named];
                case FieldInfo field:
                    return [field.DeclaringType, field.FieldType];
                case MethodBase method:
                    Type? returned = method is MethodInfo info ? info.ReturnType : null;
                    IEnumerable<Type> parameters = method.GetParameters().Select(parameter => parameter.ParameterType);
                    Type[] arguments = method.IsGenericMethod ? method.GetGenericArguments() : [];
                    return [method.DeclaringType, returned, .. parameters, .. arguments];
                default:
                    return [];
            }
        }

        private void Constraints(bool isDefinition, Type[] parameters, string member)
        {
            if (!isDefinition)
                return;
            foreach (Type parameter in parameters)
            {
                foreach (Type constraint in parameter.GetGenericParameterConstraints())
                    Reference(constraint, member, "constraint");
                Attributes(parameter.GetCustomAttributesData(), member, suppressible: false);
            }
        }

        private void Attributes(IEnumerable<CustomAttributeData> attributes, string member, bool suppressible)
        {
            foreach (CustomAttributeData attribute in attributes)
            {
                Reference(attribute.AttributeType, member, "attribute");
                foreach (CustomAttributeTypedArgument argument in attribute.ConstructorArguments)
                    Argument(argument, member);
                foreach (CustomAttributeNamedArgument argument in attribute.NamedArguments)
                    Argument(argument.TypedValue, member);
                if (suppressible && attribute.AttributeType.FullName == SuppressAttribute)
                    Suppression(attribute, member);
                if (rules.ExperimentalId.Length == 0 && attribute.AttributeType.FullName == ExperimentalAttribute)
                    found.Add(new GuardViolation(Name(rules, "G6"), owner, member, "attribute", MarkId(attribute)));
            }
        }

        private void Argument(CustomAttributeTypedArgument argument, string member)
        {
            switch (argument.Value)
            {
                case Type named:
                    Reference(named, member, "attribute");
                    break;
                case string name when !rules.Layers.AllowsName(rules, type, name):
                    found.Add(new GuardViolation(Name(rules, "G5"), owner, member, "attribute", name));
                    break;
                case IEnumerable<CustomAttributeTypedArgument> elements:
                    foreach (CustomAttributeTypedArgument element in elements)
                        Argument(element, member);
                    break;
            }
        }

        private void Suppression(CustomAttributeData attribute, string member)
        {
            if (rules.SuppressAllowed.ContainsKey(member.Length == 0 ? owner : $"{owner}.{member}"))
                return;
            found.Add(new GuardViolation(Name(rules, "G4"), owner, member, "attribute", CheckId(attribute)));
        }

        // The element-type and generic-argument unwrap is IlTypeReferences.Add's: a generic argument, array element or
        // pointer target is reported at the position of the type that contains it.
        private void Reference(Type? referenced, string member, string position)
        {
            var named = new HashSet<Type>();
            IlTypeReferences.Add(referenced, named);
            foreach (Type target in named)
            {
                // A function pointer has no name of its own: it names its return and parameter types.
                if (target.IsFunctionPointer)
                {
                    Reference(target.GetFunctionPointerReturnType(), member, position);
                    foreach (Type parameter in target.GetFunctionPointerParameterTypes())
                        Reference(parameter, member, position);
                    continue;
                }

                string name = target.FullName ?? target.Name;
                if (target.Namespace == EmitNamespace)
                    found.Add(new GuardViolation(Name(rules, "G1"), owner, member, position, name));
                if (!rules.Layers.Allows(rules, type, target))
                    found.Add(new GuardViolation(Name(rules, "G5"), owner, member, position, name));
                if (IsForbiddenFramework(target, rules) && !rules.FrameworkAllowed.ContainsKey($"{owner} -> {name}"))
                    found.Add(new GuardViolation(Name(rules, "G9"), owner, member, position, name));
            }
        }
    }
}
