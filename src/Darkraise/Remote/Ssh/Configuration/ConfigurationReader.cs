using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Unicode;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Configuration;

// A file of a configuration, and how it is read. IsUserFile: whether it is the user's, or included by it. Directory: where its
// relative Includes start, null when the user has no home directory. IsGuarded: whether it is refused when others can write to
// it. IsNamed: whether the application named it, so that it has to exist. IncludedBy: the line that named it, null for the first
// file.
[Experimental("DRREMOTE001")]
internal sealed record ConfigurationFile(
    string Path,
    bool IsUserFile,
    string? Directory,
    bool IsGuarded,
    bool IsNamed,
    SshDirective? IncludedBy = null
);

// Reads the files once, from the top, and puts the lines that hold for the host into effect. It is one pass and one use.
[Experimental("DRREMOTE001")]
internal sealed class ConfigurationReader(ConfigurationState state, bool isFinalPass, ISimpleLogger? logger)
{
    private const int ChunkSize = 16 * 1024;

    // What the pass has read so far. A file that is read twice counts twice.
    private long _length;
    private int _files;

    // Whether a Match has asked for the second pass, wherever it stands.
    public bool WantsFinalPass { get; private set; }

    public Task ReadAsync(ConfigurationFile file, CancellationToken cancellationToken) =>
        ReadAsync(file, isActive: true, depth: 0, cancellationToken);

    // A file starts in the state of the block its Include stands in. In a block that does not hold, no block of the file does.
    private async Task ReadAsync(ConfigurationFile file, bool isActive, int depth, CancellationToken cancellationToken)
    {
        using WireBuffer? content = await LoadAsync(file, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            return;
        }

        bool isInEffect = isActive;
        int number = 0;
        ReadOnlyMemory<byte> rest = content.Memory;
        if (rest.Span.StartsWith("\uFEFF"u8))
        {
            rest = rest["\uFEFF"u8.Length..];
        }

        while (!rest.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            number++;
            int end = rest.Span.IndexOf((byte)'\n');
            ReadOnlyMemory<byte> line = end < 0 ? rest : rest[..end];
            rest = end < 0 ? default : rest[(end + 1)..];
            if (!TryReadLine(file, number, line.Span, isInEffect, out ConfigurationKeyword? keyword, out SshDirective? directive))
            {
                continue;
            }

            switch (keyword.Name)
            {
                case "Host":
                    isInEffect = isActive && MatchesHost(directive);
                    break;
                case "Match":
                    isInEffect = MatchesAll(directive, isActive) && isActive;
                    break;
                case "Include":
                    await IncludeAsync(file, directive, isInEffect, depth, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    state.Apply(keyword, directive);
                    break;
            }
        }
    }

    // False for a line that says nothing, and for one of a block that does not hold. The three keywords that shape the reading
    // are read wherever they stand, as a malformed one leaves open what the lines behind it belong to.
    private bool TryReadLine(
        ConfigurationFile file,
        int number,
        ReadOnlySpan<byte> line,
        bool isInEffect,
        [NotNullWhen(true)] out ConfigurationKeyword? keyword,
        [NotNullWhen(true)] out SshDirective? directive
    )
    {
        keyword = null;
        directive = null;
        if (line.Length > state.Limits.MaxConfigurationLineLength)
        {
            throw ConfigurationText.Fail(
                file.Path,
                number,
                Exceeds(
                    nameof(RemoteLimits.MaxConfigurationLineLength),
                    state.Limits.MaxConfigurationLineLength,
                    "the line is longer"
                )
            );
        }

        string text = Encoding.UTF8.GetString(line);
        if (!ConfigurationLine.TryRead(text, out string written, out string rest))
        {
            return false;
        }

        if (written.Length == 0)
        {
            throw ConfigurationText.Fail(file.Path, number, "the line does not start with a keyword.");
        }

        ConfigurationKeyword found = ConfigurationKeywords.Find(written);
        if (!isInEffect && found.Name is not ("Host" or "Match" or "Include"))
        {
            return false;
        }

        if (!Utf8.IsValid(line) || text.Contains('\0'))
        {
            throw ConfigurationText.Fail(file.Path, number, "the line is not text in UTF-8.");
        }

        IReadOnlyList<string>? arguments = ConfigurationLine.ReadArguments(found, rest);
        if (found.Group == ConfigurationGroup.Unknown)
        {
            // Nobody knows how such an option quotes.
            arguments ??= [rest];
        }

        string? fault =
            arguments is null ? "a quote has no end."
            : arguments.Count < found.Least ? $"{found.Name} is missing an argument."
            : found.Most > 0 && arguments.Count > found.Most ? $"{found.Name} has an argument too many."
            : found.IsApplied && found.Name != "Match" && arguments.Contains("") ? $"{found.Name} has an empty argument."
            : null;
        if (fault is not null)
        {
            throw ConfigurationText.Fail(file.Path, number, fault);
        }

        keyword = found;
        directive = new SshDirective(found.Name, arguments!, file.Path, number) { IsFromUserFile = file.IsUserFile };
        return true;
    }

    // The first pass compares the host that was asked for, the second one the host in effect.
    private bool MatchesHost(SshDirective directive)
    {
        string host = isFinalPass ? state.HostName : state.Query.Host;
        bool isMatch = false;
        foreach (string argument in directive.Arguments)
        {
            bool isNegated = argument.StartsWith('!');
            if (RemotePattern.Matches(host, isNegated ? argument.AsSpan(1) : argument, ignoreCase: false))
            {
                if (isNegated)
                {
                    return false;
                }

                isMatch = true;
            }
        }

        return isMatch;
    }

    private bool MatchesAll(SshDirective directive, bool isActive)
    {
        ConfigurationMatch match = ConfigurationMatch.Read(state, directive, isFinalPass);
        WantsFinalPass |= match.WantsFinalPass;
        if (isActive && match.Reason is not null)
        {
            state.Leave(directive, match.Reason);
        }

        return match.IsMatch;
    }

    private async Task IncludeAsync(
        ConfigurationFile file,
        SshDirective directive,
        bool isInEffect,
        int depth,
        CancellationToken cancellationToken
    )
    {
        foreach (string argument in directive.Arguments)
        {
            string? path = state.ReplaceInclude(directive, argument, file.IsUserFile, out string? reason);
            if (path is null && reason is null)
            {
                throw ConfigurationText.Fail(directive, "only a file of the user can include one by a ~.");
            }

            if (path is not null && !state.Machine.IsAbsolute(path))
            {
                reason = "the user has no home directory.";
                path = file.Directory is null ? null : state.Machine.Join(file.Directory, path);
            }

            if (path is null)
            {
                if (isInEffect)
                {
                    state.Leave(directive, ConfigurationState.Failed(reason!));
                }

                continue;
            }

            foreach (string found in Find(directive, path, cancellationToken))
            {
                if (depth == state.Limits.MaxConfigurationDepth)
                {
                    throw ConfigurationText.Fail(
                        directive,
                        Exceeds(nameof(RemoteLimits.MaxConfigurationDepth), depth, "the files include each other deeper")
                    );
                }

                ConfigurationFile included = file with
                {
                    Path = found,
                    IsGuarded = true,
                    IsNamed = false,
                    IncludedBy = directive,
                };
                await ReadAsync(included, isInEffect, depth + 1, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private IReadOnlyList<string> Find(SshDirective directive, string path, CancellationToken cancellationToken)
    {
        int most = state.Limits.MaxConfigurationFiles;
        IReadOnlyList<string> found;
        try
        {
            found = ConfigurationGlob.Find(path, state, directive, cancellationToken);
        }
        catch (Exception error) when (IsFailure(error))
        {
            throw ConfigurationText.Fail(directive, "a directory of its path could not be read.", error);
        }

        return found.Count <= most
            ? found
            : throw ConfigurationText.Fail(
                directive,
                Exceeds(nameof(RemoteLimits.MaxConfigurationFiles), most, "the line names more files")
            );
    }

    // What a file holds, null when there is none. The caller disposes it.
    private async Task<WireBuffer?> LoadAsync(ConfigurationFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            Stream? stream = state.Machine.OpenFile(file.Path, file.IsGuarded);
            if (stream is null)
            {
                if (file.IsNamed)
                {
                    throw new SshConfigurationException($"{ConfigurationText.Show(file.Path)}: there is no such file.", []);
                }

                return null;
            }

            await using (stream.ConfigureAwait(false))
            {
                _files++;
                if (_files > state.Limits.MaxConfigurationFiles)
                {
                    throw Exceeded(file, nameof(RemoteLimits.MaxConfigurationFiles), state.Limits.MaxConfigurationFiles);
                }

                RemoteDiagnostics.Log(
                    logger,
                    LogLevel.Debug,
                    $"Reading {ConfigurationText.Show(file.Path)} for {RemoteText.EscapeShort(state.Query.Host)}."
                );
                return await LoadAsync(file, stream, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (IsFailure(error))
        {
            string place = file.IncludedBy is { } line ? $"{ConfigurationText.At(line.File, line.Line)}: " : "";
            throw new SshConfigurationException(
                $"{place}{ConfigurationText.Show(file.Path)} could not be read ({error.GetType().Name}).",
                [],
                error
            );
        }
    }

    private async Task<WireBuffer> LoadAsync(ConfigurationFile file, Stream stream, CancellationToken cancellationToken)
    {
        var content = new WireBuffer(ChunkSize);
        byte[] chunk = RemoteBuffers.Rent(ChunkSize);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(0, ChunkSize), cancellationToken).ConfigureAwait(false)) > 0)
            {
                _length += read;
                if (_length > state.Limits.MaxConfigurationLength)
                {
                    throw Exceeded(file, nameof(RemoteLimits.MaxConfigurationLength), state.Limits.MaxConfigurationLength);
                }

                content.WriteBytes(chunk.AsSpan(0, read));
            }

            return content;
        }
        catch
        {
            content.Dispose();
            throw;
        }
        finally
        {
            // A SetEnv may hold a secret.
            RemoteBuffers.Return(chunk, clear: true);
        }
    }

    // What the file system, or the look at the rights of a file, may throw. A limit is none of these.
    private static bool IsFailure(Exception error) =>
        error
            is (IOException and not RemoteException)
                or UnauthorizedAccessException
                or SecurityException
                or NotSupportedException
                or InvalidOperationException;

    private static SshConfigurationException Exceeded(ConfigurationFile file, string limit, int value) =>
        new($"{ConfigurationText.Show(file.Path)}: {Exceeds(limit, value, "the files for this host come to more")}", []);

    private static string Exceeds(string limit, int value, string what) =>
        string.Create(CultureInfo.InvariantCulture, $"{limit} is {value}; {what}.");
}
