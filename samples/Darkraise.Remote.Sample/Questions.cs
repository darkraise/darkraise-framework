using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Sample;

/// <summary>
/// Puts the questions of a connect to the person at the terminal. Each question gets one answer, which is used for nothing else,
/// and without a person every answer is a no. What a server or a file has written is shown escaped, because as it came it could
/// drive the terminal or look like a line of this program.
/// </summary>
/// <param name="terminal">The terminal.</param>
/// <param name="cancel">Is cancelled by Ctrl+C at a question.</param>
internal sealed class Questions(ITerminal terminal, CancellationTokenSource cancel)
{
    /// <summary>Stands behind a question that nobody was asked.</summary>
    public const string Unasked = "(no: the input is not a terminal)";

    private const byte CtrlC = 0x03;
    private const byte CtrlD = 0x04;
    private const byte Backspace = 0x08;
    private const byte CtrlU = 0x15;
    private const byte Delete = 0x7F;

    // The question that is open, or the last one.
    private Task _asking = Task.CompletedTask;

    // Whether that one was given up by its connect. The person may not have seen it, and goes on typing.
    private bool _isGivenUp;

    /// <summary>How many questions were put, those included that nobody was there to answer.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Asks about a host that no file knows. A changed or a revoked key, and one with a certificate problem, is what an attack
    /// looks like: nobody is asked about those.
    /// </summary>
    public async ValueTask<HostKeyAnswer> ConfirmHostKeyAsync(HostKeyPrompt question, CancellationToken cancellationToken)
    {
        HostKeyContext shown = question.Context;
        string host = RemoteText.Escape(shown.Endpoint.ToString());
        Say($"The {shown.Key.KeyType} key of {host} is");
        Say($"    {shown.Fingerprint}");
        if (question is not { Status: HostKeyStatus.Unknown, CertificateProblem: null })
        {
            Say($"It is refused: {question.Status}, certificate problem: {question.CertificateProblem?.ToString() ?? "none"}.");
            return HostKeyAnswer.Reject;
        }

        if (shown.HostKeyAlgorithm is { } algorithm)
        {
            string weak = algorithm == SshSignatureAlgorithm.RsaSha1 ? ", which is weak" : "";
            Say($"and the host has signed with {SshAlgorithms.NameOf(algorithm)}{weak}.");
        }

        Say("No file knows this host. Compare the fingerprint with one that you have from its owner.");
        return await ConfirmAsync("Trust this key from now on?", cancellationToken)
            ? HostKeyAnswer.AcceptAndRemember
            : HostKeyAnswer.Reject;
    }

    /// <summary>Asks for the passphrase of a key file. An empty line gives the file up.</summary>
    public ValueTask<RemoteSecret?> AskPassphraseAsync(SshPassphraseRequest request, CancellationToken cancellationToken)
    {
        string again = request.Attempt > 1 ? "That does not open it. " : "";
        return AskSecretAsync($"{again}Passphrase of {RemoteText.Escape(request.Path)}: ", cancellationToken);
    }

    /// <summary>Asks for the password of the account. An empty line gives it up.</summary>
    public ValueTask<RemoteSecret?> AskPasswordAsync(SshPasswordRequest request, CancellationToken cancellationToken)
    {
        string again = request.Attempt > 1 ? "That was refused. " : "";
        return AskSecretAsync($"{again}Password of {AccountOf(request.UserName, request.Endpoint)}: ", cancellationToken);
    }

    /// <summary>
    /// Puts the server's own questions, each behind the name of the account, so that a server cannot ask in the name of this
    /// program. Whether an answer is shown is what the server says.
    /// </summary>
    /// <returns>An answer to each question, or null, which gives the method up, when one was not answered.</returns>
    public async ValueTask<IReadOnlyList<RemoteSecret>?> AnswerPromptsAsync(
        SshInteractiveRequest request,
        CancellationToken cancellationToken
    )
    {
        string account = AccountOf(request.UserName, request.Endpoint);
        foreach (string text in new[] { request.Name, request.Instruction })
        {
            if (text.Length > 0)
            {
                Say($"({account}) {RemoteText.Escape(text, keepLineBreaks: true)}");
            }
        }

        List<RemoteSecret> answers = [];
        bool isWhole = false;
        try
        {
            foreach (SshInteractivePrompt prompt in request.Prompts)
            {
                string question = $"({account}) {RemoteText.Escape(prompt.Text)}";
                if (await AskAsync(question, prompt.Echo, cancellationToken) is not { } answer)
                {
                    return null;
                }

                answers.Add(answer);
            }

            isWhole = true;
            return answers;
        }
        finally
        {
            // Whole, they are the login's, which disposes them.
            if (!isWhole)
            {
                answers.ForEach(static answer => answer.Dispose());
            }
        }
    }

    /// <summary>Tells the person to touch a security key, which nothing else would.</summary>
    public void ShowSecurityKeyWait(SshSecurityKeyWait wait) =>
        Say($"Touch the security key {wait.Key.Fingerprint} ({RemoteText.Escape(wait.Comment)}) if it blinks.");

    /// <summary>Shows what the server says before the login.</summary>
    public void ShowBanner(string text) => Say(RemoteText.Escape(text, keepLineBreaks: true).TrimEnd());

    /// <summary>Says that a key was accepted and could not be stored, so that the next connect asks again.</summary>
    public void ShowWriteFailure(KnownHostsWriteFailure failure) =>
        Say($"The key could not be stored: {RemoteText.Escape(failure.Failure.Message)}");

    /// <summary>A question that takes the word yes. Anything else is a no.</summary>
    public async ValueTask<bool> ConfirmAsync(string question, CancellationToken cancellationToken)
    {
        using RemoteSecret? answer = await AskAsync($"{question} Type yes, or anything else for no: ", true, cancellationToken);
        return answer is not null && answer.Span.SequenceEqual("yes"u8);
    }

    /// <summary>
    /// Ends the question that is open and waits until the terminal is back in its mode. A connect that was cancelled or lost
    /// does not wait for the question that it has put.
    /// </summary>
    public async Task EndAsync()
    {
        await cancel.CancelAsync();
        await Volatile.Read(ref _asking);
    }

    public void Say(string line) => terminal.Show(line + Environment.NewLine);

    private static string AccountOf(string userName, RemoteEndpoint endpoint) => RemoteText.Escape($"{userName}@{endpoint}");

    private async ValueTask<RemoteSecret?> AskSecretAsync(string question, CancellationToken cancellationToken)
    {
        RemoteSecret? answer = await AskAsync(question, echo: false, cancellationToken);
        if (answer is not { Length: 0 })
        {
            return answer;
        }

        answer.Dispose();
        return null;
    }

    // The line that is typed, or null for none: nobody is there, or the person has ended the input with Ctrl+D.
    private async Task<RemoteSecret?> AskAsync(string question, bool echo, CancellationToken cancellationToken)
    {
        // It is noted first, and the cancel is looked at behind that, while EndAsync cancels first and then looks at the note. So a
        // question is either waited for or never put.
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before = Interlocked.Exchange(ref _asking, over.Task);
        try
        {
            // The one before may still be open, when the host has hung up on it. It gives the terminal its own mode back at its end.
            await before;
            cancel.Token.ThrowIfCancellationRequested();
            if (_isGivenUp)
            {
                // The rest of what is typed for it, a password perhaps, is neither shown nor an answer to this one.
                using RemoteSecret? rest = await ReadLineAsync(
                    "The question before this one is over. Press Enter to go on: ",
                    echo: false,
                    cancellationToken
                );
                _isGivenUp = false;
            }

            Count++;
            return await ReadLineAsync(question, echo, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _isGivenUp = true;
            throw;
        }
        finally
        {
            over.SetResult();
        }
    }

    private async Task<RemoteSecret?> ReadLineAsync(string question, bool echo, CancellationToken cancellationToken)
    {
        if (!terminal.IsInteractive)
        {
            Say(question + Unasked);
            return null;
        }

        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cancel.Token);
        using var line = new TypedLine();
        byte[] read = GC.AllocateArray<byte>(256, pinned: true);
        try
        {
            // The mode comes before the question, or an answer that is typed at once would still be shown.
            using IDisposable raw = terminal.EnterRawMode(dropsInput: true);
            terminal.Show(question);
            while (true)
            {
                int count = await terminal.ReadAsync(read, end.Token);
                if (count == 0 || (line.Length == 0 && read[0] == CtrlD))
                {
                    terminal.Show("\r\n");
                    return null;
                }

                for (int i = 0; i < count; i++)
                {
                    // What stands behind the end of the line was typed before the next question, and is dropped.
                    if (read[i] is (byte)'\r' or (byte)'\n')
                    {
                        terminal.Show("\r\n");
                        return line.ToSecret();
                    }

                    if (read[i] == CtrlC)
                    {
                        terminal.Show("\r\n");
                        await cancel.CancelAsync();
                        throw new OperationCanceledException(cancel.Token);
                    }

                    string shown = read[i] switch
                    {
                        CtrlU => line.Clear(),
                        Backspace or Delete => line.Erase(),
                        byte key => line.Add(key),
                    };
                    if (echo && shown.Length > 0)
                    {
                        terminal.Show(shown);
                    }
                }

                line.EndRead();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(read);
        }
    }
}
