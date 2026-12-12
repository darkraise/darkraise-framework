using System.Text.Json;

namespace Darkraise.Data.Testing;

/// <summary>Reads the servers file that <c>tools/data/servers.py up</c> writes, as the two variables announce it.</summary>
public static class DatabaseServers
{
    public const string ServersVariable = "DARKRAISE_DATA_SERVERS";
    public const string RequireVariable = "DARKRAISE_DATA_REQUIRE";
    public const string NotAnnounced = "no database server announced (DARKRAISE_DATA_SERVERS)";

    /// <summary>The server of the server-less checks: no host, no credentials, no database.</summary>
    public static readonly DatabaseServer Local = new(BehaviourRows.LocalServer, "local", "", "", 0, "", "", "");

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

    // The optional "ca" (a path or null) and "roles" (role key -> {"user", "password"}) of an entry.
    private static string? ReadExtras(JsonElement entry, int index, ref DatabaseServer server)
    {
        if (entry.TryGetProperty("ca", out JsonElement ca))
        {
            if (ca.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                return $"entry {index}: ca is not a string or null";
            server = server with { Ca = ca.GetString() };
        }

        if (entry.TryGetProperty("certificate", out JsonElement certificate))
        {
            if (certificate.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                return $"entry {index}: certificate is not a string or null";
            server = server with { Certificate = certificate.GetString() };
        }

        if (entry.TryGetProperty("integrated", out JsonElement integrated))
        {
            if (integrated.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return $"entry {index}: integrated is not a boolean";
            server = server with { Integrated = integrated.GetBoolean() };
        }

        if (!entry.TryGetProperty("roles", out JsonElement roles))
            return null;
        if (roles.ValueKind != JsonValueKind.Object)
            return $"entry {index}: roles is not an object";
        Dictionary<string, DatabaseRole> read = [];
        foreach (JsonProperty role in roles.EnumerateObject())
        {
            if (
                role.Value.ValueKind != JsonValueKind.Object
                || !role.Value.TryGetProperty("user", out JsonElement user)
                || user.ValueKind != JsonValueKind.String
                || !role.Value.TryGetProperty("password", out JsonElement password)
                || password.ValueKind != JsonValueKind.String
            )
                return $"entry {index}: roles.{role.Name} has no user and password";
            read[role.Name] = new DatabaseRole(user.GetString()!, password.GetString()!);
        }

        if (read.Count > 0)
            server = server with { Roles = read.AsReadOnly() };
        return null;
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
                string? extras = ReadExtras(entry, index, ref server);
                if (extras is not null)
                    return extras;
                servers.Add(server);
                index++;
            }
        }
        return null;
    }
}
