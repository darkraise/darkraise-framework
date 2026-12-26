using System.Runtime.InteropServices;
using Darkraise.Remote;
using Darkraise.Tests.Remote.Sample;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;
using Darkraise.Win32UI.Tests.Remote.Sample;

namespace Darkraise.Win32UI.Tests.Remote;

// The only tests that reach Windows' Credential Manager. They run where DARKRAISE_CREDENTIAL_TESTS is 1, which the CI job
// remote-windows sets: on a person's computer only once its owner has said yes. What they write goes with the logon session,
// and is deleted before the test ends. A logon without a store fails them.
public sealed class CredentialManagerTests
{
    private const int NotFound = 1168;

    // CRED_TYPE_DOMAIN_PASSWORD
    private const uint DomainPassword = 2;
    private const uint SessionPersistence = NativeMethods.CRED_PERSIST_SESSION;

    // Also for RunnerCredentialTests, whose entry would outlive the logon.
    internal const string Reason =
        "It reaches the Credential Manager of this computer, which it does only where DARKRAISE_CREDENTIAL_TESTS is 1.";

    internal static bool IsSwitchedOn => Environment.GetEnvironmentVariable("DARKRAISE_CREDENTIAL_TESTS") == "1";

    [Fact]
    public void Windows_keeps_a_generic_credential_without_a_user_name()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        CredentialVault vault = CredentialVault.Session;
        string target = $"Darkraise.Tests/{Guid.NewGuid():N}";
        byte[] longest = [.. Enumerable.Range(0, WindowsSecretStore.MaxSecretLength).Select(i => (byte)(i % 251))];
        try
        {
            Assert.Equal(NotFound, vault.Read(target, out RemoteSecret? none));
            Assert.Null(none);
            Assert.Equal(NotFound, vault.Delete(target));

            Assert.Equal(0, vault.Write(target, longest));
            Assert.Equal(longest, Read(vault, target.ToUpperInvariant()));
            Assert.Equal(0, vault.List("darkraise.tests/*", out IReadOnlyList<string> targets));
            Assert.Contains(target, targets);

            // One byte more than Windows takes: the entry stays what it was.
            Assert.NotEqual(0, vault.Write(target, new byte[longest.Length + 1]));
            Assert.Equal(longest, Read(vault, target));

            Assert.Equal(0, vault.Write(target, []));
            Assert.Equal(Array.Empty<byte>(), Read(vault, target));

            Assert.Equal(0, vault.Delete(target));
            Assert.Equal(NotFound, vault.Read(target, out _));
            Assert.Equal(NotFound, vault.List(target + "*", out targets));
            Assert.Empty(targets);
        }
        finally
        {
            vault.Delete(target);
        }
    }

    // connect --remember of darkraise-remote-windows-sample, then without a person, then forget.
    [Fact(Timeout = 30_000)]
    public async Task The_sample_remembers_a_password_there_and_forgets_it()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Assert.SkipUnless(IsSwitchedOn, Reason);
        await using SampleServer server = RememberedPasswordTests.NewServer();
        string target = $"Darkraise.Tests/user@127.0.0.1:{server.Endpoint.Port}";
        CredentialVault vault = CredentialVault.Session;
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        try
        {
            ScriptedTerminal first = new ScriptedTerminal().When("Password of ", "password\r");
            Assert.True(await WindowsSample.RunAsync(first, line, token, vault) == 0, first.Shown);
            Assert.Equal("password"u8.ToArray(), Read(vault, target));

            var second = new ScriptedTerminal(isInteractive: false);
            Assert.True(await WindowsSample.RunAsync(second, line, token, vault) == 0, second.Shown);

            string[] forget = ["forget", "web", "--config", server.PathOf("config")];
            Assert.Equal(0, await WindowsSample.RunAsync(new ScriptedTerminal(), forget, token, vault));
            Assert.Equal(NotFound, vault.Read(target, out _));
        }
        finally
        {
            vault.Delete(target);
        }
    }

    [Fact]
    public async Task The_store_keeps_its_secrets_in_the_credential_manager()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        var store = new WindowsSecretStore("Darkraise.Tests", CredentialVault.Session);
        string name = $"DOMAIN\\ren\u00E9e@[2001:db8::1]:22 {Guid.NewGuid():N}";
        using RemoteSecret password = RemoteSecret.FromText("p\u00E4ssword");
        try
        {
            Assert.Null(await store.GetAsync(name));

            await store.SetAsync(name, password);
            Assert.Contains(name, await store.GetNamesAsync());
            using RemoteSecret? kept = await store.GetAsync(name);
            Assert.NotNull(kept);
            Assert.Equal(password.Span.ToArray(), kept.Span.ToArray());

            Assert.True(await store.RemoveAsync(name));
            Assert.False(await store.RemoveAsync(name));
            Assert.DoesNotContain(name, await store.GetNamesAsync());
        }
        finally
        {
            // Not through the store, whose exception would hide the first failure.
            CredentialVault.Session.Delete($"Darkraise.Tests/{name}");
        }
    }

    // What Windows makes of odd names, asked of the vault itself: the rules of the store follow from it. Each prints what came back.
    [Theory]
    [InlineData(" name")]
    [InlineData("name ")]
    [InlineData("  name  ")]
    public void Windows_keeps_spaces_at_the_ends_of_a_name(string name)
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string application = $"Darkraise.Tests.{Guid.NewGuid():N}";

        // The name without its spaces is another one.
        Assert.Equal(
            $"written 0, listed [<{application}/{name}>], itself 0, <{application}/{name.Trim()}> {NotFound}",
            Describe(application, name, $"{application}/{name.Trim()}")
        );
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("a=b")]
    [InlineData("a:b=c")]
    public void Windows_keeps_a_colon_and_an_equals_sign_in_an_application(string start)
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string rest = $"Darkraise.Tests.{Guid.NewGuid():N}";

        // What stands behind the sign is not the whole name.
        string behind = $"{start[(start.LastIndexOfAny([':', '=']) + 1)..]}{rest}/name";
        Assert.Equal(
            $"written 0, listed [<{start}{rest}/name>], itself 0, <{behind}> {NotFound}",
            Describe(start + rest, "name", behind)
        );
    }

    // The one start of a name that Windows takes for its own: the entry is found without it too, so two applications could read
    // each other's secrets.
    [Fact]
    public void Windows_finds_an_entry_without_the_LegacyGeneric_at_its_start()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        const string start = "LegacyGeneric:target=";
        string rest = $"a{Guid.NewGuid():N}.Darkraise.Tests";

        Assert.Equal(
            $"written 0, listed [<{start}{rest}/name>], itself 0, <{rest}/name> 0",
            Describe(start + rest, "name", $"{rest}/name")
        );
        Assert.Equal(
            $"written 0, listed [<{rest}/name>], itself 0, <{rest}/other> {NotFound}",
            Describe(rest, "name", $"{rest}/other")
        );
    }

    [Theory]
    [InlineData("name", "NAME")]
    [InlineData("r\u00E9n\u00E9e", "R\u00C9N\u00C9E")]
    [InlineData("\u03B1\u03B2\u03B3", "\u0391\u0392\u0393")]
    [InlineData("\u0438\u043C\u044F", "\u0418\u041C\u042F")]
    public void Windows_takes_two_cases_of_a_name_for_one(string lower, string upper)
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        CredentialVault vault = CredentialVault.Session;
        string application = $"Darkraise.Tests.{Guid.NewGuid():N}";
        string[] names = [$"{application}/{lower}", $"{application}/{upper}", $"{application}/{lower}2"];
        try
        {
            Assert.Equal(0, vault.Write(names[0], "first"u8));
            Assert.Equal(0, vault.Write(names[1], "second"u8));

            // Another name stays another one.
            Assert.Equal(0, vault.Write(names[2], "third"u8));
            Assert.Equal(0, vault.List(application + "/*", out IReadOnlyList<string> targets));

            Assert.True(targets.Count == 2, $"listed [{string.Join(", ", targets)}]");
            Assert.Equal("second"u8.ToArray(), Read(vault, names[0]));
            Assert.Equal("second"u8.ToArray(), Read(vault, names[1]));
            Assert.Equal("third"u8.ToArray(), Read(vault, names[2]));
        }
        finally
        {
            foreach (string name in names)
            {
                vault.Delete(name);
            }
        }
    }

    [Fact]
    public Task A_newer_secret_replaces_the_old_one_and_each_length_up_to_the_limit_is_kept() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                byte[] longest = [.. Enumerable.Range(0, WindowsSecretStore.MaxSecretLength).Select(i => (byte)(i % 251))];

                // Longer, shorter, empty: nothing of the one before is left.
                foreach (byte[] bytes in new byte[][] { [1, 2, 3], longest, [4], [], [0, 0] })
                {
                    await SetAsync(store, "db", bytes);
                    Assert.Equal(bytes, await GetAsync(store, "db"));
                }

                await Assert.ThrowsAsync<ArgumentException>(() => SetAsync(store, "db", [.. longest, 1]));
                Assert.Equal(new byte[] { 0, 0 }, await GetAsync(store, "db"));
                Assert.Equal(new[] { "db" }, (await store.GetNamesAsync()).ToArray());
            }
        );

    [Fact]
    public Task An_application_and_a_name_in_another_case_mean_the_same_entry() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                var other = new WindowsSecretStore(application.ToUpperInvariant(), CredentialVault.Session);
                Assert.NotEqual(store.Application, other.Application);
                await SetAsync(store, "Alice@DB.example", 1);
                await SetAsync(store, "bob@db.example", 2);

                // The control: the other application sees both, and what it writes and removes is one of them.
                Assert.Equal(new[] { "Alice@DB.example", "bob@db.example" }, (await other.GetNamesAsync()).ToArray());
                await SetAsync(other, "alice@db.EXAMPLE", 3);
                Assert.Equal(new byte[] { 3 }, await GetAsync(store, "ALICE@db.example"));
                Assert.Equal(2, (await store.GetNamesAsync()).Count);

                Assert.True(await other.RemoveAsync("aLICE@db.example"));
                Assert.Equal(new[] { "bob@db.example" }, (await store.GetNamesAsync()).ToArray());
            }
        );

    [Fact]
    public Task The_list_holds_every_name_that_the_store_wrote_and_each_has_its_own_secret() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                Assert.Empty(await store.GetNamesAsync());
                string[] names =
                [
                    "a",
                    " ",
                    " a",
                    "a ",
                    "/",
                    "a/b",
                    @"\",
                    @"DOMAIN\alice@db",
                    "[2001:db8::1]:22",
                    "a:b=c",
                    "\u00E9mile",
                    "\u540D\u524D",
                    "\U0001F511",
                    new string('n', 511),
                    new string('n', 512),
                ];
                for (int i = 0; i < names.Length; i++)
                {
                    await SetAsync(store, names[i], (byte)i, 0xFF);
                }

                Assert.Equal(names.Order(StringComparer.Ordinal).ToArray(), (await store.GetNamesAsync()).ToArray());
                for (int i = 0; i < names.Length; i++)
                {
                    Assert.Equal(new byte[] { (byte)i, 0xFF }, await GetAsync(store, names[i]));
                }
            }
        );

    [Fact]
    public Task The_longest_application_and_the_longest_name_are_written_listed_and_removed() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                Assert.Equal(64, application.Length);
                string name = new('n', 512);
                string shorter = name[1..];
                await SetAsync(store, name, 1);
                await SetAsync(store, shorter, 2);

                // A target that was cut anywhere would make one entry of the two, or list another name.
                Assert.Equal(new[] { shorter, name }, (await store.GetNamesAsync()).ToArray());
                Assert.Equal(new byte[] { 1 }, await GetAsync(store, name));
                Assert.True(await store.RemoveAsync(name));
                Assert.Null(await store.GetAsync(name));
                Assert.Equal(new[] { shorter }, (await store.GetNamesAsync()).ToArray());
            },
            length: 64
        );

    [Fact]
    public Task A_name_without_an_entry_is_none_and_no_failure() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                Assert.Null(await store.GetAsync("db"));
                Assert.False(await store.RemoveAsync("db"));
                Assert.Empty(await store.GetNamesAsync());

                // The control: the same three once there is an entry.
                await SetAsync(store, "db", 1);
                Assert.Null(await store.GetAsync("db2"));
                Assert.Equal(new byte[] { 1 }, await GetAsync(store, "db"));
                Assert.Single(await store.GetNamesAsync());
                Assert.True(await store.RemoveAsync("db"));
            }
        );

    [Fact]
    public Task The_list_leaves_out_what_is_another_programs() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                string[] others = [$"{application}2/other", $"{application}", $"x{application}/other"];
                try
                {
                    await SetAsync(store, "db", 1);
                    foreach (string target in others)
                    {
                        WriteAsAnotherProgram(target, NativeMethods.CRED_TYPE_GENERIC, "secret"u8);
                    }

                    Assert.Equal(new[] { "db" }, (await store.GetNamesAsync()).ToArray());

                    // The control: they are all there.
                    foreach (string target in others)
                    {
                        Assert.Equal(0, ErrorOfRead(CredentialVault.Session, target));
                    }
                }
                finally
                {
                    foreach (string target in others)
                    {
                        CredentialVault.Session.Delete(target);
                    }
                }
            }
        );

    // A password for a server, whose bytes Windows gives to no program. Windows refused one under
    // the name of a test's application (87), so the vault is asked itself, over the name of a server. The second name is of the
    // kind that cmdkey writes for a remote desktop.
    [Fact]
    public void The_list_of_the_vault_leaves_out_the_password_of_a_server()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string server = $"darkraise-{Guid.NewGuid():N}";
        string[] names = [$"{server}.example", $"TERMSRV/{server}"];
        try
        {
            int[] errors = [.. names.Select(static name => TryWriteAsAnotherProgram(name, DomainPassword, "p\0w\0"u8))];
            string? taken = names
                .Zip(errors)
                .Where(static one => one.Second == 0)
                .Select(static one => one.First)
                .FirstOrDefault();
            Assert.True(taken is not null, $"Windows took no server: {string.Join(", ", names.Zip(errors))}");
            WriteAsAnotherProgram($"{taken}/db", NativeMethods.CRED_TYPE_GENERIC, "secret"u8);

            Assert.Equal(0, CredentialVault.Session.List(taken + "*", out IReadOnlyList<string> targets));
            Assert.Equal(new[] { $"{taken}/db" }, targets.ToArray());

            // The control: it is there.
            Assert.Equal((DomainPassword, true, true, SessionPersistence), Describe(taken, DomainPassword));
        }
        finally
        {
            foreach (string name in names)
            {
                NativeMethods.CredDeleteW(name, DomainPassword, 0);
                CredentialVault.Session.Delete($"{name}/db");
            }
        }
    }

    [Fact]
    public Task An_entry_has_no_user_name_and_no_comment_also_in_place_of_one_that_had_both() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                string target = $"{application}/db";
                WriteAsAnotherProgram(target, NativeMethods.CRED_TYPE_GENERIC, [1, 0, 0xFF]);

                // What another program wrote is listed and read like our own.
                Assert.Equal(
                    (NativeMethods.CRED_TYPE_GENERIC, true, true, SessionPersistence),
                    Describe(target, NativeMethods.CRED_TYPE_GENERIC)
                );
                Assert.Equal(new[] { "db" }, (await store.GetNamesAsync()).ToArray());
                Assert.Equal(new byte[] { 1, 0, 0xFF }, await GetAsync(store, "db"));

                await SetAsync(store, "db", 2);
                await SetAsync(store, "new", 3);

                foreach (string name in new[] { "db", "new" })
                {
                    Assert.Equal(
                        (NativeMethods.CRED_TYPE_GENERIC, false, false, SessionPersistence),
                        Describe($"{application}/{name}", NativeMethods.CRED_TYPE_GENERIC)
                    );
                }

                Assert.Equal(new byte[] { 2 }, await GetAsync(store, "db"));
            }
        );

    [Fact]
    public Task Another_program_may_delete_an_entry_or_write_it_as_UTF_16() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                string target = $"{application}/db";
                await SetAsync(store, "db", [.. "pass"u8]);
                Assert.Equal("pass"u8.ToArray(), await GetAsync(store, "db"));

                // The bytes as they are, which are then no text in UTF-8 that a server would take.
                WriteAsAnotherProgram(target, NativeMethods.CRED_TYPE_GENERIC, "p\0a\0s\0s\0"u8);
                Assert.Equal("p\0a\0s\0s\0"u8.ToArray(), await GetAsync(store, "db"));

                Assert.True(NativeMethods.CredDeleteW(target, NativeMethods.CRED_TYPE_GENERIC, 0));
                Assert.Null(await store.GetAsync("db"));
                Assert.Empty(await store.GetNamesAsync());
                Assert.False(await store.RemoveAsync("db"));
            }
        );

    [Fact]
    public Task Many_calls_at_once_each_get_what_is_theirs() =>
        WithApplicationAsync(
            async (application, store) =>
            {
                const int count = 16;
                byte[][] secrets = [.. Enumerable.Range(0, count).Select(i => Enumerable.Repeat((byte)i, 100 + i).ToArray())];

                // Each its own entry, and one that all of them write.
                await Task.WhenAll(
                    Enumerable
                        .Range(0, count)
                        .Select(async i =>
                        {
                            await SetAsync(store, $"own{i:D2}", secrets[i]);
                            await SetAsync(store, "shared", secrets[i]);
                            Assert.Equal(secrets[i], await GetAsync(store, $"own{i:D2}"));
                            byte[]? shared = await GetAsync(store, "shared");
                            Assert.Contains(secrets, secret => shared.AsSpan().SequenceEqual(secret));
                            Assert.Contains($"own{i:D2}", await store.GetNamesAsync());
                        })
                );
                Assert.Equal(count + 1, (await store.GetNamesAsync()).Count);

                bool[] removed = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => store.RemoveAsync("shared").AsTask()));
                Assert.Single(removed, static isRemoved => isRemoved);
                Assert.Equal(count, (await store.GetNamesAsync()).Count);
            }
        );

    // A store over an application that nobody else has, whose entries are gone afterwards.
    private static async Task WithApplicationAsync(Func<string, WindowsSecretStore, Task> test, int length = 48)
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string application = $"Darkraise.Tests.{Guid.NewGuid():N}".PadRight(length, 'a');
        try
        {
            await test(application, new WindowsSecretStore(application, CredentialVault.Session));
        }
        finally
        {
            // Not through the store, whose exception would hide the first failure.
            CredentialVault.Session.List(application + "/*", out IReadOnlyList<string> targets);
            foreach (string target in targets)
            {
                CredentialVault.Session.Delete(target);
            }
        }
    }

    private static async Task SetAsync(WindowsSecretStore store, string name, params byte[] bytes)
    {
        using var secret = new RemoteSecret(bytes);
        await store.SetAsync(name, secret);
    }

    private static async Task<byte[]?> GetAsync(WindowsSecretStore store, string name)
    {
        using RemoteSecret? secret = await store.GetAsync(name);
        return secret?.Span.ToArray();
    }

    // As a program does that fills in what the vault leaves out.
    private static void WriteAsAnotherProgram(string target, uint type, ReadOnlySpan<byte> secret)
    {
        int error = TryWriteAsAnotherProgram(target, type, secret);
        Assert.True(error == 0, $"<{target}> of type {type}: Windows error {error}");
    }

    private static unsafe int TryWriteAsAnotherProgram(string target, uint type, ReadOnlySpan<byte> secret)
    {
        fixed (
            char* name = target,
                user = @"EXAMPLE\alice",
                comment = "from another program"
        )
        fixed (byte* blob = secret)
        {
            var credential = new NativeMethods.CREDENTIALW
            {
                Type = type,
                TargetName = (nint)name,
                Comment = (nint)comment,
                CredentialBlobSize = (uint)secret.Length,
                CredentialBlob = (nint)blob,
                Persist = SessionPersistence,
                UserName = (nint)user,
            };
            return ErrorOf(NativeMethods.CredWriteW(in credential, 0));
        }
    }

    private static unsafe (uint Type, bool HasUserName, bool HasComment, uint Persistence) Describe(string target, uint type)
    {
        int error = ErrorOf(NativeMethods.CredReadW(target, type, 0, out nint address));
        Assert.True(error == 0, $"<{target}> of type {type}: Windows error {error}");
        try
        {
            var credential = (NativeMethods.CREDENTIALW*)address;
            return (credential->Type, HasText(credential->UserName), HasText(credential->Comment), credential->Persist);
        }
        finally
        {
            NativeMethods.CredFree(address);
        }

        static bool HasText(nint text) => !string.IsNullOrEmpty(Marshal.PtrToStringUni(text));
    }

    // Writes an entry and says what Windows made of it: the errors of the write and of two reads, and the names in the list.
    private static string Describe(string application, string name, string other)
    {
        CredentialVault vault = CredentialVault.Session;
        string target = $"{application}/{name}";
        IReadOnlyList<string> targets = [];
        try
        {
            int written = vault.Write(target, "secret"u8);
            int listed = vault.List(application + "/*", out targets);
            string names = listed == 0 ? string.Join(", ", targets.Select(static found => $"<{found}>")) : $"error {listed}";
            return $"written {written}, listed [{names}], itself {ErrorOfRead(vault, target)}, <{other}> {ErrorOfRead(vault, other)}";
        }
        finally
        {
            // Also under the names that Windows gave it.
            foreach (string found in targets.Append(target).Append(other))
            {
                vault.Delete(found);
            }
        }
    }

    private static int ErrorOfRead(CredentialVault vault, string target)
    {
        int error = vault.Read(target, out RemoteSecret? secret);
        secret?.Dispose();
        return error;
    }

    private static byte[]? Read(CredentialVault vault, string target)
    {
        Assert.Equal(0, vault.Read(target, out RemoteSecret? secret));
        using (secret)
        {
            return secret?.Span.ToArray();
        }
    }

    // A name that nobody has, so nothing is read.
    [Fact]
    public void Each_import_that_reads_credentials_reaches_Windows()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string absent = $"Darkraise.Tests/{Guid.NewGuid():N}";

        int read = ErrorOf(NativeMethods.CredReadW(absent, NativeMethods.CRED_TYPE_GENERIC, 0, out _));
        int list = ErrorOf(NativeMethods.CredEnumerateW(absent + "/*", 0, out _, out _));

        Assert.Equal((NotFound, NotFound), (read, list));
    }

    private static int ErrorOf(bool succeeded) => succeeded ? 0 : Marshal.GetLastPInvokeError();
}
