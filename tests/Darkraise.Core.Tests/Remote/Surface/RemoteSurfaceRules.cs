// DRREMOTE001: the rules are about the module's public types and name some of them.
#pragma warning disable DRREMOTE001

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Surface;

// What metadata shows of the rules for the module's public face:
// S1  a class is sealed, static or abstract, but for the module's six open exceptions;
// S2  a method ends in Async exactly when it returns a task, and its last parameter is a cancellationToken with a default;
// S3  a password, passphrase or private key is no text and no bytes;
// S4  collections and bytes are read-only ones: no array, List, IEnumerable or object;
// S5  an exception is a RemoteException, and one outside the module's root is sealed and has a property that says what happened;
// S6  options have get and set, and nothing else changes after construction;
// S7  the zero of a decision, an answer, a status, a state or an outcome is the harmless one;
// S8  no field and no nested type, and an event is an EventHandler of sealed arguments on an object with a life of its own;
// S9  a type is IDisposable or IAsyncDisposable, never both;
// S10 a question is a Func<TRequest, CancellationToken, ValueTask<T>> with a request of the module's own, a notice an Action<T>, progress an IProgress<T>;
// S11 a name starts as its namespace says, and a route ends in Route.
// A fault is "S6 Ssh.SshConnectionInfo.HostKey: <why>", the type without the root namespace. A second test project links this
// file, so it names nothing of this one and no test framework. A trimmed program has not every member: its callers ask nothing there.
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = Untrimmed)]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = Untrimmed)]
internal static class RemoteSurfaceRules
{
    private const string Untrimmed = "Read where no member is trimmed.";

    private const string ModuleRoot = "Darkraise.Remote";

    // The test support, which the quick build compiles into one assembly with the module.
    private const string SupportRoot = "Darkraise.Remote.Testing";

    // On what an init accessor returns. By its name, because a test project may see a second type of it, a source generator's.
    private const string InitMark = "System.Runtime.CompilerServices.IsExternalInit";

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Type[] OpenExceptions =
    [
        typeof(RemoteException),
        typeof(RemoteConnectionException),
        typeof(RemoteProtocolException),
        typeof(RemoteHostKeyException),
        typeof(RemoteAuthenticationException),
        typeof(RemoteTimeoutException),
    ];

    private static readonly string[] SecretNames = ["password", "passphrase", "secret", "privateKey"];

    private static readonly string[] StateNames = ["Decision", "Answer", "Status", "State", "Outcome"];

    private static readonly Dictionary<string, string[]> Prefixes = new()
    {
        ["Ssh"] = ["Ssh", "HostKey", "HostCertificate", "KnownHosts"],
        ["Sftp"] = ["Sftp", "Remote"],
        ["Telnet"] = ["Telnet", "Tcp"],
    };

    // The exported types of the namespace root and of those below it.
    public static IReadOnlyList<Type> Types(Assembly assembly, string root) =>
        [
            .. assembly
                .GetExportedTypes()
                .Where(type => IsIn(type, root) && !IsIn(type, SupportRoot))
                .OrderBy(type => type.FullName, StringComparer.Ordinal),
        ];

    // What those types and their public and protected members do against the rules, sorted.
    public static IReadOnlyList<string> Faults(Assembly assembly, string root) =>
        [
            .. Types(assembly, root)
                .SelectMany(type =>
                    Of(type, root).Select(fault => $"{fault.Rule} {NameOf(type, root)}{fault.Member}: {fault.Why}")
                )
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

    private static bool IsIn(Type type, string root) =>
        type.Namespace == root || type.Namespace?.StartsWith(root + ".", StringComparison.Ordinal) == true;

    private static string NameOf(Type type, string root) => type.FullName![(root.Length + 1)..].Replace('+', '.');

    private static IEnumerable<Fault> Of(Type type, string root) =>
        type.IsSubclassOf(typeof(Delegate))
            ? [new Fault("S10", "", "a delegate type")]
            : OfType(type)
                .Concat(OfName(type, root))
                .Concat(OfFields(type))
                .Concat(OfEvents(type))
                .Concat(OfProperties(type))
                .Concat(OfMethods(type));

    private static IEnumerable<Fault> OfType(Type type)
    {
        if (type.IsNested)
            yield return new Fault("S8", "", "a nested type");
        if (type.IsClass && !type.IsSealed && !type.IsAbstract && !OpenExceptions.Contains(type))
            yield return new Fault("S1", "", "neither sealed nor static nor abstract");

        if (type.IsSubclassOf(typeof(Exception)))
        {
            if (!type.IsAssignableTo(typeof(RemoteException)))
                yield return new Fault("S5", "", "no RemoteException");
            if (type.Namespace != ModuleRoot)
            {
                if (!type.IsSealed)
                    yield return new Fault("S5", "", "an exception that is not sealed");
                if (type.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public).Length == 0)
                    yield return new Fault("S5", "", "says what happened in its text alone");
            }
        }

        if (type.IsEnum && StateNames.Any(name => type.Name.EndsWith(name, StringComparison.Ordinal)))
        {
            string? zero = Enum.GetName(type, 0);
            if (zero is not ("Reject" or "Unknown" or "Stopped" or "NotTried"))
                yield return new Fault("S7", "", $"its zero is {zero ?? "missing"}, not Reject, Unknown, Stopped or NotTried");
        }

        // Stream has both itself.
        if (
            type.IsAssignableTo(typeof(IDisposable))
            && type.IsAssignableTo(typeof(IAsyncDisposable))
            && !type.IsSubclassOf(typeof(Stream))
        )
        {
            yield return new Fault("S9", "", "both IDisposable and IAsyncDisposable");
        }
    }

    private static IEnumerable<Fault> OfName(Type type, string root)
    {
        // A namespace that is not listed has no rule.
        string area = type.Namespace!.Length == root.Length ? "" : type.Namespace[(root.Length + 1)..].Split('.')[0];
        string name = type.IsInterface && type.Name.StartsWith('I') ? type.Name[1..] : type.Name;
        if (
            Prefixes.TryGetValue(area, out string[]? prefixes)
            && !prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))
        )
        {
            yield return new Fault("S11", "", $"starts with none of {string.Join(", ", prefixes)}");
        }

        if (type.IsSubclassOf(typeof(ConnectionRoute)) && !type.Name.EndsWith("Route", StringComparison.Ordinal))
            yield return new Fault("S11", "", "a route that does not end in Route");
    }

    private static IEnumerable<Fault> OfFields(Type type) =>
        type.IsEnum
            ? []
            : type.GetFields(Declared)
                .Where(field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                .Select(field => new Fault("S8", "." + field.Name, "a field"));

    private static IEnumerable<Fault> OfEvents(Type type)
    {
        bool hasALife = type.IsAssignableTo(typeof(IDisposable)) || type.IsAssignableTo(typeof(IAsyncDisposable));
        foreach (EventInfo notice in type.GetEvents(Declared).Where(candidate => IsVisible(candidate.AddMethod)))
        {
            Type handler = notice.EventHandlerType!;
            Type? arguments = Is(handler, typeof(EventHandler<>)) ? handler.GetGenericArguments()[0] : null;
            if (arguments is not { IsSealed: true } || !arguments.Name.EndsWith("EventArgs", StringComparison.Ordinal))
                yield return new Fault("S8", "." + notice.Name, "an event that is no EventHandler of sealed EventArgs");
            if (!hasALife)
                yield return new Fault("S8", "." + notice.Name, "an event on an object without a life of its own");
        }
    }

    private static IEnumerable<Fault> OfProperties(Type type)
    {
        bool isOptions = type.Name.EndsWith("Options", StringComparison.Ordinal);
        foreach (PropertyInfo property in type.GetProperties(Declared))
        {
            MethodInfo? getter = IsVisible(property.GetMethod) ? property.GetMethod : null;
            MethodInfo? setter = IsVisible(property.SetMethod) ? property.SetMethod : null;
            if ((getter ?? setter) is not MethodInfo accessor)
                continue;

            string member = "." + property.Name;
            bool isGiven = IsGiven(accessor, type);
            foreach (Fault fault in OfShape(member, property.PropertyType, property.Name, isGiven, isParameter: false))
                yield return fault;
            foreach (Fault fault in OfParameters(member, property.GetIndexParameters(), isGiven))
                yield return fault;
            if (isGiven)
                continue;

            bool isSettable =
                setter is not null
                && !setter.ReturnParameter.GetRequiredCustomModifiers().Any(modifier => modifier.FullName == InitMark);
            if (!isOptions || accessor.IsStatic)
            {
                if (isSettable)
                    yield return new Fault("S6", member, "can be set after construction");
            }
            else if (!isSettable || getter is not { IsPublic: true } || setter is not { IsPublic: true })
            {
                yield return new Fault("S6", member, "a property of options without get and set");
            }
        }
    }

    private static IEnumerable<Fault> OfMethods(Type type)
    {
        foreach (ConstructorInfo constructor in type.GetConstructors(Declared).Where(IsVisible))
        {
            foreach (Fault fault in OfParameters("", constructor.GetParameters(), isGiven: false))
                yield return fault;
        }

        // The accessors of properties and events have special names too, and are looked at with those.
        foreach (
            MethodInfo method in type.GetMethods(Declared)
                .Where(candidate =>
                    IsVisible(candidate)
                    && (!candidate.IsSpecialName || candidate.Name.StartsWith("op_", StringComparison.Ordinal))
                )
        )
        {
            string member = "." + method.Name;
            bool isGiven = IsGiven(method, type);
            foreach (Fault fault in OfParameters(member, method.GetParameters(), isGiven))
                yield return fault;
            foreach (Fault fault in OfShape(member, method.ReturnType, "", isGiven, isParameter: false))
                yield return fault;
            if (isGiven)
                continue;

            bool isTask =
                method.ReturnType == typeof(Task)
                || method.ReturnType == typeof(ValueTask)
                || Is(method.ReturnType, typeof(Task<>), typeof(ValueTask<>), typeof(IAsyncEnumerable<>));
            if (isTask != method.Name.EndsWith("Async", StringComparison.Ordinal))
                yield return new Fault("S2", member, isTask ? "a task without Async in the name" : "Async without a task");
            if (!isTask)
                continue;

            if (
                method.GetParameters() is not [.., { Name: "cancellationToken" } token]
                || token.ParameterType != typeof(CancellationToken)
            )
            {
                yield return new Fault("S2", member, "no CancellationToken cancellationToken at the end");
            }
            else if (!token.IsOptional && !IsCalledByTheModule(method, type))
            {
                yield return new Fault("S2", member, "a cancellationToken without its default");
            }
        }
    }

    private static IEnumerable<Fault> OfParameters(string member, ParameterInfo[] parameters, bool isGiven) =>
        parameters.SelectMany(parameter =>
            OfShape($"{member}({parameter.Name})", parameter.ParameterType, parameter.Name ?? "", isGiven, isParameter: true)
        );

    // The rules about the type of a property, a parameter or a result, which has no name.
    private static IEnumerable<Fault> OfShape(string member, Type type, string name, bool isGiven, bool isParameter)
    {
        if (SecretNames.Any(secret => name.Contains(secret, StringComparison.OrdinalIgnoreCase)) && TextOf(type) is Type text)
        {
            yield return new Fault("S3", member, $"a secret as {text.Name}");
        }
        if (isGiven)
            yield break;

        foreach (Type part in PartsOf(type))
        {
            if (IsForbidden(part, isParameter))
                yield return new Fault("S4", member, $"has {part.Name}");
            if (IsForbiddenForBytes(part))
                yield return new Fault("S4", member, $"has bytes as {part.Name}");
            if (!part.IsAssignableTo(typeof(Delegate)))
                continue;
            if (name.EndsWith("progress", StringComparison.OrdinalIgnoreCase))
                yield return new Fault("S10", member, $"progress as {part.Name}");
            else if (!IsNotice(part) && !IsQuestion(part))
                yield return new Fault("S10", member, $"{part.Name} is neither a question nor a notice");
            else if (IsQuestion(part) && !HasRequest(part))
                yield return new Fault("S10", member, "a question without a request of the module's own");
        }
    }

    // The type that hands a secret over as text or as bytes, whether at once or as the answer of a callback; else null.
    private static Type? TextOf(Type type)
    {
        while (type.IsByRef || IsFunc(type) || Is(type, typeof(Nullable<>), typeof(Task<>), typeof(ValueTask<>)))
            type = type.IsByRef ? type.GetElementType()! : type.GetGenericArguments()[^1];

        Type? element = null;
        if (type.IsArray)
            element = type.GetElementType();
        else if (Is(type, typeof(Memory<>), typeof(ReadOnlyMemory<>), typeof(Span<>), typeof(ReadOnlySpan<>)))
            element = type.GetGenericArguments()[0];
        return type == typeof(string) || element == typeof(char) || element == typeof(byte) ? type : null;
    }

    private static bool IsForbidden(Type part, bool isParameter)
    {
        if (part.IsArray || part == typeof(object))
            return true;
        if (part == typeof(string) || IsOurs(part) || !part.IsAssignableTo(typeof(IEnumerable)))
            return false;
        return !Is(part, typeof(IReadOnlyList<>), typeof(IReadOnlyDictionary<,>))
            && !(isParameter && Is(part, typeof(IReadOnlyCollection<>)));
    }

    private static bool IsForbiddenForBytes(Type part) =>
        part is { HasElementType: false, IsGenericType: true }
        && part.GetGenericArguments() is [Type element]
        && element == typeof(byte)
        && !part.IsAssignableTo(typeof(Delegate))
        && !Is(part, typeof(ReadOnlyMemory<>), typeof(ReadOnlySpan<>), typeof(Memory<>), typeof(Nullable<>));

    private static bool IsNotice(Type part) => Is(part, typeof(Action<>));

    private static bool IsQuestion(Type part) =>
        IsFunc(part)
        && part.GetGenericArguments() is [.., Type token, Type answer]
        && token == typeof(CancellationToken)
        && Is(answer, typeof(ValueTask<>));

    // One request, which says who asks and can get more properties later; an argument more would break every callback.
    private static bool HasRequest(Type question) => question.GetGenericArguments() is [Type request, _, _] && IsOurs(request);

    private static bool IsFunc(Type type) =>
        type is { HasElementType: false, IsGenericType: true, Namespace: "System" }
        && type.Name.StartsWith("Func`", StringComparison.Ordinal);

    private static bool Is(Type type, params Type[] definitions) =>
        type is { HasElementType: false, IsGenericType: true } && definitions.Contains(type.GetGenericTypeDefinition());

    // The type and those it is made of. Of an out parameter that is the type behind the reference.
    private static IEnumerable<Type> PartsOf(Type type)
    {
        if (!type.IsByRef)
            yield return type;
        Type[] inner = type.HasElementType ? [type.GetElementType()!] : type.GetGenericArguments();
        foreach (Type part in inner.SelectMany(PartsOf))
            yield return part;
    }

    private static bool IsVisible(MethodBase? method) =>
        method is not null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

    // Whether the member did not choose its signature: it overrides or implements one from outside these assemblies, or the
    // compiler made it for a record.
    private static bool IsGiven(MethodInfo method, Type type) =>
        method.Name is "get_EqualityContract" or "PrintMembers" or "Deconstruct" or "<Clone>$"
        || !IsOurs(method.GetBaseDefinition().DeclaringType!)
        || type.GetInterfaces().Any(face => !IsOurs(face) && Implements(method, type, face));

    // A verifier's methods. Nobody else calls them, so nobody would leave their token out.
    private static bool IsCalledByTheModule(MethodInfo method, Type type) =>
        type == typeof(IHostKeyVerifier)
        || (type.IsAssignableTo(typeof(IHostKeyVerifier)) && Implements(method, type, typeof(IHostKeyVerifier)));

    private static bool Implements(MethodInfo method, Type type, Type face) =>
        !type.IsInterface
        && type.GetInterfaceMap(face).TargetMethods.Any(target => target?.HasSameMetadataDefinitionAs(method) == true);

    // In any case of the letters: the quick build has the module in darkraise-core-tests.
    private static bool IsOurs(Type type) =>
        type.Assembly.GetName().Name?.StartsWith("Darkraise", StringComparison.OrdinalIgnoreCase) == true;

    private readonly record struct Fault(string Rule, string Member, string Why);
}
