using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sample;

// The questions of darkraise-remote-sample connect, without a connection.
public sealed class QuestionsTests
{
    private static readonly RemoteEndpoint Host = new("peer.test", 22);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // They are what an attack looks like, and a person who is used to saying yes would say it here too.
    [Fact]
    public async Task Nobody_is_asked_about_a_key_that_is_changed_revoked_or_without_its_certificate()
    {
        var context = new HostKeyContext(Host, PeerKeys.Ed25519Host.PublicKey);
        var unknown = new HostKeyPrompt(context, HostKeyStatus.Unknown, []);
        List<HostKeyPrompt> prompts =
        [
            unknown with
            {
                Status = HostKeyStatus.Changed,
            },
            .. Enum.GetValues<HostCertificateProblem>()
                .Where(static problem => problem != HostCertificateProblem.None)
                .Select(problem => unknown with { CertificateProblem = problem }),
        ];
        Assert.Equal(9, prompts.Count);

        // Nobody can even be asked about a revoked one.
        Assert.Throws<ArgumentOutOfRangeException>(() => unknown with { Status = HostKeyStatus.Revoked });
        foreach (HostKeyPrompt prompt in prompts)
        {
            var terminal = new ScriptedTerminal().When("yes", "yes\r");
            using var cancel = new CancellationTokenSource();

            Assert.Equal(HostKeyAnswer.Reject, await new Questions(terminal, cancel).ConfirmHostKeyAsync(prompt, Token));

            Assert.Equal(0, terminal.Reads);
            Assert.Contains(context.Fingerprint, terminal.Shown);
        }
    }

    // Each key as it comes over the wire: letters of two and four bytes, both keys that take one back, Ctrl+U, an arrow, and
    // what was typed behind the end of the line.
    [Theory]
    [InlineData("yes\r", "yes", "yes\r\n")]
    [InlineData("yes\n", "yes", "yes\r\n")]
    [InlineData("nó\u007F\by\U0001F600\u007Fes\rmore", "yes", "nó\b \b\b \by\U0001F600\b \bes\r\n")]
    [InlineData("\u007Fno\u0015yes\r", "yes", "no\b \b\b \byes\r\n")]
    [InlineData("\t\u0000ab\r", "ab", "ab\r\n")]
    [InlineData("a\e[Db\e[1;5C\eOAc\e[3~\r", "abc", "abc\r\n")]
    public async Task A_line_is_typed_and_mended_as_in_a_terminal(string typed, string line, string echo)
    {
        foreach (bool isShown in new[] { true, false })
        {
            var terminal = new ScriptedTerminal().When("Who? ", typed);
            using var cancel = new CancellationTokenSource();
            var request = new SshInteractiveRequest(Host, "user", 1, "", "", [new SshInteractivePrompt("Who? ", isShown)]);

            IReadOnlyList<RemoteSecret>? answers = await new Questions(terminal, cancel).AnswerPromptsAsync(request, Token);

            Assert.NotNull(answers);
            using RemoteSecret answer = Assert.Single(answers);
            Assert.Equal(line, System.Text.Encoding.UTF8.GetString(answer.Span));
            Assert.Equal($"(user@peer.test:22) Who? {(isShown ? echo : "\r\n")}", terminal.Shown);
            Assert.False(terminal.IsRaw);
        }
    }

    // The key Esc comes alone, and what is typed next belongs to the line. An arrow may come in two reads.
    [Theory]
    [InlineData("\e", "[O\r", "[O")]
    [InlineData("a\e", "Ob\r", "aOb")]
    [InlineData("a\e[1", ";5Cb\r", "ab")]
    public async Task Esc_is_no_arrow(string first, string second, string line)
    {
        var terminal = new ScriptedTerminal();
        terminal.When(
            ": ",
            () =>
            {
                terminal.Type(first);
                terminal.Type(second);
            }
        );
        using var cancel = new CancellationTokenSource();

        using RemoteSecret? answer = await new Questions(terminal, cancel).AskPassphraseAsync(new("key", 1), Token);

        Assert.NotNull(answer);
        Assert.Equal(line, System.Text.Encoding.UTF8.GetString(answer.Span));
    }

    [Fact]
    public async Task A_line_that_is_too_long_takes_no_more_and_rings()
    {
        var terminal = new ScriptedTerminal();
        terminal.When(
            ": ",
            () =>
            {
                for (int i = 0; i < 11; i++)
                {
                    terminal.Type(new string('x', 100));
                }

                terminal.Type("\r");
            }
        );
        using var cancel = new CancellationTokenSource();
        var request = new SshPassphraseRequest("key", 1);

        using RemoteSecret? answer = await new Questions(terminal, cancel).AskPassphraseAsync(request, Token);

        Assert.NotNull(answer);

        Assert.Equal(1024, answer.Length);
        Assert.Equal("Passphrase of key: \r\n", terminal.Shown);
    }

    // What was typed ahead belongs to nothing that is asked now.
    [Fact]
    public async Task What_was_typed_before_the_question_does_not_answer_it()
    {
        var terminal = new ScriptedTerminal();
        terminal.Type("yes\r");
        terminal.When("Go on?", "no\r");
        using var cancel = new CancellationTokenSource();

        Assert.False(await new Questions(terminal, cancel).ConfirmAsync("Go on?", Token));
    }
}
