using System.Text;
using Darkraise.Git.Config;
using Darkraise.Text.Ini;

namespace Darkraise.Git;

/// <summary>
/// Represents a Git configuration file and provides access to its contents.
/// </summary>
public class GitConfigFile
{
    private readonly IniFile _iniFile;

    // git's own reading of the same text: comments, quoting and repeated keys. Lazy, so content git would reject
    // fails only the members that need it, never construction.
    private readonly Lazy<GitConfigSnapshot> _values;

    private static readonly IniScheme Scheme = new IniSchemeBuilder()
        .SectionStartBy("[")
        .SectionEndBy("]")
        .SectionValueStartBy("\"")
        .SectionValueEndBy("\"")
        .HasPropertyAssignment("=")
        .WriteIndentation(true)
        .IndentBy('	')
        .IndentMultiplyBy(1)
        .CommentStartBy(";")
        .AllowBlankLines(false)
        .Build();

    /// <summary>
    /// Creates a new GitConfigFile from an IniFile.
    /// </summary>
    public GitConfigFile(IniFile iniFile)
    {
        _iniFile = iniFile ?? throw new ArgumentNullException(nameof(iniFile));
        _values = new Lazy<GitConfigSnapshot>(() => FromIni(iniFile));
    }

    private GitConfigFile(IniFile iniFile, string text)
    {
        _iniFile = iniFile;
        _values = new Lazy<GitConfigSnapshot>(() => new GitConfigSnapshot(GitConfigText.Parse(text)));
    }

    /// <summary>
    /// Creates a new GitConfigFile by parsing the specified file.
    /// </summary>
    /// <param name="configFilePath">Path to the git config file.</param>
    public GitConfigFile(string configFilePath)
    {
        if (string.IsNullOrEmpty(configFilePath))
            throw new ArgumentNullException(nameof(configFilePath));

        if (!File.Exists(configFilePath))
            throw new FileNotFoundException("Git config file not found.", configFilePath);

        var text = File.ReadAllText(configFilePath, Encoding.UTF8);
        _iniFile = new IniParser(Scheme).Parse(text);
        _values = new Lazy<GitConfigSnapshot>(() => new GitConfigSnapshot(GitConfigText.Parse(text)));
    }

    /// <summary>
    /// Parses git config content from a string.
    /// </summary>
    public static GitConfigFile Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new GitConfigFile(new IniParser(Scheme).Parse(content), content);
    }

    /// <summary>
    /// Loads a git config file from the specified path.
    /// </summary>
    public static GitConfigFile Load(string filePath) => new(filePath);

    /// <summary>
    /// Gets the underlying INI file data.
    /// </summary>
    public IniFile IniFile => _iniFile;

    /// <summary>
    /// The last value of <paramref name="key"/> ("section.name" or "section.subsection.name"), read with git's own
    /// rules: <c>#</c> and <c>;</c> comments, quotes and escapes, a name without <c>=</c> as "true". Section and name
    /// match case-insensitively, the subsection exactly. Throws <see cref="FormatException"/> for content git rejects.
    /// </summary>
    public string? Get(string key) => _values.Value.Get(key);

    /// <summary>Every value of a repeated <paramref name="key"/> in file order, read as <see cref="Get"/> reads.</summary>
    public IReadOnlyList<string> GetAll(string key) => _values.Value.GetAll(key);

    /// <summary>The last value of <paramref name="key"/> as git's boolean spellings read it; null when missing or not a boolean.</summary>
    public bool? GetBool(string key) => _values.Value.GetBool(key);

    private static GitConfigSnapshot FromIni(IniFile iniFile)
    {
        var entries = new List<GitConfigEntry>();
        foreach (var section in iniFile.Sections)
        {
            var prefix = string.IsNullOrEmpty(section.SectionValue)
                ? section.SectionName.ToLowerInvariant()
                : $"{section.SectionName.ToLowerInvariant()}.{section.SectionValue}";
            foreach (var property in section.Properties)
                entries.Add(
                    new GitConfigEntry(
                        $"{prefix}.{property.Key.ToLowerInvariant()}",
                        property.Value ?? "true",
                        GitConfigScope.Local,
                        null
                    )
                );
        }
        return new GitConfigSnapshot(entries);
    }

    /// <summary>
    /// Gets the core configuration section.
    /// </summary>
    public IniPropertyCollection? Core => _iniFile.Sections[GitConsts.Section.Core]?.Properties;

    /// <summary>
    /// Gets the user configuration section.
    /// </summary>
    public IniPropertyCollection? User => _iniFile.Sections[GitConsts.Section.User]?.Properties;

    /// <summary>
    /// Gets all remote configurations.
    /// </summary>
    public IEnumerable<GitRemoteConfig> Remotes =>
        _iniFile
            .Sections.Where(s => s.SectionName == GitConsts.Section.Remote)
            .Select(s => new GitRemoteConfig(s.SectionValue ?? "", s));

    /// <summary>
    /// Gets all branch configurations.
    /// </summary>
    public IEnumerable<GitBranchConfig> Branches =>
        _iniFile
            .Sections.Where(s => s.SectionName == GitConsts.Section.Branch)
            .Select(s => new GitBranchConfig(s.SectionValue ?? "", s));

    /// <summary>
    /// Gets a remote configuration by name.
    /// </summary>
    /// <param name="name">The remote name (e.g., "origin").</param>
    public GitRemoteConfig? GetRemote(string name)
    {
        var section = _iniFile.Sections[GitConsts.Section.Remote, name];
        return section != null ? new GitRemoteConfig(name, section) : null;
    }

    /// <summary>
    /// Gets a branch configuration by name.
    /// </summary>
    /// <param name="name">The branch name.</param>
    public GitBranchConfig? GetBranch(string name)
    {
        var section = _iniFile.Sections[GitConsts.Section.Branch, name];
        return section != null ? new GitBranchConfig(name, section) : null;
    }

    /// <summary>
    /// Gets the repository format version.
    /// </summary>
    public int? RepositoryFormatVersion
    {
        get
        {
            var value = Core?[GitConsts.Property.RepositoryFormatVersion];
            return int.TryParse(value, out var version) ? version : null;
        }
    }

    /// <summary>
    /// Gets whether this is a bare repository.
    /// </summary>
    public bool IsBare
    {
        get
        {
            var value = Core?[GitConsts.Property.Bare];
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Gets the configured user name.
    /// </summary>
    public string? UserName => User?[GitConsts.Property.Name];

    /// <summary>
    /// Gets the configured user email.
    /// </summary>
    public string? UserEmail => User?[GitConsts.Property.Email];
}

/// <summary>
/// Represents a Git remote configuration.
/// </summary>
public sealed class GitRemoteConfig
{
    private readonly IniSection _section;

    internal GitRemoteConfig(string name, IniSection section)
    {
        Name = name;
        _section = section;
    }

    /// <summary>
    /// Gets the remote name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the remote URL.
    /// </summary>
    public string? Url => _section.Properties[GitConsts.Property.Url];

    /// <summary>
    /// Gets the fetch refspec.
    /// </summary>
    public string? Fetch => _section.Properties[GitConsts.Property.Fetch];

    /// <summary>
    /// Gets the push URL (or falls back to URL if not specified).
    /// </summary>
    public string? PushUrl => _section.Properties[GitConsts.Property.Push] ?? Url;

    /// <summary>
    /// Gets all properties for this remote.
    /// </summary>
    public IniPropertyCollection Properties => _section.Properties;
}

/// <summary>
/// Represents a Git branch configuration.
/// </summary>
public sealed class GitBranchConfig
{
    private readonly IniSection _section;

    internal GitBranchConfig(string name, IniSection section)
    {
        Name = name;
        _section = section;
    }

    /// <summary>
    /// Gets the branch name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the remote this branch tracks.
    /// </summary>
    public string? Remote => _section.Properties[GitConsts.Property.RemoteRef];

    /// <summary>
    /// Gets the merge reference.
    /// </summary>
    public string? Merge => _section.Properties[GitConsts.Property.Merge];

    /// <summary>
    /// Gets the upstream branch reference (e.g., "refs/heads/main").
    /// </summary>
    public string? Upstream => Merge;

    /// <summary>
    /// Gets all properties for this branch.
    /// </summary>
    public IniPropertyCollection Properties => _section.Properties;
}
