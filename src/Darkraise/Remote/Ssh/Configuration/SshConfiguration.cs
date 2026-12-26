using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>
/// The user's and the system's <c>ssh_config</c> files, read as OpenSSH reads them. It says what they hold for a host and
/// connects nowhere.
/// </summary>
/// <remarks>
/// <para>
/// The files are read again for each host, so a change to them counts at once. One object serves the whole application, from any
/// thread.
/// </para>
/// <para>
/// The first value of an option wins: that of the query, then the user's file, then the system's. <c>Host</c>, <c>Match</c>,
/// <c>Include</c>, the tokens and <c>CanonicalizeHostname</c>, which asks DNS, mean what they mean to OpenSSH. No command of a
/// file is ever run: a block whose <c>Match exec</c> would decide is left out and reported in
/// <see cref="SshHostConfiguration.NotApplied"/>.
/// </para>
/// <para>
/// A file is the user's when it is read as the user's, or when a file of the user includes it. It is the system's when it is
/// read as the system's, or when a file of the system includes it. That goes for every depth, and a file that both include is
/// the user's one time and the system's the other. Where a file lies, who owns it and what a link leads to make no difference.
/// Whose a file is decides where a relative <c>Include</c> in it starts, whether one may begin with a <c>~</c>, and, for an
/// <c>SshHostResolver</c>, whether a line may allow an algorithm that <c>SshAlgorithms.Legacy</c> alone holds or an RSA key below
/// 2,048 bits: only one of the user's may.
/// </para>
/// <para>
/// A default file, or one that an <c>Include</c> names, is refused when other users can write to it. On Linux and macOS that is
/// told by its permissions alone, because .NET cannot read who owns it.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshConfiguration
{
    private readonly string? _userFile;
    private readonly string? _systemFile;

    /// <summary>
    /// Takes the user's file, <see cref="DefaultUserFile"/>, and then the system's, <see cref="DefaultSystemFile"/>. One that
    /// does not exist is empty.
    /// </summary>
    public SshConfiguration() { }

    /// <summary>Takes a file in place of the user's, as <c>ssh -F</c> does.</summary>
    /// <param name="userFile">
    /// The path of the file, which has to exist when a host is evaluated. It counts as the user's, wherever it lies. An
    /// <c>Include</c> in it means what it means in the user's own file, so a relative one starts in <c>~/.ssh</c>. Who can write
    /// to it is not checked, so name only a file that nobody else can change.
    /// </param>
    /// <param name="systemFile">
    /// The path of a file that is read after it in place of the system's, or null for none. It has to exist too. It counts as
    /// the system's, wherever it lies. A relative <c>Include</c> in it starts in its own folder. Who can write to it is not
    /// checked, so name only a file that nobody else can change.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="userFile"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="userFile"/> or <paramref name="systemFile"/> is empty or no path.
    /// </exception>
    public SshConfiguration(string userFile, string? systemFile = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(userFile);
        _userFile = Path.GetFullPath(userFile);
        _systemFile = systemFile is null ? null : Path.GetFullPath(systemFile);
    }

    /// <summary>
    /// The file OpenSSH reads for the current user: <c>.ssh/config</c> in the home directory, on Windows in the folder of the
    /// user's profile.
    /// </summary>
    /// <exception cref="InvalidOperationException">The current user has no home directory.</exception>
    public static string DefaultUserFile =>
        ConfigurationMachine.Current.UserFile
        ?? throw new InvalidOperationException("The current user has no home directory to keep an ssh_config file in.");

    /// <summary>
    /// The file OpenSSH reads for every user: <c>/etc/ssh/ssh_config</c>, on Windows <c>%ProgramData%\ssh\ssh_config</c>.
    /// </summary>
    public static string DefaultSystemFile => ConfigurationMachine.Current.SystemFile;

    /// <summary>What the files may ask of this side. The default is <see cref="RemoteLimits.Default"/>.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RemoteLimits Limits
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Limits));
            field = value;
        }
    } = RemoteLimits.Default;

    /// <summary>The logger that is told of each file that is read, or null for none. It must not block.</summary>
    public ISimpleLogger? Logger { get; init; }

    // What the evaluation takes from the machine. A test passes its own.
    internal ConfigurationMachine Machine { get; init; } = ConfigurationMachine.Current;

    /// <summary>Reads the files for a host.</summary>
    /// <remarks>
    /// Nothing here is applied, and nothing is refused because it is not: a <c>ProxyJump</c> or a <c>HostKeyAlias</c> stands in
    /// <see cref="SshHostConfiguration.Directives"/> like any other line, and a <c>ProxyCommand</c> in
    /// <see cref="SshHostConfiguration.NotApplied"/>. <c>SshHostResolver</c> makes the options of a connection from it and stops
    /// where a line must not be passed over. Whoever connects with the answer itself looks first for lines of
    /// <see cref="SshHostConfiguration.NotApplied"/> whose <see cref="SshUnappliedDirective.IsSecurityRelevant"/> is true.
    /// </remarks>
    /// <param name="query">The host, and what a command line of <c>ssh</c> would say of it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What is in effect for the host. The work is done on the thread pool.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="SshConfigurationException">
    /// A file could not be read, others can write to it, or it holds something that OpenSSH refuses too: a malformed line, a
    /// value that is none, or more than <see cref="Limits"/> allows. It is thrown too when <c>CanonicalizeFallbackLocal no</c>
    /// is in effect and the host was not found.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SshHostConfiguration> EvaluateAsync(SshConfigurationQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ConfigurationMachine.WaitAsync(
            Task.Run(() => EvaluateHereAsync(query, cancellationToken), cancellationToken),
            cancellationToken
        );
    }

    // On the caller's thread. It stays there when the machine's streams and lookups complete at once.
    internal async Task<SshHostConfiguration> EvaluateHereAsync(SshConfigurationQuery query, CancellationToken cancellationToken)
    {
        var state = new ConfigurationState(query, Machine, Limits);
        bool wantsFinalPass = await ReadAsync(state, isFinalPass: false, cancellationToken).ConfigureAwait(false);
        state.Settle(await ConfigurationCanonicalizer.FindNameAsync(state, cancellationToken).ConfigureAwait(false));
        if (wantsFinalPass || ConfigurationCanonicalizer.IsOn(state))
        {
            await ReadAsync(state, isFinalPass: true, cancellationToken).ConfigureAwait(false);
        }

        return state.Build();
    }

    private async Task<bool> ReadAsync(ConfigurationState state, bool isFinalPass, CancellationToken cancellationToken)
    {
        var reader = new ConfigurationReader(state, isFinalPass, Logger);
        foreach (ConfigurationFile file in ListFiles())
        {
            await reader.ReadAsync(file, cancellationToken).ConfigureAwait(false);
        }

        return reader.WantsFinalPass;
    }

    // A file that the application names is its own business. The others are checked before they are read.
    private IEnumerable<ConfigurationFile> ListFiles()
    {
        if ((_userFile ?? Machine.UserFile) is { } user)
        {
            bool isNamed = _userFile is not null;
            yield return new ConfigurationFile(user, IsUserFile: true, Machine.UserDirectory, IsGuarded: !isNamed, isNamed);
        }

        if (_userFile is null)
        {
            yield return new ConfigurationFile(
                Machine.SystemFile,
                false,
                Machine.SystemDirectory,
                IsGuarded: true,
                IsNamed: false
            );
        }
        else if (_systemFile is not null)
        {
            yield return new ConfigurationFile(
                _systemFile,
                IsUserFile: false,
                Machine.DirectoryOf(_systemFile),
                IsGuarded: false,
                IsNamed: true
            );
        }
    }
}
