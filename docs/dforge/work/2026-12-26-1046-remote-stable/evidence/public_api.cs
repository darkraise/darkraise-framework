#:property PublishAot=false
#:property Nullable=enable
#:property ImplicitUsings=enable

// The working paper of rule 15: what the public names of the Remote module are, one sorted line for each public type and member.
//
//   tools/dq/dq dotnet run docs/dforge/work/2026-12-26-1046-remote-stable/evidence/public_api.cs              writes public-api.txt
//   tools/dq/dq dotnet run docs/dforge/work/2026-12-26-1046-remote-stable/evidence/public_api.cs -- windows   writes public-api-windows.txt
//
// It reads what tools/remote-check.sh built last. A line begins with the full name of its type and a space; `T:` is the type itself.
// Where <paper>-before.txt is not there it is written too, once. What the compiler makes for a record is not listed: the type's line
// says `record`. Exit 0, or an exception.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

const BindingFlags Declared =
    BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

bool isWindows = args is ["windows"];
if (args.Length > 0 && !isWindows)
    throw new ArgumentException("nothing, or windows");
string root = isWindows ? "Darkraise.Win32UI.Remote" : "Darkraise.Remote";
string paper = isWindows ? "public-api-windows" : "public-api";
string here = Path.GetDirectoryName(ScriptPath())!;
string tests = Path.GetFullPath(Path.Combine(here, "../../../../../tests"));
string built = isWindows
    ? "Darkraise.Win32UI.Remote.Dev/bin/Release/net10.0-windows/Darkraise.Win32UI.Remote.Dev.dll"
    : "Darkraise.Remote.Dev/bin/Release/net10.0/darkraise-core-tests.dll";
Assembly assembly = Assembly.LoadFrom(Path.Combine(tests, built));
NullabilityInfoContext nullability = new();

bool IsIn(Type type, string space) =>
    type.Namespace == space || type.Namespace?.StartsWith(space + ".", StringComparison.Ordinal) == true;

string[] lines =
[
    .. assembly
        .GetExportedTypes()
        .Where(type => IsIn(type, root) && !IsIn(type, "Darkraise.Remote.Testing"))
        .SelectMany(type => LinesOf(type).Select(line => $"{type.FullName} {line}"))
        .Order(StringComparer.Ordinal),
];
if (lines.Length < 20)
    throw new InvalidOperationException($"only {lines.Length} lines: {built} is not what it should be");
if (lines.Distinct().Count() != lines.Length)
    throw new InvalidOperationException("two lines are the same: a line leaves out what tells them apart");
string text = string.Join('\n', lines) + "\n";
string before = Path.Combine(here, paper + "-before.txt");
if (!File.Exists(before))
    File.WriteAllText(before, text);
File.WriteAllText(Path.Combine(here, paper + ".txt"), text);
string[] old = File.ReadAllLines(before);
Console.WriteLine($"{paper}: {lines.Length} lines, {old.Except(lines).Count()} gone and {lines.Except(old).Count()} new since the first state");

static string ScriptPath([CallerFilePath] string path = "") => path;

IEnumerable<string> LinesOf(Type type)
{
    yield return $"T: {KindOf(type)}{BasesOf(type)}";
    if (type.IsSubclassOf(typeof(Delegate)))
    {
        MethodInfo invoke = type.GetMethod("Invoke")!;
        yield return $"delegate {ResultOf(invoke)} ({ParametersOf(invoke)})";
        yield break;
    }
    if (type.IsEnum)
    {
        foreach (string name in Enum.GetNames(type))
            yield return $"{name} = {Convert.ToInt64(Enum.Parse(type, name), CultureInfo.InvariantCulture)}";
        yield break;
    }

    foreach (FieldInfo field in type.GetFields(Declared).Where(field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly))
    {
        string value = field.IsLiteral ? " = " + ValueOf(field.GetRawConstantValue(), field.FieldType) : "";
        yield return $"field {(field.IsFamily ? "protected " : "")}{(field.IsLiteral ? "const " : field.IsStatic ? "static " : "")}{Named(nullability.Create(field))} {field.Name}{value}";
    }

    foreach (ConstructorInfo constructor in type.GetConstructors(Declared).Where(IsVisible))
        yield return $"{ReachOf(constructor)}new({ParametersOf(constructor)})";

    foreach (PropertyInfo property in type.GetProperties(Declared))
    {
        MethodInfo? get = IsVisible(property.GetMethod) ? property.GetMethod : null;
        MethodInfo? set = IsVisible(property.SetMethod) ? property.SetMethod : null;
        if ((get ?? set) is not MethodInfo accessor)
            continue;
        string how = "";
        if (get is not null)
            how += (get.IsPublic ? "" : "protected ") + "get; ";
        if (set is not null)
        {
            bool isInit = set.ReturnParameter.GetRequiredCustomModifiers().Any(mark => mark.Name == "IsExternalInit");
            how += (set.IsPublic ? "" : "protected ") + (isInit ? "init; " : "set; ");
        }
        NullabilityInfo info = nullability.Create(property);
        string kind = Named(info, get is null ? info.WriteState : info.ReadState);
        string allows = get is not null && set is not null && info.ReadState != info.WriteState ? $" set {info.WriteState}" : "";
        string index = property.GetIndexParameters().Length == 0 ? "" : $"[{ParametersOf(accessor)}]";
        string must = property.IsDefined(typeof(RequiredMemberAttribute)) ? "required " : "";
        yield return $"{must}{FormOf(accessor)}{kind} {property.Name}{index} {{ {how}}}{allows}";
    }

    foreach (EventInfo notice in type.GetEvents(Declared).Where(notice => IsVisible(notice.AddMethod)))
        yield return $"{FormOf(notice.AddMethod!)}event {Named(nullability.Create(notice))} {notice.Name}";

    foreach (MethodInfo method in type.GetMethods(Declared).Where(IsVisible))
    {
        if (method.IsSpecialName && !method.Name.StartsWith("op_", StringComparison.Ordinal))
            continue;
        if (method.IsDefined(typeof(CompilerGeneratedAttribute)))
            continue;
        string open = method.IsGenericMethodDefinition ? $"<{string.Join(", ", method.GetGenericArguments().Select(one => one.Name))}>" : "";
        yield return $"{FormOf(method)}{ResultOf(method)} {method.Name}{open}({ParametersOf(method)})";
    }
}

static bool IsVisible(MethodBase? method) => method is not null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

static string ReachOf(MethodBase method) => method.IsPublic ? "" : "protected ";

// Static, abstract, virtual or an override; of a member of an interface whether it has a body.
static string FormOf(MethodInfo method)
{
    string form = ReachOf(method);
    if (method.IsStatic)
        return form + "static ";
    if (method.DeclaringType!.IsInterface)
        return form + (method.IsAbstract ? "" : "with a body ");
    if (method.GetBaseDefinition() != method)
        return form + (method.IsFinal ? "sealed override " : "override ");
    return form + (method.IsAbstract ? "abstract " : method.IsVirtual && !method.IsFinal ? "virtual " : "");
}

string ResultOf(MethodInfo method) => method.ReturnType == typeof(void) ? "void" : Named(nullability.Create(method.ReturnParameter));

string ParametersOf(MethodBase method) =>
    string.Join(
        ", ",
        method
            .GetParameters()
            .Where(one => !(method.Name.StartsWith("set_", StringComparison.Ordinal) && one.Name == "value"))
            .Select(one =>
            {
                string way = one.IsOut ? "out " : one.ParameterType.IsByRef ? (one.IsIn ? "in " : "ref ") : "";
                if (one.IsDefined(typeof(ParamArrayAttribute)) || one.IsDefined(typeof(ParamCollectionAttribute)))
                    way += "params ";
                if (one.IsDefined(typeof(ExtensionAttribute)) || (one.Position == 0 && method.IsDefined(typeof(ExtensionAttribute))))
                    way += "this ";
                NullabilityInfo info = nullability.Create(one);
                string marks = string.Concat(
                    one.GetCustomAttributes()
                        .Where(mark => mark is NotNullWhenAttribute or MaybeNullWhenAttribute)
                        .Select(mark => $"[{mark.GetType().Name[..^9]}] ")
                );
                string value = one.HasDefaultValue ? " = " + ValueOf(one.DefaultValue, one.ParameterType) : "";
                return $"{marks}{way}{Named(info, one.IsOut ? info.ReadState : info.WriteState)} {one.Name}{value}";
            })
    );

static string ValueOf(object? value, Type type) =>
    value switch
    {
        null => type.IsValueType && Nullable.GetUnderlyingType(type) is null ? "default" : "null",
        string written => $"\"{written}\"",
        bool yes => yes ? "true" : "false",
        IFormattable number => (type.IsEnum ? type.Name + "." + Enum.ToObject(type, value) : number.ToString(null, CultureInfo.InvariantCulture)),
        _ => value.ToString()!,
    };

static string KindOf(Type type)
{
    StringBuilder kind = new();
    bool isRecord = type.GetMethod("<Clone>$") is not null
        || (type.IsValueType && type.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic) is not null);
    if (type.IsInterface)
        kind.Append("interface");
    else if (type.IsEnum)
        kind.Append(type.IsDefined(typeof(FlagsAttribute)) ? "flags enum : " : "enum : ").Append(Enum.GetUnderlyingType(type).Name);
    else if (type.IsSubclassOf(typeof(Delegate)))
        kind.Append("delegate");
    else if (type.IsValueType)
        kind.Append(type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly " : "").Append(isRecord ? "record struct" : "struct");
    else
        kind.Append(type is { IsAbstract: true, IsSealed: true } ? "static " : type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "open ")
            .Append(isRecord ? "record" : "class");
    return kind.ToString();
}

static string BasesOf(Type type)
{
    if (type.IsEnum || type.IsSubclassOf(typeof(Delegate)))
        return "";
    List<string> bases = type.BaseType is Type parent && parent != typeof(object) && parent != typeof(ValueType) ? [NameOf(parent)] : [];
    bases.AddRange(type.GetInterfaces().Where(face => face.IsVisible).Select(NameOf).Order(StringComparer.Ordinal));
    return bases.Count == 0 ? "" : " : " + string.Join(", ", bases);
}

// The type with a question mark wherever null may stand.
static string Named(NullabilityInfo info, NullabilityState? state = null)
{
    Type type = info.Type.IsByRef ? info.Type.GetElementType()! : info.Type;
    if (Nullable.GetUnderlyingType(type) is Type inner)
        return (info.GenericTypeArguments is [NullabilityInfo only] && only.Type == inner ? Named(only) : NameOf(inner)) + "?";
    string name;
    if (type.IsArray)
        name = (info.ElementType is null ? NameOf(type.GetElementType()!) : Named(info.ElementType)) + "[]";
    else if (type.IsGenericType && info.GenericTypeArguments.Length > 0)
        name = $"{Bare(type)}<{string.Join(", ", info.GenericTypeArguments.Select(one => Named(one)))}>";
    else
        name = NameOf(type);
    return !type.IsValueType && (state ?? info.ReadState) == NullabilityState.Nullable ? name + "?" : name;
}

static string NameOf(Type type) =>
    type.IsByRef ? NameOf(type.GetElementType()!)
    : type.IsArray ? NameOf(type.GetElementType()!) + "[]"
    : type.IsGenericType ? $"{Bare(type)}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>"
    : type.Name;

static string Bare(Type type) => type.Name.Split('`')[0];
