using System.Globalization;
using System.Text.Json;
using Darkraise.Remote;

namespace Darkraise.Remote.Testing;

/// <summary>Reads the servers file that <c>tools/remote/servers.py up</c> writes, as the two variables announce it.</summary>
public static class RemoteServers
{
    public const string ServersVariable = "DARKRAISE_REMOTE_SERVERS";
    public const string RequireVariable = "DARKRAISE_REMOTE_REQUIRE";
    public const string NotAnnounced = "no remote server announced (DARKRAISE_REMOTE_SERVERS)";

    private static readonly string[] Software = ["openssh", "dropbear"];

    public static RemoteAnnouncement FromEnvironment() =>
        Read(
            Environment.GetEnvironmentVariable(ServersVariable),
            Environment.GetEnvironmentVariable(RequireVariable),
            File.ReadAllText,
            File.Exists
        );

    /// <summary>The announced servers and the problems of the announcement, from the two variables' values.</summary>
    /// <param name="serversVariable">The value of <see cref="ServersVariable"/>: the servers file's path, or empty.</param>
    /// <param name="requireVariable">The value of <see cref="RequireVariable"/>: comma-separated server ids, or empty.</param>
    /// <param name="readFile">Reads a file's text; it may throw <see cref="IOException"/> or return null.</param>
    /// <param name="fileExists">Whether a file exists; asked for the servers file and for each key file.</param>
    public static RemoteAnnouncement Read(
        string? serversVariable,
        string? requireVariable,
        Func<string, string?> readFile,
        Func<string, bool> fileExists
    )
    {
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(fileExists);
        string[] required = (requireVariable ?? "").Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (string.IsNullOrEmpty(serversVariable))
        {
            string[] unset = [.. required.Select(id => $"{RequireVariable} names {id}, but {ServersVariable} is not set")];
            return new RemoteAnnouncement(required.Length > 0, [], unset);
        }

        string path = serversVariable;
        if (!fileExists(path))
            return new RemoteAnnouncement(true, [], [$"{path}: does not exist"]);
        string? text;
        try
        {
            text = readFile(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new RemoteAnnouncement(true, [], [$"{path}: cannot be read: {exception.Message}"]);
        }
        if (text is null)
            return new RemoteAnnouncement(true, [], [$"{path}: cannot be read"]);

        List<string> problems = [];
        List<RemoteServer> servers = [];
        string? malformed = Parse(text, path, fileExists, servers, problems);
        if (malformed is not null)
            return new RemoteAnnouncement(true, [], [$"{path}: not a servers file: {malformed}"]);
        if (servers.Count == 0 && problems.Count == 0)
            problems.Add($"{path}: lists no server");

        List<RemoteServer> distinct = [.. servers.DistinctBy(server => server.Id)];
        foreach (string id in servers.GroupBy(server => server.Id).Where(group => group.Count() > 1).Select(group => group.Key))
            problems.Add($"{path}: lists {id} twice");
        foreach (string id in required.Where(id => distinct.TrueForAll(server => server.Id != id)))
            problems.Add($"{RequireVariable} names {id}, which {path} does not list");
        return new RemoteAnnouncement(true, distinct, problems);
    }

    // Adds each readable entry to servers and a problem for each other one; returns what makes the whole text something
    // other than a servers file, or null.
    private static string? Parse(
        string text,
        string path,
        Func<string, bool> fileExists,
        List<RemoteServer> servers,
        List<string> problems
    )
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
                string? problem = ReadEntry(entry, fileExists, out RemoteServer? server, out string name);
                if (server is not null)
                    servers.Add(server);
                else
                    problems.Add($"{path}: entry {index.ToString(CultureInfo.InvariantCulture)} ({name}): {problem}");
                index++;
            }
        }
        return null;
    }

    private static string? ReadEntry(JsonElement entry, Func<string, bool> fileExists, out RemoteServer? server, out string name)
    {
        server = null;
        name = "no id";
        if (entry.ValueKind != JsonValueKind.Object)
            return "not an object";
        if (entry.TryGetProperty("id", out JsonElement idValue) && idValue.ValueKind == JsonValueKind.String)
            name = idValue.GetString()!;

        string? missing = null;
        string Text(string field)
        {
            if (
                entry.TryGetProperty(field, out JsonElement value)
                && value.ValueKind == JsonValueKind.String
                && value.GetString()!.Length > 0
            )
                return value.GetString()!;
            missing ??= $"{field} is missing or not a non-empty string";
            return "";
        }

        string id = Text("id");
        string software = Text("software");
        string version = Text("version");
        string host = Text("host");
        string user = Text("user");
        string password = Text("password");
        string keyFile = Text("keyFile");
        if (missing is not null)
            return missing;
        if (!Software.Contains(software))
            return $"the unknown software {software}";
        bool isLegacy = false;
        if (entry.TryGetProperty("profile", out JsonElement profile))
        {
            isLegacy = profile.ValueKind == JsonValueKind.String && profile.ValueEquals("legacy");
            bool isModern = profile.ValueKind == JsonValueKind.String && profile.ValueEquals("modern");
            if (!isLegacy && !isModern)
            {
                return $"the unknown profile {profile.GetRawText()}";
            }
        }

        if (
            !entry.TryGetProperty("port", out JsonElement portValue)
            || portValue.ValueKind != JsonValueKind.Number
            || !portValue.TryGetInt32(out int port)
            || port is < 1 or > 65535
        )
            return "port is missing or not a number from 1 to 65535";
        if (
            !entry.TryGetProperty("hostKeys", out JsonElement keysValue)
            || keysValue.ValueKind != JsonValueKind.Array
            || keysValue.GetArrayLength() == 0
            || keysValue
                .EnumerateArray()
                .Any(key => key.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(key.GetString()))
        )
            return "hostKeys is missing or not a list of non-empty strings";
        if (!fileExists(keyFile))
            return $"the key file {keyFile} does not exist";

        string[] hostKeys = [.. keysValue.EnumerateArray().Select(key => key.GetString()!)];
        server = new RemoteServer(id, software, version, new RemoteEndpoint(host, port), user, password, keyFile, hostKeys)
        {
            IsLegacy = isLegacy,
        };
        return null;
    }
}
