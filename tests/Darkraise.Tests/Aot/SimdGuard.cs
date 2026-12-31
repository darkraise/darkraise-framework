using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Tests.Architecture;

namespace Darkraise.Tests.Aot;

internal sealed record SimdUse(string Type, string Method, bool Above128, bool Has128, bool CallsX86, bool CallsArm)
{
    internal string Key => $"{Type}.{Method}";
}

internal static class SimdGuard
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string CheckPrefix = "simd ";
    private const string X86 = "System.Runtime.Intrinsics.X86";
    private const string Arm = "System.Runtime.Intrinsics.Arm";

    private static readonly string[] Forms = ["", "Scalar", "V128", "V256", "V512"];

    internal static IReadOnlyList<SimdUse> Inventory(IEnumerable<Type> types)
    {
        var merged = new Dictionary<string, SimdUse>(StringComparer.Ordinal);
        foreach (Type type in types)
        {
            foreach (MethodBase method in Methods(type))
            {
                if (Owner(method) is not (string owner, string name))
                    continue;
                var referenced = new HashSet<Type>();
                bool x86 = false,
                    arm = false;
                AddSignature(method, referenced);
                foreach (LocalVariableInfo local in method.GetMethodBody()?.LocalVariables ?? [])
                    IlTypeReferences.Add(local.LocalType, referenced);
                foreach (MemberInfo member in IlTypeReferences.Members(method))
                {
                    switch (member)
                    {
                        case Type t:
                            IlTypeReferences.Add(t, referenced);
                            break;
                        case FieldInfo field:
                            IlTypeReferences.Add(field.FieldType, referenced);
                            break;
                        case MethodBase callee:
                            AddSignature(callee, referenced);
                            x86 |= callee.DeclaringType?.Namespace == X86;
                            arm |= callee.DeclaringType?.Namespace == Arm;
                            break;
                    }
                }

                bool above = referenced.Any(IsAbove128);
                bool has128 = referenced.Contains(typeof(Vector128<>)) || referenced.Any(Narrow128Lanes.Contains);
                if (!above && !has128 && !x86 && !arm && !referenced.Contains(typeof(Vector64<>)))
                    continue;
                var use = new SimdUse(owner, name, above, has128, x86, arm);
                merged[use.Key] = merged.TryGetValue(use.Key, out SimdUse? earlier)
                    ? earlier with
                    {
                        Above128 = earlier.Above128 || above,
                        Has128 = earlier.Has128 || has128,
                        CallsX86 = earlier.CallsX86 || x86,
                        CallsArm = earlier.CallsArm || arm,
                    }
                    : use;
            }
        }
        return [.. merged.Values.OrderBy(u => u.Key, StringComparer.Ordinal)];
    }

    // Every SIMD check's <Type>.<Method>, with its Scalar, V128, V256 and V512 forms, and every helper listed under one.
    internal static IReadOnlySet<string> Checked(
        IEnumerable<string> checkNames,
        IReadOnlyDictionary<string, IReadOnlyList<string>> helpers
    )
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in checkNames.Where(n => n.StartsWith(CheckPrefix, StringComparison.Ordinal)))
            names.UnionWith(Roots(name));
        foreach (IReadOnlyList<string> list in helpers.Values)
            names.UnionWith(list);
        return names;
    }

    internal static IReadOnlyList<string> Problems(
        IReadOnlyList<SimdUse> uses,
        IReadOnlySet<string> @checked,
        IReadOnlyDictionary<string, string> allowlist
    )
    {
        SimdUse[] counted = [.. uses.Where(u => !allowlist.ContainsKey(u.Key))];
        var problems = new List<string>();
        foreach (IGrouping<string, SimdUse> type in counted.GroupBy(u => u.Type))
        {
            if (type.Any(u => u.Above128) && !type.Any(u => u.Has128))
                problems.Add($"{type.Key}: references a vector above 128 bits but no Vector128<T>");
        }
        Dictionary<string, SimdUse> byKey = uses.ToDictionary(u => u.Key, StringComparer.Ordinal);
        foreach (SimdUse use in counted)
        {
            if (use.CallsX86 && !use.CallsArm && !RunsNarrowOnArm(use, byKey))
                problems.Add($"{use.Key}: calls an x86 intrinsic and no Arm intrinsic");
            if (!@checked.Contains(use.Key))
                problems.Add($"{use.Key}: no SIMD check names this method");
        }
        return problems;
    }

    internal static IReadOnlyList<string> MissingNarrowTwins(
        IReadOnlyList<SimdUse> uses,
        IReadOnlyDictionary<string, string> allowlist
    )
    {
        Dictionary<string, SimdUse> byKey = uses.ToDictionary(u => u.Key, StringComparer.Ordinal);
        return
        [
            .. uses.Where(u => u.Above128 && !u.Has128 && !allowlist.ContainsKey(u.Key) && NarrowTwin(u, byKey) is null)
                .Select(u => $"{u.Key}: references a vector above 128 bits but has no Vector128<T> twin"),
        ];
    }

    // The V128 form beside a V256 or V512 one.
    private static SimdUse? NarrowTwin(SimdUse use, Dictionary<string, SimdUse> byKey) =>
        use.Method.EndsWith("V256", StringComparison.Ordinal) || use.Method.EndsWith("V512", StringComparison.Ordinal)
            ? byKey.GetValueOrDefault(use.Key[..^4] + "V128")
            : null;

    // Arm has no vector above 128 bits, so a wide form that calls x86 needs no Arm call where its V128 form runs on Arm.
    private static bool RunsNarrowOnArm(SimdUse use, Dictionary<string, SimdUse> byKey) =>
        use.Above128 && !use.Has128 && NarrowTwin(use, byKey) is { } twin && (twin.CallsArm || !twin.CallsX86);

    internal static IReadOnlyList<string> UnreachedHelpers(
        IReadOnlyDictionary<string, IReadOnlyList<string>> helpers,
        Func<string, IReadOnlySet<string>> callees
    )
    {
        var problems = new List<string>();
        foreach ((string check, IReadOnlyList<string> list) in helpers)
        {
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(Roots(check));
            while (pending.TryPop(out string? name))
            {
                foreach (string callee in callees(name))
                {
                    if (reached.Add(callee))
                        pending.Push(callee);
                }
            }
            string from = check[CheckPrefix.Length..];
            problems.AddRange(
                list.Where(h => !reached.Contains(h)).Select(h => $"{h}: listed under {check} but not reached from {from}")
            );
        }
        return problems;
    }

    // The <Type>.<Method> names each method calls inside the given types, compiler-generated members folded in.
    internal static Func<string, IReadOnlySet<string>> CallGraph(IEnumerable<Type> types)
    {
        Type[] scanned = [.. types];
        var assemblies = scanned.Select(t => t.Assembly).ToHashSet();
        var graph = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (Type type in scanned)
        {
            foreach (MethodBase method in Methods(type).Concat<MethodBase>(type.GetConstructors(Declared)))
            {
                if (Owner(method) is not (string owner, string name))
                    continue;
                string caller = $"{owner}.{name}";
                if (!graph.TryGetValue(caller, out HashSet<string>? calls))
                    graph[caller] = calls = new HashSet<string>(StringComparer.Ordinal);
                foreach (MethodBase callee in IlTypeReferences.Members(method).OfType<MethodBase>())
                {
                    if (callee.DeclaringType is not null && assemblies.Contains(callee.DeclaringType.Assembly))
                    {
                        if (Owner(callee) is (string calleeOwner, string calleeName))
                            calls.Add($"{calleeOwner}.{calleeName}");
                    }
                }
            }
        }
        return name => graph.TryGetValue(name, out HashSet<string>? calls) ? calls : new HashSet<string>();
    }

    // The outermost declared types whose methods read IsHardwareAccelerated of Vector128, Vector256 or Vector512.
    internal static IReadOnlyList<string> FlagReaders(IEnumerable<Type> types)
    {
        var readers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Type type in types)
        {
            foreach (MethodBase method in Methods(type).Concat<MethodBase>(type.GetConstructors(Declared)))
            {
                bool reads = IlTypeReferences
                    .Members(method)
                    .OfType<MethodInfo>()
                    .Any(m =>
                        m.Name == "get_IsHardwareAccelerated"
                        && (
                            m.DeclaringType == typeof(Vector128)
                            || m.DeclaringType == typeof(Vector256)
                            || m.DeclaringType == typeof(Vector512)
                        )
                    );
                if (reads)
                    readers.Add(Outermost(type).Name);
            }
        }
        return [.. readers];
    }

    private static IEnumerable<string> Roots(string check)
    {
        string root = check.StartsWith(CheckPrefix, StringComparison.Ordinal) ? check[CheckPrefix.Length..] : check;
        return Forms.Select(form => root + form);
    }

    private static MethodInfo[] Methods(Type type) => type.GetMethods(Declared);

    private static void AddSignature(MethodBase method, ISet<Type> referenced)
    {
        if (method is MethodInfo info)
            IlTypeReferences.Add(info.ReturnType, referenced);
        foreach (ParameterInfo parameter in method.GetParameters())
            IlTypeReferences.Add(parameter.ParameterType, referenced);
        if (method.IsGenericMethod)
        {
            foreach (Type argument in method.GetGenericArguments())
                IlTypeReferences.Add(argument, referenced);
        }
    }

    // Lanes that wrap one vector: a generic kernel instantiated with one names only the lane, so the method that picks
    // the lane is the kernel the guard sees, at the lane's width.
    private static readonly Type[] Narrow128Lanes =
    [
        typeof(Darkraise.Imaging.Codecs.JpegXl.Simd.JxlLane128),
        typeof(Darkraise.Imaging.Codecs.Avif.Av1.Simd.Vector128Lane),
    ];

    private static readonly Type[] Wide256Lanes =
    [
        typeof(Darkraise.Imaging.Codecs.JpegXl.Simd.JxlLane256),
        typeof(Darkraise.Imaging.Codecs.Avif.Av1.Simd.Vector256Lane),
    ];

    private static bool IsAbove128(Type type) =>
        type == typeof(Vector256<>)
        || type == typeof(Vector512<>)
        || type == typeof(System.Numerics.Vector<>)
        || Wide256Lanes.Contains(type);

    // The declared method a method belongs to: lambdas, local functions and state machines are named after it.
    // A compiler-generated member named after no method (a closure's constructor) belongs to none.
    private static (string Owner, string Name)? Owner(MethodBase method)
    {
        Type declaring = method.DeclaringType!;
        string? name = GeneratedFrom(method.Name);
        if (name is null && IsGenerated(declaring))
        {
            for (Type? t = declaring; t is not null && IsGenerated(t) && name is null; t = t.DeclaringType)
                name = GeneratedFrom(t.Name);
            if (name is null)
                return null;
        }
        return (Outermost(declaring).Name, name ?? method.Name);
    }

    private static string? GeneratedFrom(string name)
    {
        if (!name.StartsWith('<'))
            return null;
        int end = name.IndexOf('>', StringComparison.Ordinal);
        return end > 1 ? name[1..end] : null;
    }

    private static bool IsGenerated(Type type) => type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is not null)
            type = type.DeclaringType;
        return type;
    }
}
