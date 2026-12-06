using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Darkraise.Tests.Data.Porting;

internal sealed record GuideRow(
    string? Section,
    string EfCore,
    string Status,
    IReadOnlyList<string> Darkraise,
    string Note,
    int Line
);

// src/Darkraise/Data/PORTING.md as the guard rules read it: the rows of the tables under `## API tables` (one `###`
// section per EF Core type) and under `## Darkraise only`; tables anywhere else are prose.
internal sealed class PortingGuide
{
    public const string ApiTables = "API tables";
    public const string DarkraiseOnly = "Darkraise only";

    private PortingGuide(IReadOnlyList<string> sections, IReadOnlyList<GuideRow> rows)
    {
        Sections = sections;
        Rows = rows;
    }

    public IReadOnlyList<string> Sections { get; }

    public IReadOnlyList<GuideRow> Rows { get; }

    public static PortingGuide Parse(string markdown)
    {
        List<string> sections = [];
        List<GuideRow> rows = [];
        string? part = null;
        string? section = null;
        string[] lines = markdown.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r').Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                part = line[3..].Trim();
                section = null;
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                section = part == ApiTables ? Unquote(line[4..]) : null;
                if (section is not null)
                    sections.Add(section);
                continue;
            }
            if (!line.StartsWith('|'))
                continue;
            bool inTable = (part == ApiTables && section is not null) || part == DarkraiseOnly;
            if (!inTable)
                continue;

            List<string> cells = Cells(line);
            if (cells.Count > 0 && cells[0] == "EF Core")
                continue;
            if (cells.All(cell => cell.Length > 0 && cell.Trim(':').Length > 0 && cell.Trim(':').All(c => c == '-')))
                continue;
            while (cells.Count < 4)
                cells.Add("");
            IReadOnlyList<string> darkraise = cells[2] is "-" or "" ? [] : SplitNames(cells[2]);
            rows.Add(new GuideRow(part == ApiTables ? section : null, cells[0], cells[1], darkraise, cells[3], i + 1));
        }
        return new PortingGuide(sections, rows);
    }

    private static string Unquote(string cell) => cell.Replace("`", "", StringComparison.Ordinal).Trim();

    private static List<string> Cells(string line)
    {
        string body = line.Trim();
        if (body.StartsWith('|'))
            body = body[1..];
        if (body.EndsWith('|') && !body.EndsWith("\\|", StringComparison.Ordinal))
            body = body[..^1];
        List<string> cells = [];
        StringBuilder cell = new();
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] == '\\' && i + 1 < body.Length && body[i + 1] == '|')
            {
                cell.Append('|');
                i++;
            }
            else if (body[i] == '|')
            {
                cells.Add(Unquote(cell.ToString()));
                cell.Clear();
            }
            else
                cell.Append(body[i]);
        }
        cells.Add(Unquote(cell.ToString()));
        return cells;
    }

    // `, ` separates names except inside a generic argument list (`Foo<A, B>.Bar`).
    private static List<string> SplitNames(string cell)
    {
        List<string> names = [];
        int depth = 0;
        int start = 0;
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '<')
                depth++;
            else if (cell[i] == '>')
                depth--;
            else if (depth == 0 && cell[i] == ',' && i + 1 < cell.Length && cell[i + 1] == ' ')
            {
                names.Add(cell[start..i].Trim());
                start = i + 2;
            }
        }
        names.Add(cell[start..].Trim());
        return names;
    }
}

// tools/data/efcore-inventory.txt (plan contract C4): the header line, then type lines and `type|member` lines.
internal sealed class EfCoreInventory
{
    private EfCoreInventory(string header, IReadOnlyDictionary<string, IReadOnlyList<string>> types)
    {
        Header = header;
        Types = types;
    }

    public string Header { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Types { get; }

    public static EfCoreInventory Parse(string text)
    {
        string[] lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        Dictionary<string, List<string>> types = new(StringComparer.Ordinal);
        foreach (string line in lines.Skip(1))
        {
            if (line.Length == 0)
                continue;
            int bar = line.IndexOf('|', StringComparison.Ordinal);
            if (bar < 0)
            {
                types.TryAdd(line, []);
                continue;
            }
            string type = line[..bar];
            if (!types.TryGetValue(type, out List<string>? members))
                types[type] = members = [];
            members.Add(line[(bar + 1)..]);
        }
        return new EfCoreInventory(
            lines[0],
            types.ToDictionary(t => t.Key, t => (IReadOnlyList<string>)t.Value, StringComparer.Ordinal)
        );
    }
}

// The spec's §3.3 member definition on the Darkraise side, the same one tools/data/efcore-inventory applies to EF Core.
internal static class DarkraiseMembers
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    public static string NameOf(Type type)
    {
        if (!type.IsGenericTypeDefinition)
            return type.Name;
        string name = type.Name;
        int tick = name.IndexOf('`', StringComparison.Ordinal);
        return (tick < 0 ? name : name[..tick]) + "<" + string.Join(", ", type.GetGenericArguments().Select(a => a.Name)) + ">";
    }

    public static IReadOnlyList<string> Of(Type type)
    {
        HashSet<MethodInfo> accessors = [];
        foreach (PropertyInfo property in type.GetProperties(Declared))
            accessors.UnionWith(property.GetAccessors(nonPublic: true));
        foreach (EventInfo e in type.GetEvents(Declared))
        {
            foreach (MethodInfo? method in new[] { e.AddMethod, e.RemoveMethod, e.RaiseMethod })
            {
                if (method is not null)
                    accessors.Add(method);
            }
        }

        SortedSet<string> names = new(StringComparer.Ordinal);
        foreach (MemberInfo member in type.GetMembers(Declared))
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
            if (member.Name.Contains('.', StringComparison.Ordinal) && member is not ConstructorInfo)
                continue;
            names.Add(member.Name);
        }
        return [.. names];
    }

    private static bool Visible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

    private static bool OverridesObject(MethodInfo method) =>
        method.Name is "ToString" or "Equals" or "GetHashCode" or "Finalize"
        && method.GetBaseDefinition().DeclaringType == typeof(object)
        && method.DeclaringType != typeof(object);

    private static bool Hidden(MemberInfo member) =>
        member.IsDefined(typeof(ObsoleteAttribute), inherit: false)
        || member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        || member.GetCustomAttribute<EditorBrowsableAttribute>(inherit: false)?.State == EditorBrowsableState.Never;
}
