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
        "System.Delegate.DynamicInvoke",
        "System.Type.InvokeMember",
    ];

    public static IReadOnlyList<GuardViolation> Scan(Assembly assembly, GuardRules rules)
    {
        var found = new HashSet<GuardViolation>();
        foreach (Type type in assembly.GetTypes())
        {
            Type outermost = Outermost(type);
            if (!InRoot(outermost.Namespace, rules.Root))
                continue;
            string owner = outermost.FullName!;
            ScanBodies(type, owner, rules, found);
            ScanSuppressions(type, owner, rules, found);
        }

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

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static bool InRoot(string? @namespace, string root) =>
        @namespace is not null
        && @namespace.StartsWith(root, StringComparison.Ordinal)
        && (@namespace.Length == root.Length || @namespace[root.Length] == '.');

    private static void ScanBodies(Type type, string owner, GuardRules rules, HashSet<GuardViolation> found)
    {
        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
        {
            foreach (MemberInfo member in IlTypeReferences.Members(method))
            {
                foreach (Type emit in EmitTypes(member is Type named ? named : member.DeclaringType))
                    found.Add(new GuardViolation("G1", owner, method.Name, "body", emit.FullName!));
                if (member is MethodBase called && ForbiddenCall(called, owner, rules) is var (rule, target))
                    found.Add(new GuardViolation(rule, owner, method.Name, "body", target));
            }
        }
    }

    private static IEnumerable<Type> EmitTypes(Type? type)
    {
        var named = new HashSet<Type>();
        IlTypeReferences.Add(type, named);
        return named.Where(candidate => candidate.Namespace == EmitNamespace);
    }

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

    private static void ScanSuppressions(Type type, string owner, GuardRules rules, HashSet<GuardViolation> found)
    {
        AddSuppressions(type.GetCustomAttributesData(), owner, string.Empty, rules, found);
        foreach (MemberInfo member in type.GetMembers(Declared))
        {
            if (member is MethodBase or FieldInfo or PropertyInfo or EventInfo)
                AddSuppressions(member.GetCustomAttributesData(), owner, member.Name, rules, found);
        }
    }

    private static void AddSuppressions(
        IEnumerable<CustomAttributeData> attributes,
        string owner,
        string member,
        GuardRules rules,
        HashSet<GuardViolation> found
    )
    {
        string key = member.Length == 0 ? owner : $"{owner}.{member}";
        foreach (CustomAttributeData attribute in attributes)
        {
            if (attribute.AttributeType.FullName != SuppressAttribute || rules.SuppressAllowed.ContainsKey(key))
                continue;
            string id = attribute.ConstructorArguments is [_, { Value: string checkId }, ..] ? checkId : string.Empty;
            found.Add(new GuardViolation("G4", owner, member, "attribute", id));
        }
    }
}
