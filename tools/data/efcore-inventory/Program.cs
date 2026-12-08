using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

// The member definition is the porting spec's (docs/dforge/specs/2026-12-06-data-base-exit-design.md §3.3): public or
// protected members declared on the type, one line per name, attribute types by their type line only.

const string EfCoreVersion = "10.0.15";
const string NpgsqlVersion = "10.0.4";
const string Header = $"# EF Core {EfCoreVersion}, Npgsql.EntityFrameworkCore.PostgreSQL {NpgsqlVersion}";

string[] typeNames =
[
    "Microsoft.EntityFrameworkCore.DbContext",
    "Microsoft.EntityFrameworkCore.DbSet`1",
    "Microsoft.EntityFrameworkCore.DbContextOptions",
    "Microsoft.EntityFrameworkCore.DbContextOptions`1",
    "Microsoft.EntityFrameworkCore.DbContextOptionsBuilder",
    "Microsoft.EntityFrameworkCore.DbContextOptionsBuilder`1",
    "Microsoft.EntityFrameworkCore.ModelBuilder",
    "Microsoft.EntityFrameworkCore.EntityState",
    "Microsoft.EntityFrameworkCore.EF",
    "Microsoft.EntityFrameworkCore.DbFunctionsExtensions",
    "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions",
    "Microsoft.EntityFrameworkCore.RelationalQueryableExtensions",
    "Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions",
    "Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions",
    "Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions",
    "Microsoft.EntityFrameworkCore.RelationalKeyBuilderExtensions",
    "Microsoft.EntityFrameworkCore.RelationalIndexBuilderExtensions",
    "Microsoft.EntityFrameworkCore.ExecutionStrategyExtensions",
    "Microsoft.EntityFrameworkCore.DbUpdateException",
    "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException",
    "Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions",
    "Microsoft.EntityFrameworkCore.NpgsqlDbFunctionsExtensions",
    "Microsoft.EntityFrameworkCore.IndexAttribute",
    "Microsoft.EntityFrameworkCore.KeylessAttribute",
    "Microsoft.EntityFrameworkCore.PrimaryKeyAttribute",
    "Microsoft.EntityFrameworkCore.PrecisionAttribute",
    "Microsoft.EntityFrameworkCore.UnicodeAttribute",
    "Microsoft.EntityFrameworkCore.CommentAttribute",
    "Microsoft.EntityFrameworkCore.BackingFieldAttribute",
    "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade",
    "Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker",
    "Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry",
    "Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry`1",
    "Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry",
    "Microsoft.EntityFrameworkCore.ChangeTracking.PropertyValues",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder`1",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder`1",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.KeyBuilder",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder",
    "Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder`1",
    "Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder`1",
    "Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction",
    "Microsoft.EntityFrameworkCore.Storage.IExecutionStrategy",
    "Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions",
    "Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder",
    "System.ComponentModel.DataAnnotations.KeyAttribute",
    "System.ComponentModel.DataAnnotations.RequiredAttribute",
    "System.ComponentModel.DataAnnotations.MaxLengthAttribute",
    "System.ComponentModel.DataAnnotations.StringLengthAttribute",
    "System.ComponentModel.DataAnnotations.ConcurrencyCheckAttribute",
    "System.ComponentModel.DataAnnotations.TimestampAttribute",
    "System.ComponentModel.DataAnnotations.Schema.ColumnAttribute",
    "System.ComponentModel.DataAnnotations.Schema.TableAttribute",
    "System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute",
    "System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedAttribute",
    "System.ComponentModel.DataAnnotations.Schema.ForeignKeyAttribute",
    "System.ComponentModel.DataAnnotations.Schema.InversePropertyAttribute",
];

string? check = null;
string? output = null;
if (args.Length == 2 && args[0] == "--check")
    check = args[1];
else if (args.Length == 1 && !args[0].StartsWith('-'))
    output = args[0];
else
{
    Console.Error.WriteLine("usage: efcore-inventory <output> | --check <file>");
    return 2;
}

// Each anchor loads one assembly the type list draws from.
Assembly[] assemblies =
[
    typeof(DbContext).Assembly,
    typeof(IndexAttribute).Assembly,
    typeof(RelationalDatabaseFacadeExtensions).Assembly,
    typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly,
    typeof(KeyAttribute).Assembly,
];

foreach (
    (Assembly assembly, string expected) in new[]
    {
        (typeof(DbContext).Assembly, EfCoreVersion),
        (typeof(RelationalDatabaseFacadeExtensions).Assembly, EfCoreVersion),
        (typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly, NpgsqlVersion),
    }
)
{
    string version = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split(
        '+'
    )[0];
    if (version != expected)
    {
        Console.Error.WriteLine($"inventory: {assembly.GetName().Name} is {version}, the header names {expected}");
        return 1;
    }
}

List<(string Name, List<string> Members)> types = [];
foreach (string typeName in typeNames)
{
    Type? type = assemblies.Select(a => a.GetType(typeName)).FirstOrDefault(t => t is not null);
    if (type is null)
    {
        Console.Error.WriteLine($"inventory: type {typeName} not found");
        return 1;
    }
    types.Add((CSharpName(type), typeof(Attribute).IsAssignableFrom(type) ? [] : Members(type)));
}

List<string> lines = [Header];
foreach ((string name, List<string> members) in types.OrderBy(t => t.Name, StringComparer.Ordinal))
{
    lines.Add(name);
    lines.AddRange(members.Select(member => $"{name}|{member}"));
}

if (output is not null)
{
    File.WriteAllText(output, string.Join('\n', lines) + "\n");
    return 0;
}

string[] existing = File.Exists(check) ? File.ReadAllLines(check!) : [];
int count = Math.Max(existing.Length, lines.Count);
for (int i = 0; i < count; i++)
{
    if (i >= existing.Length || i >= lines.Count || existing[i] != lines[i])
    {
        Console.Error.WriteLine($"inventory: {check} differs at line {i + 1}");
        return 1;
    }
}
return 0;

static string CSharpName(Type type)
{
    if (!type.IsGenericTypeDefinition)
        return type.FullName!;
    string name = type.FullName!;
    return name[..name.IndexOf('`')] + "<" + string.Join(", ", type.GetGenericArguments().Select(a => a.Name)) + ">";
}

static List<string> Members(Type type)
{
    const BindingFlags Flags =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    HashSet<MethodInfo> accessors = [];
    foreach (PropertyInfo property in type.GetProperties(Flags))
        accessors.UnionWith(property.GetAccessors(nonPublic: true));
    foreach (EventInfo e in type.GetEvents(Flags))
    {
        foreach (MethodInfo? method in new[] { e.AddMethod, e.RemoveMethod, e.RaiseMethod })
        {
            if (method is not null)
                accessors.Add(method);
        }
    }

    SortedSet<string> names = new(StringComparer.Ordinal);
    foreach (MemberInfo member in type.GetMembers(Flags))
    {
        bool keep = member switch
        {
            ConstructorInfo constructor => Visible(constructor),
            MethodInfo method => Visible(method) && !accessors.Contains(method) && !OverridesObject(method),
            PropertyInfo property => property.GetAccessors(nonPublic: true).Any(Visible),
            EventInfo e => e.AddMethod is not null && Visible(e.AddMethod),
            FieldInfo field => (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                && !field.Attributes.HasFlag(FieldAttributes.RTSpecialName),
            _ => false,
        };
        if (!keep || Hidden(member))
            continue;
        if (member.Name.Contains('.') && member is not ConstructorInfo)
            continue;
        names.Add(member.Name);
    }
    return [.. names];
}

static bool Visible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

static bool OverridesObject(MethodInfo method) =>
    method.Name is "ToString" or "Equals" or "GetHashCode" or "Finalize"
    && method.GetBaseDefinition().DeclaringType == typeof(object)
    && method.DeclaringType != typeof(object);

static bool Hidden(MemberInfo member) =>
    member.IsDefined(typeof(ObsoleteAttribute), inherit: false)
    || member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
    || member.GetCustomAttribute<EditorBrowsableAttribute>(inherit: false)?.State == EditorBrowsableState.Never;
