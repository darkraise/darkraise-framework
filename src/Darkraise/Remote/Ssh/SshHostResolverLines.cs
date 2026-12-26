using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Ssh;

// The lines in effect for one host of a chain, as the parts of the resolver read them. The evaluation has checked only what it
// needs itself, so a part refuses a value that is none, as ssh does, and reports a line that it cannot apply.
[Experimental("DRREMOTE001")]
internal sealed class SshHostResolverLines(
    SshHostConfiguration configuration,
    ConfigurationMachine machine,
    RemoteLimits limits,
    bool isJumpHost
)
{
    private readonly List<SshUnappliedDirective> _notApplied = [.. configuration.NotApplied];
    private readonly List<string> _warnings = [];

    public SshHostConfiguration Configuration { get; } = configuration;

    public ConfigurationMachine Machine { get; } = machine;

    public RemoteLimits Limits { get; } = limits;

    // Whether the host is on the way to another one: then nothing runs on it, and it has no forwards.
    public bool IsJumpHost { get; } = isJumpHost;

    // Those of the evaluation, and those reported here.
    public IReadOnlyList<SshUnappliedDirective> NotApplied => _notApplied;

    // What is to be logged of lines that name what only an old server needs, once nothing stops the resolver any more. A text
    // names its line and not the host, so a line that holds for several hosts of a chain has the same text for each.
    public IReadOnlyList<string> Warnings => _warnings;

    public SshDirective? Find(string keyword) => FindAll(keyword).FirstOrDefault();

    public IEnumerable<SshDirective> FindAll(string keyword) => Configuration.Directives.Where(one => one.Keyword == keyword);

    // Whether the files have the option with something in it that stands for nothing here.
    public bool IsMissing(string keyword) => Configuration.NotApplied.Any(one => one.Directive.Keyword == keyword);

    public bool ReadFlag(string keyword, bool otherwise)
    {
        if (Find(keyword) is not { } directive)
        {
            return otherwise;
        }

        return ConfigurationValues.TryReadFlag(directive.Arguments[0], out bool flag) ? flag : throw Refuse(directive);
    }

    // The one of these words that the option has, as it is written here, or null without the option.
    public string? ReadWord(string keyword, params ReadOnlySpan<string> words)
    {
        if (Find(keyword) is not { } directive)
        {
            return null;
        }

        foreach (string word in words)
        {
            if (ConfigurationValues.IsWord(directive.Arguments[0], word))
            {
                return word;
            }
        }

        throw Refuse(directive);
    }

    public int? ReadCount(string keyword)
    {
        if (Find(keyword) is not { } directive)
        {
            return null;
        }

        return ConfigurationCheck.TryReadCount(directive.Arguments[0], out int count) ? count : throw Refuse(directive);
    }

    public TimeSpan? ReadTime(string keyword)
    {
        if (Find(keyword) is not { } directive)
        {
            return null;
        }

        return ConfigurationValues.TryReadTime(directive.Arguments[0], out TimeSpan time) ? time : throw Refuse(directive);
    }

    // The group of the option says whether the resolver may go on without the line, unless the module is only stricter than the
    // line asks for.
    public void Report(SshDirective directive, string reason, bool isStricter = false) =>
        _notApplied.Add(
            new SshUnappliedDirective(directive, reason)
            {
                Host = Configuration.OriginalHost,
                IsSecurityRelevant = !isStricter && ConfigurationKeywords.Find(directive.Keyword).IsSecurityRelevant,
            }
        );

    public void Warn(SshDirective directive, string what) =>
        _warnings.Add($"{ConfigurationText.At(directive.File, directive.Line)}: {directive.Keyword} {what}");

    // Makes something of a value that a type of the module holds to its own rules, and a path to those of the system.
    public static T Require<T>(SshDirective directive, Func<T> make)
    {
        try
        {
            return make();
        }
        catch (Exception error)
            when (error is ArgumentException or NotSupportedException or (IOException and not RemoteException))
        {
            throw Refuse(directive, error);
        }
    }

    public static SshConfigurationException Refuse(SshDirective directive, Exception? innerException = null) =>
        ConfigurationText.Fail(
            directive,
            $"{RemoteText.EscapeShort(string.Join(' ', directive.Arguments))} is not a value of {directive.Keyword}.",
            innerException
        );
}
