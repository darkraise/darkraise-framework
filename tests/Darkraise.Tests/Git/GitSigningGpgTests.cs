using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Signing;

namespace Darkraise.Tests.Git;

// Git for Windows ships gpg; another git may not, so these tests skip when git's shell cannot run it.
public sealed class GpgFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> SkipReason = new(() =>
    {
        using var environment = new GitTestEnvironment();
        // Without a /run/user directory (macOS) gpg-agent puts its sockets in the gpg home, and a Unix socket path
        // is limited to 104 bytes there; the test home under a long $TMPDIR can be deeper than that.
        var socket = Path.Combine(environment.Home, ".gnupg", "S.gpg-agent.browser");
        if (!OperatingSystem.IsWindows() && Encoding.UTF8.GetByteCount(socket) > 100)
            return "The test home is too deep for a gpg-agent socket path.";
        try
        {
            var version = environment
                .GitAsync(environment.Root, "-c", "alias.darkraise-gpg=!gpg --version", "darkraise-gpg")
                .GetAwaiter()
                .GetResult();
            if (!version.StartsWith("gpg (GnuPG)", StringComparison.Ordinal))
                return "gpg is not available to git.";
        }
        catch (InvalidOperationException)
        {
            return "gpg is not available to git.";
        }
        return GitSigningGpgTests.ProbeKeyGeneration(environment);
    });

    public GpgFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (SkipReason.Value is { } reason)
            Skip = reason;
    }
}

// The isolated runner fixes HOME but passes GNUPGHOME through, and gpg prefers GNUPGHOME, so every gpg and gpgconf
// call here sets GNUPGHOME="$HOME/.gnupg" itself, and git signs and verifies through a gpg.program wrapper that does
// the same. The owner's keyring and gpg-agent are never touched; Dispose stops the agent this test started.
public sealed class GitSigningGpgTests : IDisposable
{
    private const string Isolated = "GNUPGHOME=\"$HOME/.gnupg\" ";
    private static readonly TimeSpan AgentExitLimit = TimeSpan.FromSeconds(5);

    private readonly GitTestEnvironment _environment = new();

    // Runs one gpg-suite command through git's shell, so it is the gpg git itself would run.
    private Task<string> GpgAsync(string repository, string command) => GpgAsync(_environment, repository, command);

    private static Task<string> GpgAsync(GitTestEnvironment environment, string repository, string command) =>
        environment.GitAsync(repository, "-c", "alias.darkraise-gpg=!" + Isolated + command, "darkraise-gpg");

    private static string KeyGeneration(string userId) =>
        $"gpg --batch --pinentry-mode loopback --passphrase '' --quick-generate-key '{userId}' ed25519 sign never";

    // gpg 2.4 turns on keyboxd for a new home unless common.conf already exists, and keyboxd does not start
    // under the test home on Windows; an empty common.conf keeps the plain keyring file.
    private static void PrepareHome(string home)
    {
        var gnupg = Path.Combine(home, ".gnupg");
        Directory.CreateDirectory(gnupg);
        File.WriteAllText(Path.Combine(gnupg, "common.conf"), "");
    }

    // A gpg that prints its version can still be unable to start gpg-agent (a hosted Windows image fails every key
    // generation with "No agent running"), so the probe generates a key the way the tests do.
    internal static string? ProbeKeyGeneration(GitTestEnvironment environment)
    {
        PrepareHome(environment.Home);
        string? reason = null;
        CleanUp(
            () =>
            {
                try
                {
                    GpgAsync(environment, environment.Root, KeyGeneration("Probe <probe@darkraise.invalid>"))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (InvalidOperationException exception)
                {
                    reason = "gpg cannot generate a key here: " + exception.Message.Trim().Split('\n')[^1];
                }
                GpgAsync(environment, environment.Root, "gpgconf --kill all").GetAwaiter().GetResult();
                WaitForAgentToExit(environment.Home);
            },
            () => { }
        );
        return reason;
    }

    private const string UserId = "Nguyễn Văn Bình <binh@darkraise.invalid>";

    private async Task<(string Repository, RepositoryLayout Layout, string Sha, string Fingerprint)> CreateSignedCommitAsync()
    {
        PrepareHome(_environment.Home);
        var wrapper = Path.Combine(_environment.Home, "gpg-isolated");
        GitTestEnvironment.WriteExecutableScript(wrapper, "#!/bin/sh\n" + Isolated + "exec gpg \"$@\"\n");
        var repository = await _environment.InitRepositoryAsync("repo");
        await GpgAsync(repository, KeyGeneration(UserId));
        var listing = await GpgAsync(repository, "gpg --batch --with-colons --list-secret-keys");
        var fingerprint = listing.Split('\n').First(line => line.StartsWith("fpr:", StringComparison.Ordinal)).Split(':')[9];
        await _environment.GitAsync(repository, "config", "gpg.program", wrapper);
        await _environment.GitAsync(repository, "config", "user.signingkey", fingerprint);
        var sha = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "signed", "-S");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, sha, fingerprint);
    }

    [GpgFact]
    public async Task A_gpg_signature_reports_a_non_ascii_user_id_intact()
    {
        var (_, layout, sha, fingerprint) = await CreateSignedCommitAsync();

        var signature = (await GitSigning.ReadAsync(_environment.Runner, layout, [sha]))[sha];

        Assert.Equal(new CommitSignature(sha, SignatureStatus.Good, UserId, fingerprint[^16..]), signature);
    }

    [GpgFact]
    public async Task A_signature_whose_key_is_gone_cannot_be_checked()
    {
        var (repository, layout, sha, fingerprint) = await CreateSignedCommitAsync();
        Assert.Equal(SignatureStatus.Good, (await GitSigning.ReadAsync(_environment.Runner, layout, [sha]))[sha].Status);

        await GpgAsync(repository, $"gpg --batch --yes --delete-secret-and-public-key {fingerprint}");

        Assert.Equal(SignatureStatus.CannotCheck, (await GitSigning.ReadAsync(_environment.Runner, layout, [sha]))[sha].Status);
    }

    public void Dispose() =>
        CleanUp(
            () =>
            {
                GpgAsync(_environment.Root, "gpgconf --kill all").GetAwaiter().GetResult();
                WaitForAgentToExit(_environment.Home);
            },
            _environment.Dispose
        );

    internal static void CleanUp(Action stopAgent, Action disposeEnvironment)
    {
        Exception? stopFailure = null;
        try
        {
            stopAgent();
        }
        catch (InvalidOperationException exception) when (exception is not ObjectDisposedException)
        {
            // The command failed, which includes gpg being absent; either way there is no agent left to wait for.
        }
        catch (Exception exception)
        {
            stopFailure = exception;
        }

        Exception? disposeFailure = null;
        try
        {
            disposeEnvironment();
        }
        catch (Exception exception)
        {
            disposeFailure = exception;
        }

        if (stopFailure is not null && disposeFailure is not null)
            throw new AggregateException(stopFailure, disposeFailure);
        var kept = stopFailure ?? disposeFailure;
        if (kept is not null)
            ExceptionDispatchInfo.Capture(kept).Throw();
    }

    // The agent may still hold its socket when gpgconf --kill returns, and a held socket blocks the delete.
    private static void WaitForAgentToExit(string home)
    {
        var socket = Path.Combine(home, ".gnupg", "S.gpg-agent");
        var deadline = Stopwatch.StartNew();
        while (File.Exists(socket) && deadline.Elapsed < AgentExitLimit)
            Thread.Sleep(50);
        if (File.Exists(socket))
            throw new TimeoutException($"The gpg agent socket {socket} still existed after {AgentExitLimit}.");
    }
}

public sealed class GitSigningGpgCleanUpTests
{
    [Fact]
    public void A_failed_stop_command_still_disposes_the_environment_and_throws_nothing()
    {
        var disposed = false;

        GitSigningGpgTests.CleanUp(() => throw new InvalidOperationException("gpgconf failed"), () => disposed = true);

        Assert.True(disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stop_failure_is_rethrown_after_disposing(bool timedOut)
    {
        Exception stop = timedOut ? new TimeoutException("agent") : new IOException("gpgconf");
        var disposed = false;

        var thrown = Assert.ThrowsAny<Exception>(() => GitSigningGpgTests.CleanUp(() => throw stop, () => disposed = true));

        Assert.Same(stop, thrown);
        Assert.True(disposed);
    }

    [Fact]
    public void A_disposed_object_in_the_stop_step_is_rethrown_after_disposing()
    {
        var stop = new ObjectDisposedException("environment");
        var disposed = false;

        var thrown = Assert.Throws<ObjectDisposedException>(() =>
            GitSigningGpgTests.CleanUp(() => throw stop, () => disposed = true)
        );

        Assert.Same(stop, thrown);
        Assert.True(disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stop_failure_and_a_dispose_failure_are_both_kept(bool timedOut)
    {
        Exception stop = timedOut ? new TimeoutException("agent") : new IOException("gpgconf");
        var dispose = new IOException("delete");

        var thrown = Assert.Throws<AggregateException>(() => GitSigningGpgTests.CleanUp(() => throw stop, () => throw dispose));

        Assert.Equal(new Exception[] { stop, dispose }, thrown.InnerExceptions);
    }

    [Fact]
    public void A_dispose_failure_alone_propagates()
    {
        var dispose = new IOException("delete");

        var thrown = Assert.Throws<IOException>(() => GitSigningGpgTests.CleanUp(() => { }, () => throw dispose));

        Assert.Same(dispose, thrown);
    }
}
