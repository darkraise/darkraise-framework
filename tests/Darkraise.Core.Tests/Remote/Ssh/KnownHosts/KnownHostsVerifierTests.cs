using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Tests.Remote.Connections;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// Every verifier here names its read-only files: by default it reads those of the machine.
public sealed class KnownHostsVerifierTests : IDisposable
{
    private const string Host = "host.example.org";

    private static readonly RemoteEndpoint Endpoint = new(Host, 22);

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_key_that_a_file_lists_is_accepted_without_a_question()
    {
        KnownHostsFile user = _folder.Write($"{Host} {Old}\n");
        KnownHostsFile system = Another("system", $"*.example.org {New}\n");
        var verifier = new KnownHostsVerifier(user, NeverAsked) { ReadOnlyFiles = [system] };

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(Old), Token));
        // Neither file trusts both keys, and the one that knows another key does not make this one a changed key.
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));
    }

    [Fact]
    public async Task The_prompt_is_told_whether_the_host_is_new_or_shows_another_key()
    {
        (string User, string System, HostKeyStatus Status, string[] KnownKeys)[] rows =
        [
            ("", "", HostKeyStatus.Unknown, []),
            ($"other.example.org {New}", $"@cert-authority other.example.org {New}", HostKeyStatus.Unknown, []),
            ($"{Host} {Old}", "", HostKeyStatus.Changed, [Old]),
            // A server that shows a key of another type than those that are known has changed as well.
            ($"{Host} {Rsa}", "", HostKeyStatus.Changed, [Rsa]),
            ("", $"{Host} {Rsa}", HostKeyStatus.Changed, [Rsa]),
            ($"{Host} {Old}\n{Host} {Rsa}", $"*.example.org {Old}\n* {Ecdsa}", HostKeyStatus.Changed, [Old, Rsa, Ecdsa]),
        ];
        foreach ((string user, string system, HostKeyStatus status, string[] knownKeys) in rows)
        {
            List<HostKeyPrompt> prompts = [];
            var verifier = new KnownHostsVerifier(_folder.Write(user), Answer(HostKeyAnswer.AcceptOnce, prompts))
            {
                AsksAboutChangedKeys = true,
                ReadOnlyFiles = [Another("system", system)],
            };
            HostKeyContext context = Context(New);

            Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));

            HostKeyPrompt prompt = Assert.Single(prompts);
            Assert.Same(context, prompt.Context);
            Assert.Equal(status, prompt.Status);
            Assert.Null(prompt.CertificateProblem);
            Assert.Equal(knownKeys.Select(Key).ToArray(), prompt.KnownKeys.ToArray());
            Assert.Equal(user, _folder.Read());
        }
    }

    [Fact]
    public async Task A_key_that_is_to_be_remembered_is_trusted_from_then_on()
    {
        KnownHostsFile file = _folder.Write($"{Host} {Old}\n{Host} {Rsa}\n");
        var first = new KnownHostsVerifier(file, Answer(HostKeyAnswer.AcceptAndRemember))
        {
            AsksAboutChangedKeys = true,
            ReadOnlyFiles = [],
        };
        Assert.Equal(HostKeyDecision.Accept, await first.VerifyAsync(Context(New), Token));
        Assert.Equal($"{Host} {New}\n{Host} {Rsa}\n", _folder.Read());

        var second = new KnownHostsVerifier(file, NeverAsked) { ReadOnlyFiles = [] };
        Assert.Equal(HostKeyDecision.Accept, await second.VerifyAsync(Context(New), Token));
        SshHostKeyException refused = await RefusedAsync(new KnownHostsVerifier(file) { ReadOnlyFiles = [] }, Context(Old));
        Assert.Equal(HostKeyStatus.Changed, refused.Status);
    }

    [Fact]
    public async Task New_hosts_are_hashed_when_the_application_asks_for_it()
    {
        var verifier = new KnownHostsVerifier(new KnownHostsFile(_folder.FilePath), Answer(HostKeyAnswer.AcceptAndRemember))
        {
            HashNewHosts = true,
            ReadOnlyFiles = [],
        };

        await verifier.VerifyAsync(Context(New), Token);

        Assert.StartsWith("|1|", _folder.Read(), StringComparison.Ordinal);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));
    }

    [Fact]
    public async Task Without_a_file_a_key_is_accepted_once()
    {
        List<HostKeyPrompt> prompts = [];
        var verifier = new KnownHostsVerifier(null, Answer(HostKeyAnswer.AcceptAndRemember, prompts)) { ReadOnlyFiles = [] };

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));

        Assert.Equal(2, prompts.Count);
        Assert.Empty(_folder.Names);
    }

    [Fact]
    public async Task A_key_that_is_not_accepted_ends_in_an_exception_that_says_what_was_known()
    {
        (string Content, Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? Prompt, HostKeyStatus Status)[] rows =
        [
            ("", null, HostKeyStatus.Unknown),
            ("", Answer(HostKeyAnswer.Reject), HostKeyStatus.Unknown),
            ($"{Host} {Old}\n", null, HostKeyStatus.Changed),
            ($"{Host} {Old}\n", Answer(HostKeyAnswer.Reject), HostKeyStatus.Changed),
            // An answer that is none of the three accepts nothing.
            ("", Answer((HostKeyAnswer)3), HostKeyStatus.Unknown),
            ("", Answer((HostKeyAnswer)(-1)), HostKeyStatus.Unknown),
        ];
        foreach (
            (
                string content,
                Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? prompt,
                HostKeyStatus status
            ) in rows
        )
        {
            var verifier = new KnownHostsVerifier(_folder.Write(content), prompt)
            {
                AsksAboutChangedKeys = true,
                ReadOnlyFiles = [],
            };
            HostKeyContext context = Context(New);

            SshHostKeyException refused = await RefusedAsync(verifier, context);

            Assert.Equal(status, refused.Status);
            Assert.Same(context, refused.Context);
            Assert.Same(Endpoint, refused.Endpoint);
            Assert.Null(refused.InnerException);
            Assert.Contains(NewFingerprint, refused.Message, StringComparison.Ordinal);
            Assert.Equal(content, _folder.Read());
        }
    }

    [Fact]
    public async Task A_revoked_key_is_refused_without_a_question_and_the_line_is_named()
    {
        // Trusted in the user's file and revoked in one that is only read, and the other way round, behind other lines.
        (string User, string System, int Port, string File, int Line)[] rows =
        [
            ($"{Host} {New}\n", $"# lost\n@revoked * {New}\n", 22, "system", 2),
            ($"\n@revoked {Host} {New}\n{Host} {New}\n", $"{Host} {New}\n", 22, "known_hosts", 2),
            // Revoked without a port, and connected on another one.
            ($"[{Host}]:2222 {New}\n", $"@revoked {Host} {New}\n", 2222, "system", 1),
            // In place of the key that the host is known by.
            ($"{Host} {Old}\n", $"@revoked * {New}\n", 22, "system", 1),
        ];
        foreach ((string user, string system, int port, string file, int line) in rows)
        {
            foreach (bool asksAboutChanged in new[] { false, true })
            {
                var verifier = new KnownHostsVerifier(_folder.Write(user), NeverAsked)
                {
                    AsksAboutChangedKeys = asksAboutChanged,
                    ReadOnlyFiles = [Another("system", system)],
                };

                SshHostKeyException refused = await RefusedAsync(verifier, new(new RemoteEndpoint(Host, port), Key(New)));

                Assert.Equal(HostKeyStatus.Revoked, refused.Status);
                Assert.Contains($"{_folder.PathOf(file)}:{line}", refused.Message, StringComparison.Ordinal);
            }
        }
    }

    // The prompt would say yes.
    [Fact]
    public async Task A_changed_key_is_refused_without_a_question()
    {
        (string User, string System)[] rows =
        [
            ($"{Host} {Old}\n", ""),
            ($"{Host} {Rsa}\n", ""),
            ("", $"*.example.org {Old}\n"),
            ($"@cert-authority * {Ecdsa}\n{Host} {Old}\n", ""),
        ];
        foreach ((string user, string system) in rows)
        {
            List<HostKeyPrompt> prompts = [];
            var verifier = new KnownHostsVerifier(_folder.Write(user), Answer(HostKeyAnswer.AcceptAndRemember, prompts))
            {
                ReadOnlyFiles = [Another("system", system)],
            };
            HostKeyContext context = Context(New);

            SshHostKeyException refused = await RefusedAsync(verifier, context);

            Assert.Equal(HostKeyStatus.Changed, refused.Status);
            Assert.Same(context, refused.Context);
            Assert.Contains("is known by other keys", refused.Message, StringComparison.Ordinal);
            Assert.Contains(NewFingerprint, refused.Message, StringComparison.Ordinal);
            Assert.Empty(prompts);
            Assert.Equal(user, _folder.Read());
        }
    }

    // One of the paths would turn the rest of its line around.
    [Fact]
    public async Task A_refusal_has_every_known_key_and_names_each_line_that_holds_one()
    {
        KnownHostsFile user = _folder.Write($"# mine\n{Host} {Old}\n{Host} {Rsa}\n");
        KnownHostsFile system = Another("system\u202E", $"*.example.org {Old}\n");
        string oldPlaces = $"{Key(Old).Fingerprint} ({user.Path}:2, {RemoteText.Escape(system.Path)}:1)";
        string rsaPlaces = $"{Key(Rsa).Fingerprint} ({user.Path}:3)";
        foreach (
            KnownHostsVerifier verifier in new KnownHostsVerifier[]
            {
                new(user, NeverAsked) { ReadOnlyFiles = [system] },
                new(user) { AsksAboutChangedKeys = true, ReadOnlyFiles = [system] },
                new(user, Answer(HostKeyAnswer.Reject)) { AsksAboutChangedKeys = true, ReadOnlyFiles = [system] },
            }
        )
        {
            SshHostKeyException refused = await RefusedAsync(verifier, Context(New));

            Assert.Equal([Key(Old), Key(Rsa)], refused.KnownKeys.ToArray());
            Assert.Contains(
                $" It is known by ssh-ed25519 {oldPlaces}, ssh-rsa {rsaPlaces}.",
                refused.Message,
                StringComparison.Ordinal
            );
        }

        // A revoked key does not make the others unknown.
        KnownHostsFile revokes = Another("revokes", $"@revoked * {New}\n");
        SshHostKeyException revoked = await RefusedAsync(new(user) { ReadOnlyFiles = [revokes] }, Context(New));
        Assert.Equal(HostKeyStatus.Revoked, revoked.Status);
        Assert.Equal([Key(Old), Key(Rsa)], revoked.KnownKeys.ToArray());
        Assert.Contains($" ssh-rsa {rsaPlaces}.", revoked.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_that_knows_no_key_has_an_empty_list()
    {
        Directory.CreateDirectory(_folder.PathOf("directory"));
        var directory = new KnownHostsFile(_folder.PathOf("directory"));
        (string User, KnownHostsFile[] ReadOnly, HostKeyContext Context, HostKeyStatus? Status)[] rows =
        [
            ("", [], Context(New), HostKeyStatus.Unknown),
            ($"@revoked * {New}\n", [], Context(New), HostKeyStatus.Revoked),
            // Another key is listed, and either it was not all that was to be read, or no key counts here.
            ($"{Host} {Old}\n", [directory], Context(New), null),
            ($"{Host} {Old}\n", [], Context(New) with { AllowsBareKey = false }, null),
        ];
        foreach ((string user, KnownHostsFile[] readOnly, HostKeyContext context, HostKeyStatus? status) in rows)
        {
            SshHostKeyException refused = await RefusedAsync(new(_folder.Write(user)) { ReadOnlyFiles = readOnly }, context);

            Assert.Equal(status, refused.Status);
            Assert.NotNull(refused.KnownKeys);
            Assert.Empty(refused.KnownKeys);
            Assert.DoesNotContain("is known by", refused.Message, StringComparison.Ordinal);
        }
    }

    // The way after a host was installed again. Whoever has stolen its old key of another type would still be let in after the
    // second step alone.
    [Fact]
    public async Task After_a_real_change_both_steps_leave_none_of_the_old_keys()
    {
        string content = $"{Host} {Old}\n{Host} {Rsa}\n";
        KnownHostsFile file = _folder.Write(content);
        var verifier = new KnownHostsVerifier(file, NeverAsked) { ReadOnlyFiles = [Another("system", $"{Host} {Ecdsa}\n")] };
        SshHostKeyException refused = await RefusedAsync(verifier, Context(New));

        await file.AddAsync(refused.Context.Endpoint, refused.Context.Key, cancellationToken: Token);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(Rsa), Token));

        _folder.Write(content);
        await file.RemoveAsync(refused.Context.Endpoint, Token);
        await file.AddAsync(refused.Context.Endpoint, refused.Context.Key, cancellationToken: Token);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(New), Token));
        foreach (string old in new[] { Old, Rsa })
        {
            SshHostKeyException again = await RefusedAsync(verifier, Context(old));
            Assert.Equal(HostKeyStatus.Changed, again.Status);
            Assert.Equal([Key(New), Key(Ecdsa)], again.KnownKeys.ToArray());
            // What the module never writes to is for the person to clean.
            Assert.Contains($"({_folder.PathOf("system")}:1)", again.Message, StringComparison.Ordinal);
        }

        Assert.Contains($"({_folder.PathOf("system")}:1)", refused.Message, StringComparison.Ordinal);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context(Ecdsa), Token));
    }

    // A directory in the place of the file is there and cannot be read.
    [Fact]
    public async Task A_file_that_cannot_be_read_makes_no_host_unknown()
    {
        KnownHostsFile good = _folder.Write($"{Host} {New}\n");
        Directory.CreateDirectory(_folder.PathOf("directory"));
        var directory = new KnownHostsFile(_folder.PathOf("directory"));
        var tooLong = new KnownHostsFile(good.Path, new RemoteLimits { MaxKnownHostsLineLength = 20 });
        (KnownHostsFile User, KnownHostsFile[] ReadOnly, KnownHostsFile Unread, Type Reason)[] rows =
        [
            (directory, [good], directory, typeof(UnauthorizedAccessException)),
            // The file that comes first trusts the key. The other one may revoke it.
            (good, [directory], directory, typeof(UnauthorizedAccessException)),
            (tooLong, [], tooLong, typeof(RemoteException)),
        ];
        foreach ((KnownHostsFile user, KnownHostsFile[] readOnly, KnownHostsFile unread, Type reason) in rows)
        {
            var verifier = new KnownHostsVerifier(user, NeverAsked) { ReadOnlyFiles = readOnly };

            SshHostKeyException refused = await RefusedAsync(verifier, Context(New));

            Assert.Null(refused.Status);
            Assert.IsType(reason, refused.InnerException);
            // Up to three files are read, and somebody has to repair the right one.
            Assert.Contains($"{unread.Path} could not be read ({reason.Name})", refused.Message, StringComparison.Ordinal);
            // There is no key yet that an exception could carry.
            Assert.Empty(await verifier.GetKnownKeyTypesAsync(Endpoint, Token));
        }
    }

    [Fact]
    public async Task The_known_types_are_those_of_the_hosts_own_lines_in_every_file()
    {
        KnownHostsFile user = _folder.Write($"{Host} {Rsa}\n* {Old}\n{Host} {New}\n@cert-authority * {Dss}\n");
        KnownHostsFile system = Another("system", $"{Host} {Ecdsa}\nother.example.org {Dss}\n");
        var verifier = new KnownHostsVerifier(user) { ReadOnlyFiles = [system] };

        IReadOnlyList<string> types = await verifier.GetKnownKeyTypesAsync(Endpoint, Token);

        Assert.Equal(["ssh-rsa", "ssh-ed25519", "ecdsa-sha2-nistp256"], types.ToArray());
        Assert.Equal(["ssh-ed25519"], (await verifier.GetKnownKeyTypesAsync(new("host.example.com", 22), Token)).ToArray());
    }

    // With no file there is nothing to wait for, so a call runs on this thread as far as the question.
    [Fact(Timeout = 30_000)]
    public async Task Connects_that_meet_the_same_key_at_once_ask_once()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), Token).AsTask();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();
        // The same host by another spelling.
        Task<HostKeyDecision> third = verifier.VerifyAsync(new(new("HOST.example.ORG", 22), Key(New)), Token).AsTask();

        KnownHostsQuestion question = await person.NextAsync();
        Assert.Equal(1, person.Asked);
        question.Answer.SetResult(HostKeyAnswer.AcceptOnce);

        Assert.All(await Task.WhenAll(first, second, third), decision => Assert.Equal(HostKeyDecision.Accept, decision));
        Assert.Equal(1, person.Asked);

        // The answer was for the connects that were under way.
        Task<HostKeyDecision> later = verifier.VerifyAsync(Context(New), Token).AsTask();
        (await person.NextAsync()).Answer.SetResult(HostKeyAnswer.AcceptOnce);
        Assert.Equal(HostKeyDecision.Accept, await later);
        Assert.Equal(2, person.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_no_is_the_answer_of_every_connect_that_waits_for_it()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        HostKeyContext[] contexts = [Context(New), new(new("HOST.example.ORG", 22), Key(New))];
        Task<SshHostKeyException>[] refusals = [.. contexts.Select(context => RefusedAsync(verifier, context))];

        (await person.NextAsync()).Answer.SetResult(HostKeyAnswer.Reject);

        SshHostKeyException[] refused = await Task.WhenAll(refusals);
        Assert.Same(contexts[0], refused[0].Context);
        Assert.Same(contexts[1], refused[1].Context);
        Assert.Equal(HostKeyStatus.Unknown, refused[1].Status);
        Assert.Equal(1, person.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task Another_key_another_host_and_another_port_are_questions_of_their_own()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        HostKeyContext[] contexts =
        [
            Context(New),
            Context(Third),
            new(new("other.example.org", 22), Key(New)),
            new(new(Host, 2222), Key(New)),
        ];
        Task<HostKeyDecision>[] connects = [.. contexts.Select(context => verifier.VerifyAsync(context, Token).AsTask())];

        // All of them are open at once, in no order.
        List<KnownHostsQuestion> questions = [];
        while (questions.Count < contexts.Length)
        {
            questions.Add(await person.NextAsync());
        }

        Assert.All(contexts, context => Assert.Single(questions, question => question.Prompt.Context == context));
        questions.ForEach(question => question.Answer.SetResult(HostKeyAnswer.AcceptOnce));
        await Task.WhenAll(connects);
        Assert.Equal(contexts.Length, person.Asked);
    }

    // The same key of the same host. Somebody in between may have seen to it that one of the signatures is the broken one.
    [Fact(Timeout = 30_000)]
    public async Task Another_way_to_sign_is_a_question_of_its_own()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        HostKeyContext good = Context(Rsa) with { HostKeyAlgorithm = SshSignatureAlgorithm.RsaSha512 };
        HostKeyContext broken = Context(Rsa) with { HostKeyAlgorithm = SshSignatureAlgorithm.RsaSha1 };
        Task<HostKeyDecision> first = verifier.VerifyAsync(good, Token).AsTask();
        KnownHostsQuestion one = await person.NextAsync();
        Assert.Same(good, one.Prompt.Context);
        Task<SshHostKeyException> second = RefusedAsync(verifier, broken);

        one.Answer.SetResult(HostKeyAnswer.AcceptOnce);
        Assert.Equal(HostKeyDecision.Accept, await first);
        KnownHostsQuestion other = await person.NextBeforeAsync(second);
        Assert.Same(broken, other.Prompt.Context);

        other.Answer.SetResult(HostKeyAnswer.Reject);
        Assert.Same(broken, (await second).Context);
        Assert.Equal(2, person.Asked);
    }

    // As the README says it: the file holds a key and not how its host signs.
    [Fact]
    public async Task A_yes_that_is_remembered_holds_however_the_host_signs()
    {
        List<HostKeyPrompt> prompts = [];
        var file = new KnownHostsFile(_folder.FilePath);
        var verifier = new KnownHostsVerifier(file, Answer(HostKeyAnswer.AcceptAndRemember, prompts)) { ReadOnlyFiles = [] };
        HostKeyContext good = Context(Rsa) with { HostKeyAlgorithm = SshSignatureAlgorithm.RsaSha512 };
        HostKeyContext broken = good with { HostKeyAlgorithm = SshSignatureAlgorithm.RsaSha1 };

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(good, Token));
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(broken, Token));

        Assert.Same(good, Assert.Single(prompts).Context);
    }

    // The prompt here goes on after its token was cancelled, as a dialog does that nobody has closed.
    [Fact(Timeout = 30_000)]
    public async Task When_the_connect_that_asked_is_cancelled_the_next_one_asks()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        using var gone = new CancellationTokenSource();
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), gone.Token).AsTask();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();
        KnownHostsQuestion abandoned = await person.NextAsync();
        Assert.Equal(gone.Token, abandoned.Token);

        await gone.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(gone.Token, cancelled.CancellationToken);

        KnownHostsQuestion question = await person.NextAsync();
        Assert.Equal(Token, question.Token);
        abandoned.Answer.SetResult(HostKeyAnswer.Reject);
        question.Answer.SetResult(HostKeyAnswer.AcceptOnce);
        Assert.Equal(HostKeyDecision.Accept, await second);
        Assert.Equal(2, person.Asked);
    }

    [Fact]
    public async Task A_connect_that_is_cancelled_already_asks_nobody()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            verifier.VerifyAsync(Context(New), new CancellationToken(canceled: true)).AsTask()
        );

        // The prompt would come from another thread.
        for (int i = 0; i < 100; i++)
        {
            await Task.Yield();
        }

        Assert.Equal(0, person.Asked);
    }

    // Of the prompts that go on after their token was cancelled, one that blocks its thread is the worst.
    [Fact(Timeout = 30_000)]
    public async Task A_prompt_that_blocks_its_thread_holds_up_no_connect()
    {
        using var closed = new ManualResetEventSlim();
        using var gone = new CancellationTokenSource();
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        var verifier = new KnownHostsVerifier(
            null,
            (_, _) =>
            {
                if (Interlocked.Increment(ref asked) == 1)
                {
                    open.SetResult();
                    closed.Wait(Token);
                    return ValueTask.FromResult(HostKeyAnswer.Reject);
                }

                return ValueTask.FromResult(HostKeyAnswer.AcceptOnce);
            }
        )
        {
            ReadOnlyFiles = [],
        };
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), gone.Token).AsTask();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();
        await open.Task.WaitAsync(Token);

        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(HostKeyDecision.Accept, await second);
        Assert.Equal(2, asked);
        closed.Set();
    }

    [Fact(Timeout = 30_000)]
    public Task What_a_prompt_throws_after_its_connect_has_ended_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var person = new KnownHostsPerson();
            using var gone = new CancellationTokenSource();
            Task<HostKeyDecision> connect = Asks(person).VerifyAsync(Context(New), gone.Token).AsTask();
            KnownHostsQuestion abandoned = await person.NextAsync();
            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
            abandoned.Answer.SetException(late);
        });

    [Fact(Timeout = 30_000)]
    public async Task What_a_prompt_throws_is_its_connects_own_and_the_next_one_asks()
    {
        Exception[] failures =
        [
            new InvalidOperationException("The window is gone."),
            new OperationCanceledException("The user closed the window."),
            new RemoteConnectionException("The other machine is gone.", isTransient: true),
        ];
        foreach (Exception failure in failures)
        {
            var person = new KnownHostsPerson();
            KnownHostsVerifier verifier = Asks(person);
            Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), Token).AsTask();
            Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();

            (await person.NextAsync()).Answer.SetException(failure);
            Assert.Same(failure, await Record.ExceptionAsync(() => first));

            (await person.NextAsync()).Answer.SetResult(HostKeyAnswer.AcceptOnce);
            Assert.Equal(HostKeyDecision.Accept, await second);

            // One that throws before it returns a task does no more harm.
            var hasty = new KnownHostsVerifier(null, (_, _) => throw failure) { ReadOnlyFiles = [] };
            for (int i = 0; i < 2; i++)
            {
                Assert.Same(failure, await Record.ExceptionAsync(() => hasty.VerifyAsync(Context(New), Token).AsTask()));
            }
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_connect_that_waits_for_anothers_answer_waits_under_its_own_token()
    {
        var person = new KnownHostsPerson();
        KnownHostsVerifier verifier = Asks(person);
        using var gone = new CancellationTokenSource();
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), Token).AsTask();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), gone.Token).AsTask();

        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);

        (await person.NextAsync()).Answer.SetResult(HostKeyAnswer.AcceptOnce);
        Assert.Equal(HostKeyDecision.Accept, await first);
        Assert.Equal(1, person.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_key_that_was_stored_meanwhile_is_not_asked_about()
    {
        KnownHostsFile file = _folder.Write("");
        var person = new KnownHostsPerson();
        var verifier = new KnownHostsVerifier(file, person.AskAsync) { ReadOnlyFiles = [] };
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), Token).AsTask();
        KnownHostsQuestion question = await person.NextAsync();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();

        // Another program stores the key, and the first connect goes without an answer.
        await file.AddAsync(Endpoint, Key(New), hashHost: false, Token);
        question.Answer.SetException(new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() => first);
        Assert.Equal(HostKeyDecision.Accept, await second);
        Assert.Equal(1, person.Asked);
    }

    // Two connects to one new host are shown two keys, and one of them may be an attacker's. Whoever takes both for a first
    // contact hears that the second is not the key that was stored.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyAnswer.AcceptOnce)]
    [InlineData(HostKeyAnswer.AcceptAndRemember)]
    public async Task A_first_contact_is_asked_about_again_when_the_host_is_known_by_the_time_of_the_answer(HostKeyAnswer answer)
    {
        KnownHostsFile file = _folder.Write("");
        var person = new KnownHostsPerson();
        var verifier = new KnownHostsVerifier(file, person.AskAsync) { AsksAboutChangedKeys = true, ReadOnlyFiles = [] };
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(Old), Token).AsTask();
        KnownHostsQuestion one = await person.NextAsync();
        Task<HostKeyDecision> second = verifier.VerifyAsync(Context(New), Token).AsTask();
        KnownHostsQuestion other = await person.NextAsync();
        Assert.Equal([HostKeyStatus.Unknown, HostKeyStatus.Unknown], new[] { one.Prompt.Status, other.Prompt.Status });

        one.Answer.SetResult(HostKeyAnswer.AcceptAndRemember);
        Assert.Equal(HostKeyDecision.Accept, await first);
        other.Answer.SetResult(answer);

        KnownHostsQuestion again = await person.NextBeforeAsync(second);
        Assert.Equal(HostKeyStatus.Changed, again.Prompt.Status);
        Assert.Equal([Key(Old)], again.Prompt.KnownKeys.ToArray());
        Assert.Equal($"{Host} {Old}\n", _folder.Read());

        again.Answer.SetResult(answer);
        Assert.Equal(HostKeyDecision.Accept, await second);
        Assert.Equal($"{Host} {(answer == HostKeyAnswer.AcceptOnce ? Old : New)}\n", _folder.Read());
        Assert.Equal(3, person.Asked);
    }

    // The same without the option: the second key may be an attacker's, so nobody is asked about it once more.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyAnswer.AcceptOnce)]
    [InlineData(HostKeyAnswer.AcceptAndRemember)]
    public async Task Of_two_keys_for_a_new_host_the_second_is_refused_once_the_first_is_stored(HostKeyAnswer answer)
    {
        KnownHostsFile file = _folder.Write("");
        var person = new KnownHostsPerson();
        var verifier = new KnownHostsVerifier(file, person.AskAsync) { ReadOnlyFiles = [] };
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(Old), Token).AsTask();
        KnownHostsQuestion one = await person.NextAsync();
        Task<SshHostKeyException> second = RefusedAsync(verifier, Context(New));
        KnownHostsQuestion other = await person.NextAsync();

        one.Answer.SetResult(HostKeyAnswer.AcceptAndRemember);
        Assert.Equal(HostKeyDecision.Accept, await first);
        other.Answer.SetResult(answer);

        Assert.Equal(HostKeyStatus.Changed, (await second).Status);
        Assert.Equal(2, person.Asked);
        Assert.Equal($"{Host} {Old}\n", _folder.Read());
    }

    // Another program stores a key while the person thinks. A no was about a host that was new.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyAnswer.AcceptAndRemember, HostKeyStatus.Changed)]
    [InlineData(HostKeyAnswer.AcceptOnce, HostKeyStatus.Changed)]
    [InlineData(HostKeyAnswer.Reject, HostKeyStatus.Unknown)]
    public async Task A_host_that_is_known_by_another_key_by_the_time_of_the_answer_is_refused(
        HostKeyAnswer answer,
        HostKeyStatus status
    )
    {
        KnownHostsFile file = _folder.Write("");
        var person = new KnownHostsPerson();
        var verifier = new KnownHostsVerifier(file, person.AskAsync) { ReadOnlyFiles = [] };
        Task<SshHostKeyException> connect = RefusedAsync(verifier, Context(New));
        KnownHostsQuestion question = await person.NextAsync();

        _folder.Write($"{Host} {Old}\n");
        question.Answer.SetResult(answer);

        Assert.Equal(status, (await connect).Status);
        Assert.Equal(1, person.Asked);
        Assert.Equal($"{Host} {Old}\n", _folder.Read());
    }

    // The same for those that wait for the answer. None asks again, and none is left waiting.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyAnswer.AcceptAndRemember)]
    [InlineData(HostKeyAnswer.AcceptOnce)]
    [InlineData(HostKeyAnswer.Reject)]
    public async Task Connects_that_wait_are_refused_when_the_host_is_known_by_another_key_by_then(HostKeyAnswer answer)
    {
        KnownHostsFile file = _folder.Write("");
        var person = new KnownHostsPerson();
        var log = new RecordingLogger();
        var verifier = new KnownHostsVerifier(file, person.AskAsync) { Logger = log, ReadOnlyFiles = [] };
        Task<SshHostKeyException> first = RefusedAsync(verifier, Context(New));
        KnownHostsQuestion question = await person.NextAsync();
        Task<SshHostKeyException>[] others = [.. Enumerable.Range(0, 3).Select(_ => RefusedAsync(verifier, Context(New)))];
        await UntilTheyWaitAsync(log, others.Length);

        _folder.Write($"{Host} {Old}\n");
        question.Answer.SetResult(answer);

        HostKeyStatus expected = answer == HostKeyAnswer.Reject ? HostKeyStatus.Unknown : HostKeyStatus.Changed;
        SshHostKeyException[] refused = [await first, .. await Task.WhenAll(others)];
        Assert.All(refused, refusal => Assert.Equal(expected, refusal.Status));
        Assert.Equal(1, person.Asked);
    }

    // The yes of the first connect holds for that one. Before the others take it they read the files themselves, and by then
    // another program has stored a key.
    [Fact(Timeout = 30_000)]
    public async Task A_yes_that_held_for_one_connect_is_none_for_those_that_find_another_key()
    {
        // A limit that the new entry passes, so that something happens between the yes and those that wait for it.
        KnownHostsFile file = _folder.Write("", new RemoteLimits { MaxKnownHostsLineLength = 40 });
        var person = new KnownHostsPerson();
        var log = new RecordingLogger();
        var verifier = new KnownHostsVerifier(file, person.AskAsync)
        {
            Logger = log,
            ReadOnlyFiles = [Another("system", "")],
            WriteFailed = _ => Another("system", $"{Host} {Old}\n"),
        };
        Task<HostKeyDecision> first = verifier.VerifyAsync(Context(New), Token).AsTask();
        KnownHostsQuestion question = await person.NextAsync();
        Task<SshHostKeyException>[] others = [.. Enumerable.Range(0, 3).Select(_ => RefusedAsync(verifier, Context(New)))];
        await UntilTheyWaitAsync(log, others.Length);

        question.Answer.SetResult(HostKeyAnswer.AcceptAndRemember);

        Assert.Equal(HostKeyDecision.Accept, await first);
        Assert.All(await Task.WhenAll(others), refusal => Assert.Equal(HostKeyStatus.Changed, refusal.Status));
        Assert.Equal(1, person.Asked);
    }

    // They take the answer to the last question, and not the one that no longer held.
    [Fact(Timeout = 30_000)]
    public async Task Connects_that_wait_hear_what_the_question_that_counted_was_about()
    {
        KnownHostsFile file = _folder.Write("");
        KnownHostsVerifier? verifier = null;
        Task<SshHostKeyException>[] others = [];
        int asked = 0;
        verifier = new KnownHostsVerifier(
            file,
            async (_, _) =>
            {
                if (Interlocked.Increment(ref asked) > 1)
                {
                    return HostKeyAnswer.Reject;
                }

                others = [.. Enumerable.Range(0, 4).Select(_ => RefusedAsync(verifier!, Context(New)))];
                // The reads of one file take turns, so theirs are over by then. One that comes late all the same asks for
                // itself and hears the same.
                await file.GetKeysAsync(Endpoint, Token);
                _folder.Write($"{Host} {Old}\n");
                return HostKeyAnswer.AcceptAndRemember;
            }
        )
        {
            AsksAboutChangedKeys = true,
            ReadOnlyFiles = [],
        };

        SshHostKeyException first = await RefusedAsync(verifier, Context(New));

        SshHostKeyException[] refused = [first, .. await Task.WhenAll(others)];
        Assert.Equal(5, refused.Length);
        Assert.All(refused, refusal => Assert.Equal(HostKeyStatus.Changed, refusal.Status));
        // What was known at that question, and not when they began to wait.
        Assert.All(refused, refusal => Assert.Equal([Key(Old)], refusal.KnownKeys.ToArray()));
        Assert.Equal($"{Host} {Old}\n", _folder.Read());
    }

    // Whichever answer is carried out first, the other one is about a host that is known by then.
    [Fact(Timeout = 30_000)]
    public async Task Of_two_keys_accepted_at_once_for_a_new_host_one_is_asked_about_again()
    {
        for (int round = 0; round < 20; round++)
        {
            KnownHostsFile file = _folder.Write("");
            var person = new KnownHostsPerson();
            var verifier = new KnownHostsVerifier(file, person.AskAsync) { AsksAboutChangedKeys = true, ReadOnlyFiles = [] };
            Task<HostKeyDecision>[] connects =
            [
                .. new[] { Old, New }.Select(key => verifier.VerifyAsync(Context(key), Token).AsTask()),
            ];
            KnownHostsQuestion[] questions = [await person.NextAsync(), await person.NextAsync()];

            Array.ForEach(questions, question => question.Answer.SetResult(HostKeyAnswer.AcceptAndRemember));

            KnownHostsQuestion again = await person.NextBeforeAsync(Task.WhenAll(connects));
            Assert.Equal(HostKeyStatus.Changed, again.Prompt.Status);
            SshPublicKey stored = Assert.Single(again.Prompt.KnownKeys);
            Assert.NotEqual(stored, again.Prompt.Context.Key);
            again.Answer.SetResult(HostKeyAnswer.Reject);
            foreach (Task<HostKeyDecision> connect in connects)
            {
                if (await Record.ExceptionAsync(() => connect) is { } refused)
                {
                    Assert.Equal(HostKeyStatus.Changed, Assert.IsType<SshHostKeyException>(refused).Status);
                }
            }

            Assert.Equal(1, connects.Count(connect => connect.IsCompletedSuccessfully));
            Assert.Equal($"{Host} {stored}\n", _folder.Read());
        }
    }

    // While the question about the new key is open, somebody else writes to one of the files.
    [Fact]
    public async Task An_answer_that_accepts_holds_as_long_as_the_files_say_what_was_shown()
    {
        const string user = "known_hosts";
        const string system = "system";
        (string Before, string File, string Meanwhile, HostKeyStatus[] Asked, HostKeyStatus? Refused)[] rows =
        [
            ("", user, $"other.example.org {Old}\n", [HostKeyStatus.Unknown], null),
            ("", system, $"@revoked * {Old}\n", [HostKeyStatus.Unknown], null),
            ($"{Host} {Old}\n", system, $"{Host} {Rsa}\n", [HostKeyStatus.Changed], null),
            // The key itself: nothing is left to ask or to store.
            ("", user, $"*.example.org {New}\n", [HostKeyStatus.Unknown], null),
            ("", system, $"{Host} {New}\n", [HostKeyStatus.Unknown], null),
            // Another key, and none any more.
            ("", user, $"{Host} {Old}\n", [HostKeyStatus.Unknown, HostKeyStatus.Changed], HostKeyStatus.Changed),
            ("", user, $"{Host} {Rsa}\n", [HostKeyStatus.Unknown, HostKeyStatus.Changed], HostKeyStatus.Changed),
            ("", system, $"{Host} {Old}\n", [HostKeyStatus.Unknown, HostKeyStatus.Changed], HostKeyStatus.Changed),
            ($"{Host} {Old}\n", user, "", [HostKeyStatus.Changed, HostKeyStatus.Unknown], HostKeyStatus.Unknown),
            // A revoked key is refused without another question.
            ("", user, $"@revoked * {New}\n", [HostKeyStatus.Unknown], HostKeyStatus.Revoked),
            ("", system, $"@revoked {Host} {New}\n", [HostKeyStatus.Unknown], HostKeyStatus.Revoked),
        ];
        List<string> wrong = [];
        foreach ((string before, string name, string meanwhile, HostKeyStatus[] asked, HostKeyStatus? status) in rows)
        {
            foreach (HostKeyAnswer answer in new[] { HostKeyAnswer.AcceptOnce, HostKeyAnswer.AcceptAndRemember })
            {
                List<HostKeyStatus> questions = [];
                var verifier = new KnownHostsVerifier(
                    _folder.Write(before),
                    (prompt, _) =>
                    {
                        questions.Add(prompt.Status);
                        if (questions.Count > 1)
                        {
                            return ValueTask.FromResult(HostKeyAnswer.Reject);
                        }

                        File.WriteAllText(_folder.PathOf(name), meanwhile);
                        return ValueTask.FromResult(answer);
                    }
                )
                {
                    AsksAboutChangedKeys = true,
                    ReadOnlyFiles = [Another(system, "")],
                };

                Exception? thrown = await Record.ExceptionAsync(() => verifier.VerifyAsync(Context(New), Token).AsTask());

                string found = name == user ? meanwhile : before;
                bool isStored =
                    status is null
                    && answer == HostKeyAnswer.AcceptAndRemember
                    && !meanwhile.Contains(New, StringComparison.Ordinal);
                string expected =
                    !isStored ? found
                    : found.Contains($"{Host} {Old}", StringComparison.Ordinal) ? $"{Host} {New}\n"
                    : $"{found}{Host} {New}\n";
                if (
                    !questions.SequenceEqual(asked)
                    || (thrown is null) != (status is null)
                    || (thrown as SshHostKeyException)?.Status != status
                    || _folder.Read() != expected
                )
                {
                    wrong.Add(
                        $"{answer}, {before.TrimEnd()} -> {name}: {meanwhile.TrimEnd()}\n"
                            + $"asked {string.Join(", ", questions)}; {thrown?.Message ?? "accepted"}; file:\n{_folder.Read()}"
                    );
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_key_that_could_not_be_stored_is_accepted_once_and_reported()
    {
        // A limit that the new entry passes: a write that fails on every system and for every user.
        KnownHostsFile file = _folder.Write("", new RemoteLimits { MaxKnownHostsLineLength = 40 });
        List<HostKeyPrompt> prompts = [];
        List<KnownHostsWriteFailure> failures = [];
        var logger = new Logger();
        var verifier = new KnownHostsVerifier(file, Answer(HostKeyAnswer.AcceptAndRemember, prompts))
        {
            Logger = logger,
            ReadOnlyFiles = [],
            WriteFailed = failures.Add,
        };
        HostKeyContext context = Context(New);

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));

        KnownHostsWriteFailure failure = Assert.Single(failures);
        Assert.Same(context, failure.Context);
        Assert.StartsWith("MaxKnownHostsLineLength is 40;", failure.Failure.Message, StringComparison.Ordinal);
        (LogLevel level, string message, Exception? exception) = Assert.Single(logger.Lines);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Same(failure.Failure, exception);
        Assert.Contains(file.Path, message, StringComparison.Ordinal);
        Assert.Contains($"{Host}:22", message, StringComparison.Ordinal);
        Assert.Equal("", _folder.Read());

        await verifier.VerifyAsync(context, Token);
        Assert.Equal(2, prompts.Count);

        // Nobody has to listen, and what a listener throws is the connect's.
        verifier = new KnownHostsVerifier(file, Answer(HostKeyAnswer.AcceptAndRemember)) { ReadOnlyFiles = [] };
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(context, Token));
        var refusal = new InvalidOperationException("Not without a file.");
        verifier = new KnownHostsVerifier(file, Answer(HostKeyAnswer.AcceptAndRemember))
        {
            ReadOnlyFiles = [],
            WriteFailed = _ => throw refusal,
        };
        Assert.Same(
            refusal,
            await Assert.ThrowsAsync<InvalidOperationException>(() => verifier.VerifyAsync(context, Token).AsTask())
        );
    }

    [Fact]
    public async Task A_trusted_key_leaves_nothing_in_the_log()
    {
        var logger = new Logger();
        var verifier = new KnownHostsVerifier(_folder.Write($"{Host} {New}\n")) { Logger = logger, ReadOnlyFiles = [] };

        await verifier.VerifyAsync(Context(New), Token);
        await RefusedAsync(verifier, Context(Old));

        Assert.Empty(logger.Lines);
    }

    // An administrator's revocation holds for an application that never heard of the file. On Windows any user could make the
    // folder it would be in.
    [Fact]
    public void The_systems_files_are_read_where_only_an_administrator_writes_them()
    {
        string[] expected = OperatingSystem.IsWindows() ? [] : ["/etc/ssh/ssh_known_hosts", "/etc/ssh/ssh_known_hosts2"];
        Assert.Equal(expected, new KnownHostsVerifier(null).ReadOnlyFiles.Select(file => file.Path).ToArray());
    }

    [Fact]
    public void The_read_only_files_are_copied_and_none_is_null()
    {
        KnownHostsFile[] files = [new(_folder.FilePath)];
        var verifier = new KnownHostsVerifier(null) { ReadOnlyFiles = files };
        files[0] = new KnownHostsFile(_folder.PathOf("other"));

        Assert.Equal(_folder.FilePath, Assert.Single(verifier.ReadOnlyFiles).Path);
        foreach (IReadOnlyList<KnownHostsFile>? value in new IReadOnlyList<KnownHostsFile>?[] { null, [null!] })
        {
            Assert.Equal(
                nameof(KnownHostsVerifier.ReadOnlyFiles),
                Assert.Throws<ArgumentNullException>(() => new KnownHostsVerifier(null) { ReadOnlyFiles = value! }).ParamName
            );
        }
    }

    [Fact]
    public async Task A_missing_host_is_an_argument_error()
    {
        KnownHostsVerifier verifier = Asks(new KnownHostsPerson());
        await Assert.ThrowsAsync<ArgumentNullException>(() => verifier.VerifyAsync(null!, Token).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() => verifier.GetKnownKeyTypesAsync(null!, Token).AsTask());
    }

    // An application makes these itself to test its own callbacks.
    [Fact]
    public void What_the_callbacks_are_given_checks_its_values_and_copies_its_list()
    {
        HostKeyContext context = Context(New);
        SshPublicKey[] keys = [Key(Old)];
        var prompt = new HostKeyPrompt(context, HostKeyStatus.Changed, keys);
        keys[0] = Key(New);
        Assert.Equal(Key(Old), Assert.Single(prompt.KnownKeys));
        Assert.Null(prompt.CertificateProblem);

        (string Name, Func<object?> Make)[] missing =
        [
            ("Context", () => new HostKeyPrompt(null!, HostKeyStatus.Unknown, [])),
            ("Context", () => prompt with { Context = null! }),
            ("KnownKeys", () => new HostKeyPrompt(context, HostKeyStatus.Unknown, null!)),
            ("KnownKeys", () => prompt with { KnownKeys = null! }),
            ("Context", () => new KnownHostsWriteFailure(null!, new IOException())),
            ("Failure", () => new KnownHostsWriteFailure(context, null!)),
        ];
        foreach ((string name, Func<object?> make) in missing)
        {
            Assert.Equal(name, Assert.Throws<ArgumentNullException>(make).ParamName);
        }

        foreach (HostKeyStatus status in new[] { HostKeyStatus.Trusted, HostKeyStatus.Revoked, (HostKeyStatus)9 })
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new HostKeyPrompt(context, status, [])
            );
            Assert.Equal("Status", error.ParamName);
            Assert.Throws<ArgumentOutOfRangeException>(() => prompt with { Status = status });
        }

        // Nobody is asked about a certificate that vouches for the key, so None is no answer to why there is a question.
        HostCertificateProblem[] problems = Enum.GetValues<HostCertificateProblem>();
        foreach (HostCertificateProblem problem in problems.Where(problem => problem != HostCertificateProblem.None))
        {
            HostKeyPrompt told = prompt with { CertificateProblem = problem };
            Assert.Equal(problem, told.CertificateProblem);
            Assert.Null((told with { CertificateProblem = null }).CertificateProblem);
        }

        foreach (
            HostCertificateProblem problem in new[]
            {
                HostCertificateProblem.None,
                (HostCertificateProblem)(-1),
                HostCertificateProblem.CriticalOption + 1,
            }
        )
        {
            Assert.Equal(
                "CertificateProblem",
                Assert.Throws<ArgumentOutOfRangeException>(() => prompt with { CertificateProblem = problem }).ParamName
            );
        }
    }

    private static HostKeyContext Context(string key) => new(Endpoint, Key(key));

    private static Task<SshHostKeyException> RefusedAsync(KnownHostsVerifier verifier, HostKeyContext context) =>
        Assert.ThrowsAsync<SshHostKeyException>(() => verifier.VerifyAsync(context, Token).AsTask());

    // Until so many connects have found the question of another one.
    private static async Task UntilTheyWaitAsync(RecordingLogger log, int count)
    {
        while (log.Lines.Count(static line => line.Contains("waits for the answer", StringComparison.Ordinal)) < count)
        {
            await Task.Delay(1, Token);
        }
    }

    private static ValueTask<HostKeyAnswer> NeverAsked(HostKeyPrompt prompt, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"asked about a key that is {prompt.Status}");

    private static Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>> Answer(
        HostKeyAnswer answer,
        List<HostKeyPrompt>? prompts = null
    ) =>
        (prompt, _) =>
        {
            prompts?.Add(prompt);
            return ValueTask.FromResult(answer);
        };

    private static KnownHostsVerifier Asks(KnownHostsPerson person) => new(null, person.AskAsync) { ReadOnlyFiles = [] };

    private KnownHostsFile Another(string name, string content)
    {
        File.WriteAllText(_folder.PathOf(name), content);
        return new KnownHostsFile(_folder.PathOf(name));
    }

    private sealed class Logger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Lines { get; } = [];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Lines.Add((level, message, exception));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => throw new NotSupportedException();
    }
}
