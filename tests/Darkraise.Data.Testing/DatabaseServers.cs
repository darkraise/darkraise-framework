using System.Text.Json;

namespace Darkraise.Data.Testing;

/// <summary>Reads the servers file that <c>tools/data/servers.py up</c> writes, as the two variables announce it.</summary>
public static class DatabaseServers
{
    public const string ServersVariable = "DARKRAISE_DATA_SERVERS";
    public const string RequireVariable = "DARKRAISE_DATA_REQUIRE";
    public const string NotAnnounced = "no database server announced (DARKRAISE_DATA_SERVERS)";

    private static readonly string[] Providers = ["postgres", "mysql", "sqlserver"];

    public static DatabaseAnnouncement FromEnvironment() =>
        Read(
            Environment.GetEnvironmentVariable(ServersVariable),
            Environment.GetEnvironmentVariable(RequireVariable),
            File.ReadAllText
        );

    public static DatabaseAnnouncement Read(string? serversPath, string? require, Func<string, string> readAllText)
    {
        ArgumentNullException.ThrowIfNull(readAllText);
        string[] required = (require ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (string.IsNullOrWhiteSpace(serversPath))
        {
            string[] unset = [.. required.Select(id => $"{RequireVariable} names {id}, but {ServersVariable} is not set")];
            return new DatabaseAnnouncement(required.Length > 0, [], unset);
        }

        string text;
        try
        {
            text = readAllText(serversPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new DatabaseAnnouncement(true, [], [$"{serversPath}: cannot be read: {exception.Message}"]);
        }

        List<DatabaseServer> listed = [];
        string? malformed = Parse(text, listed);
        if (malformed is not null)
            return new DatabaseAnnouncement(true, [], [$"{serversPath}: not a servers file: {malformed}"]);

        List<string> problems = [];
        if (listed.Count == 0)
            problems.Add($"{serversPath}: lists no server");
        List<DatabaseServer> distinct = [.. listed.DistinctBy(server => server.Id)];
        foreach (string id in listed.GroupBy(server => server.Id).Where(group => group.Count() > 1).Select(group => group.Key))
            problems.Add($"{serversPath}: lists {id} twice");
        foreach (DatabaseServer server in distinct.Where(server => !Providers.Contains(server.Provider)))
            problems.Add($"{serversPath}: {server.Id} has the unknown provider {server.Provider}");
        foreach (string id in required.Where(id => distinct.TrueForAll(server => server.Id != id)))
            problems.Add($"{RequireVariable} names {id}, which {serversPath} does not list");
        return new DatabaseAnnouncement(true, [.. distinct.Where(server => Providers.Contains(server.Provider))], problems);
    }

    // Adds every entry of the file to the list, or returns what makes the text something other than a servers file.
    private static string? Parse(string text, List<DatabaseServer> servers)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return "the root is not an array";
            int index = 0;
            foreach (JsonElement entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    return $"entry {index} is not an object";
                string? missing = null;
                string Text(string name)
                {
                    if (entry.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
                        return value.GetString()!;
                    missing ??= $"entry {index}: {name} is missing or not a string";
                    return "";
                }

                int port = 0;
                if (
                    !entry.TryGetProperty("port", out JsonElement number)
                    || number.ValueKind != JsonValueKind.Number
                    || !number.TryGetInt32(out port)
                    || port is < 1 or > 65535
                )
                    missing = $"entry {index}: port is missing or not a number from 1 to 65535";
                DatabaseServer server = new(
                    Text("id"),
                    Text("provider"),
                    Text("version"),
                    Text("host"),
                    port,
                    Text("user"),
                    Text("password"),
                    Text("database")
                );
                if (missing is not null)
                    return missing;
                servers.Add(server);
                index++;
            }
        }
        return null;
    }
}
