using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// The steps that SftpServerProcessTests takes with OpenSSH's server, taken with the scripted one: as it is, with each habit that
// other servers have, and as a server from before there were extensions.
internal sealed class SftpHabitsTests : IDisposable
{
    private readonly SftpTreeFolderForTests _local = new();

    // None among them, which is OpenSSH's server.
    internal static TheoryData<SftpServerHabits> Habits => [.. Enum.GetValues<SftpServerHabits>()];

    public void Dispose() => _local.Dispose();

    [Theory(Timeout = 60_000)]
    [MemberData(nameof(Habits))]
    public Task Every_step_holds_whatever_the_server_does_otherwise(SftpServerHabits habits) =>
        TakeStepsAsync(new SftpServerPeerOptions { Habits = habits });

    [Fact(Timeout = 60_000)]
    public Task Every_step_holds_without_any_extension() =>
        TakeStepsAsync(new SftpServerPeerOptions { Extensions = SftpExtensions.None });

    private async Task TakeStepsAsync(SftpServerPeerOptions options)
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("remote");
        List<SftpServerPeer> sessions = [];

        // By its name alone a client knows which of the two orders a server reads a SYMLINK in.
        bool hasDraftOrder = options.Habits.HasFlag(SftpServerHabits.DraftSymlinkOrder);
        SftpSessionSettings settings = SftpFace.Settings(
            identification: hasDraftOrder ? "SSH-2.0-AsyncSSH_2.21.0" : "SSH-2.0-OpenSSH_10.6"
        );
        bool sendsPermissions = !options.Habits.HasFlag(SftpServerHabits.NoPermissions);
        var steps = new SftpSteps(SftpServerPeer.Open(files, options, sessions.Add), settings, "remote", _local.Root)
        {
            KeepsPermissions = sendsPermissions,
            SaysTypes = sendsPermissions,
        };

        await steps.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, sessions.Count);
        Assert.All(sessions, static session => Assert.Equal(0, session.OpenHandles));
        Assert.DoesNotContain(files.Paths, static path => path.EndsWith(".part", StringComparison.Ordinal));
        Assert.DoesNotContain(files.Paths, static path => path.EndsWith(".old", StringComparison.Ordinal));
    }
}
