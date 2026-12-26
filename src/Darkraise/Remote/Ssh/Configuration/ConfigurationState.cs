using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Darkraise.Remote.Ssh.Configuration;

// What is in effect for a host at one point of the evaluation: the lines that have won so far, in the order they were read. It
// decides which of two lines that say the same option wins, and at the end what becomes of each.
[Experimental("DRREMOTE001")]
internal sealed class ConfigurationState
{
    private const int DefaultPort = 22;

    // The steps of all the comparisons of a pattern of the files with a text that is theirs too, or the name of a file. The
    // limits hold each text, but the product of the longest that they allow takes hours. This takes about a second, and ordinary
    // files need a few thousand.
    private const long MaxSteps = 1L << 28;

    private readonly ConfigurationTokens _tokens;
    private readonly List<Entry> _entries = [];

    // The first line of each option.
    private readonly Dictionary<string, Entry> _first = new(StringComparer.OrdinalIgnoreCase);

    // The lines of the options that add up, each with its arguments.
    private readonly HashSet<string> _added = [];

    // The names of all SendEnv lines, each with the names of the line it is from, and how many characters they come to.
    private readonly Dictionary<string, List<string>> _sent = [];
    private long _sentLength;

    // The Match and Include lines that were left out. The second pass comes by them again.
    private readonly HashSet<(string File, int Line)> _left = [];

    // What the Hostname in effect stands for, and the name that the first pass and the canonicalization led to.
    private string? _hostName;
    private string? _settledName;

    private IReadOnlyList<IPAddress>? _localAddresses;

    private long _steps;

    public ConfigurationState(SshConfigurationQuery query, ConfigurationMachine machine, RemoteLimits limits)
    {
        Query = query;
        Machine = machine;
        Limits = limits;
        _tokens = new ConfigurationTokens(this);
        if (query.Jump is { } jump)
        {
            Apply(ConfigurationKeywords.Find("ProxyJump"), jump);
        }
    }

    public SshConfigurationQuery Query { get; }

    public ConfigurationMachine Machine { get; }

    public RemoteLimits Limits { get; }

    // The host to connect to, as far as it is known.
    public string HostName => _settledName ?? _hostName ?? Query.Host;

    // Match compares the user as the file has it, as OpenSSH does.
    public string UserName => Query.UserName ?? Read("User") ?? Machine.LocalUser;

    public int Port =>
        Query.Port ?? (Read("Port") is { } text && ConfigurationValues.TryReadPort(text, out int port) ? port : DefaultPort);

    public string Tag => Query.Tag ?? Read("Tag") ?? "";

    // The name the keys of the host are filed under.
    public string HostKey => Read("HostKeyAlias")?.ToLowerInvariant() ?? Query.Host;

    // Asked of the machine once for a host, however many lines compare them.
    public IReadOnlyList<IPAddress> LocalAddresses => _localAddresses ??= Machine.LocalAddresses(null);

    // Whether this machine connects to the host itself.
    public bool IsDirect => IsNone(Read("ProxyJump")) && IsNone(Read("ProxyCommand"));

    // The line of an option that is in effect, the first one for an option that adds up.
    public SshDirective? Find(string keyword) => _first.TryGetValue(keyword, out Entry? entry) ? entry.Directive : null;

    // The first argument of an option.
    public string? Read(string keyword) => Find(keyword)?.Arguments[0];

    // The name at the end of the first pass. No Hostname that comes later counts.
    public void Settle(string name) => _settledName = name;

    // An argument of an Include, or null and why.
    public string? ReplaceInclude(SshDirective directive, string argument, bool takesHome, out string? reason) =>
        _tokens.ReplaceInclude(directive, argument, takesHome, out reason);

    // Compares a text of the files with a list of patterns of theirs, unless that and all before it take too many steps.
    public bool Matches(SshDirective directive, string text, string patternList, bool ignoreCase)
    {
        Count(directive, text.Length, patternList.Length);
        return ConfigurationValues.Matches(text, patternList, ignoreCase);
    }

    // Counts a comparison, which takes at worst a step for each character of the text at each one of the pattern.
    public void Count(SshDirective directive, long textLength, long patternLength)
    {
        _steps += (textLength + 1) * (patternLength + 1);
        if (_steps > MaxSteps)
        {
            throw ConfigurationText.Fail(directive, "the files compare too many long names with too many long patterns.");
        }
    }

    // Leaves out a Match or an Include, however often it is read.
    public void Leave(SshDirective directive, string reason)
    {
        if (_left.Add((directive.File, directive.Line)))
        {
            _entries.Add(new Entry(ConfigurationKeywords.Find(directive.Keyword), directive) { Reason = reason });
        }
    }

    // Puts a line into effect, unless one before it, or the query, has decided what it says.
    public void Apply(ConfigurationKeyword keyword, SshDirective directive)
    {
        switch (keyword.Name)
        {
            case "Hostname" when _settledName is not null:
            case "User" when Query.UserName is not null:
            case "Port" when Query.Port is not null:
            case "Tag" when Query.Tag is not null:
            case "ProxyJump" when Find("ProxyCommand") is not null:
            case "ProxyCommand" when !IsNone(Read("ProxyJump")):
                return;
            case "SendEnv":
                ApplySent(keyword, directive);
                return;
            case "IdentityFile" or "CertificateFile" or "LocalForward" or "RemoteForward" or "DynamicForward":
                if (_added.Add($"{keyword.Name}\0{string.Join('\0', directive.Arguments)}"))
                {
                    Add(keyword, directive);
                }

                return;
            default:
                // An option that OpenSSH does not know counts by the name that was written.
                if (!_first.ContainsKey(keyword.Name))
                {
                    ConfigurationCheck.Check(directive);
                    Add(
                        IsForeign(keyword, directive) ? keyword with { Group = ConfigurationGroup.Foreign } : keyword,
                        keyword.Name == "SetEnv" ? KeepFirst(directive) : directive
                    );
                }

                return;
        }
    }

    // What has come of it all, its tokens replaced.
    public SshHostConfiguration Build()
    {
        string? user = _tokens.ReadUser(out _);
        List<SshDirective> directives = [];
        List<SshUnappliedDirective> notApplied = [];
        foreach (Entry entry in _entries)
        {
            SshDirective directive = entry.Directive;
            string? reason = entry.Reason;
            if (entry.Names is not null)
            {
                if (entry.Names.Count == 0)
                {
                    continue;
                }

                directive = directive with { Arguments = [.. entry.Names] };
            }
            else if (reason is null && !entry.Keyword.IsApplied)
            {
                reason = AsksForNothing(entry) ? null : ReasonOf(entry);
            }
            else if (reason is null && !entry.IsReplaced)
            {
                if (_tokens.TryReplace(directive, out IReadOnlyList<string>? arguments, out string? failure))
                {
                    directive = directive with { Arguments = arguments };
                    CheckHosts(directive);
                }
                else
                {
                    reason = Failed(failure);
                }
            }

            if (reason is null)
            {
                directives.Add(directive);
            }
            else
            {
                notApplied.Add(
                    new SshUnappliedDirective(directive, reason)
                    {
                        Host = Query.Host,
                        IsSecurityRelevant = entry.Keyword.IsSecurityRelevant || directive.Keyword == "Match",
                    }
                );
            }
        }

        return new SshHostConfiguration(
            Query.Host,
            HostName,
            user ?? Machine.LocalUser,
            Port,
            directives.AsReadOnly(),
            notApplied.AsReadOnly()
        );
    }

    public static string Failed(string failure) => $"A value in it is missing: {failure}";

    private static bool IsNone(string? argument) => argument is null || ConfigurationValues.IsWord(argument, "none");

    // `no`, `none` and `false` ask an option that is not applied for what the module does anyway. For one that nobody knows that
    // is not known, and two say something all the same. Of a command and of a file only `none` says that there is none: ssh runs
    // the command `false`, which lets nobody through.
    private static bool AsksForNothing(Entry entry) =>
        entry.Keyword.Group != ConfigurationGroup.Unknown
        && entry.Keyword.Name is not ("SessionType" or "RefuseConnection")
        && entry.Directive.Arguments.Count == 1
        && (
            IsNone(entry.Directive.Arguments[0])
            || (
                entry.Keyword.Name is not ("ProxyCommand" or "KnownHostsCommand" or "RevokedHostKeys")
                && ConfigurationValues.TryReadFlag(entry.Directive.Arguments[0], out bool flag)
                && !flag
            )
        );

    private static string ReasonOf(Entry entry) =>
        entry.Keyword switch
        {
            { Name: "RefuseConnection" } =>
                $"The file refuses the connection: {RemoteText.EscapeShort(string.Join(' ', entry.Directive.Arguments))}",
            { Group: ConfigurationGroup.Unknown } => "OpenSSH has no such option.",
            { Group: ConfigurationGroup.Foreign } => "The option is not one of OpenSSH's own.",
            _ => "This module does not have the option.",
        };

    // Whether an option that OpenSSH does not know is one that the file itself says to pass over.
    private bool IsForeign(ConfigurationKeyword keyword, SshDirective directive) =>
        keyword.Group == ConfigurationGroup.Unknown
        && Read("IgnoreUnknown") is { } patterns
        && Matches(directive, keyword.Name, patterns, ignoreCase: true);

    // A SetEnv that names a variable twice means the first.
    private static SshDirective KeepFirst(SshDirective directive) =>
        directive with
        {
            Arguments = [.. directive.Arguments.DistinctBy(static argument => argument[..argument.IndexOf('=')])],
        };

    private void Add(ConfigurationKeyword keyword, SshDirective directive)
    {
        var entry = new Entry(keyword, directive);
        if (keyword.Name == "Hostname")
        {
            // Now, because Host, Match and Include ask for it.
            if (_tokens.TryReplace(directive, out IReadOnlyList<string>? arguments, out string? failure))
            {
                entry.Directive = directive with { Arguments = arguments };
                entry.IsReplaced = true;
                CheckHosts(entry.Directive);
                _hostName = arguments[0];
            }
            else
            {
                entry.Reason = Failed(failure);
            }
        }

        _entries.Add(entry);
        _first.TryAdd(keyword.Name, entry);
    }

    // `-pattern` takes away what the lines before it, and the arguments before it on its own line, have added.
    private void ApplySent(ConfigurationKeyword keyword, SshDirective directive)
    {
        ConfigurationCheck.Check(directive);
        List<string> names = [];
        _entries.Add(new Entry(keyword, directive) { Names = names });
        foreach (string argument in directive.Arguments)
        {
            if (!argument.StartsWith('-'))
            {
                if (_sent.TryAdd(argument, names))
                {
                    names.Add(argument);
                    _sentLength += argument.Length;
                }

                continue;
            }

            string pattern = argument[1..];
            Count(directive, _sentLength + _sent.Count, pattern.Length);
            string[] taken = [.. _sent.Keys.Where(name => RemotePattern.Matches(name, pattern, ignoreCase: false))];
            HashSet<List<string>> touched = [];
            foreach (string name in taken)
            {
                touched.Add(_sent[name]);
                _sent.Remove(name);
                _sentLength -= name.Length;
            }

            foreach (List<string> line in touched)
            {
                line.RemoveAll(name => !_sent.ContainsKey(name));
            }
        }
    }

    // The names that go to the module's own types later, held to their rules here, where the line is known.
    private static void CheckHosts(SshDirective directive)
    {
        try
        {
            switch (directive.Keyword)
            {
                case "Hostname" or "HostKeyAlias":
                    // A name is used in lower case, which may be longer, and an address with a zone as it is.
                    _ = new RemoteEndpoint(directive.Arguments[0], DefaultPort);
                    _ = new RemoteEndpoint(directive.Arguments[0].ToLowerInvariant(), DefaultPort);
                    break;
                case "ProxyJump" when !IsNone(directive.Arguments[0]):
                    foreach (
                        (string? User, string Host, int? Port) hop in ConfigurationValues.ReadJump(directive.Arguments[0]) ?? []
                    )
                    {
                        _ = new RemoteEndpoint(hop.Host, DefaultPort);
                        _ = new SshConfigurationQuery(hop.Host) { UserName = hop.User };
                    }

                    break;
            }
        }
        catch (ArgumentException error)
        {
            throw ConfigurationText.Fail(directive, $"{directive.Keyword} names a host that cannot be one.", error);
        }
    }

    // A line in effect. Of a SendEnv the names that no later line has taken away; of any other option null.
    private sealed class Entry(ConfigurationKeyword keyword, SshDirective directive)
    {
        public ConfigurationKeyword Keyword { get; } = keyword;

        public SshDirective Directive { get; set; } = directive;

        // Whether the arguments have their tokens replaced already.
        public bool IsReplaced { get; set; }

        public string? Reason { get; set; }

        public List<string>? Names { get; init; }
    }
}
