using System.ComponentModel;
using System.Globalization;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class WindowsSecretStoreTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task A_secret_is_kept_under_the_application_and_the_name_until_it_is_removed()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);

        Assert.Null(await store.GetAsync("alice@db.example:22"));
        Assert.False(await store.RemoveAsync("alice@db.example:22"));
        Assert.Empty(await store.GetNamesAsync());

        await SetAsync(store, "alice@db.example:22", 0x00, 0xC3, 0xA9, 0xFF);
        Assert.Equal(new byte[] { 0x00, 0xC3, 0xA9, 0xFF }, vault.Find("Example/alice@db.example:22"));
        Assert.Equal(new byte[] { 0x00, 0xC3, 0xA9, 0xFF }, await GetAsync(store, "alice@db.example:22"));

        await SetAsync(store, "alice@db.example:22", 0x61);
        Assert.Equal(new byte[] { 0x61 }, await GetAsync(store, "alice@db.example:22"));
        Assert.Equal(new[] { "alice@db.example:22" }, (await store.GetNamesAsync()).ToArray());

        Assert.True(await store.RemoveAsync("alice@db.example:22"));
        Assert.Null(await store.GetAsync("alice@db.example:22"));
        Assert.Null(vault.Find("Example/alice@db.example:22"));
    }

    [Fact]
    public async Task A_name_is_compared_without_regard_to_case()
    {
        var store = new WindowsSecretStore("Example", new FakeCredentialVault());

        await SetAsync(store, "Alice@DB.example", 1);
        await SetAsync(store, "alice@db.EXAMPLE", 2);

        Assert.Equal(new byte[] { 2 }, await GetAsync(store, "ALICE@db.example"));
        Assert.Single(await store.GetNamesAsync());
        Assert.True(await store.RemoveAsync("alice@db.example"));
    }

    [Fact]
    public async Task An_application_in_another_case_has_the_same_entries()
    {
        var vault = new FakeCredentialVault();
        await SetAsync(new WindowsSecretStore("Example", vault), "db", 1);
        var other = new WindowsSecretStore("EXAMPLE", vault);

        Assert.Equal(new byte[] { 1 }, await GetAsync(other, "db"));
        Assert.Equal(new[] { "db" }, (await other.GetNamesAsync()).ToArray());
        Assert.True(await other.RemoveAsync("db"));
        Assert.Null(vault.Find("Example/db"));
    }

    [Fact]
    public async Task An_empty_secret_is_kept_and_is_not_none()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);

        await SetAsync(store, "empty");

        Assert.Equal(Array.Empty<byte>(), vault.Find("Example/empty"));
        Assert.Equal(Array.Empty<byte>(), await GetAsync(store, "empty"));
    }

    [Fact]
    public async Task The_names_are_this_applications_in_ordinal_order_without_those_that_it_would_refuse()
    {
        var vault = new FakeCredentialVault();
        foreach (
            string target in new[]
            {
                "Example/zoe@db",
                "EXAMPLE/Zoe@web",
                "Example/a/b",
                "Example/\u00E9mile",
                "Example/10",
                "Example/9",
                "Example/" + new string('n', 512),
                // Refused as a name: nothing, a wildcard, a control character of either set, and 513 characters.
                "Example/",
                "Example/a*",
                "Example/a?",
                "Example/a\nb",
                "Example/a\u009Bb",
                "Example/" + new string('n', 513),
                // Another application's.
                "Example2/other",
                "Exampl/other",
            }
        )
        {
            vault.Put(target, 1);
        }

        IReadOnlyList<string> names = await new WindowsSecretStore("Example", vault).GetNamesAsync();

        Assert.Equal(new[] { "10", "9", "Zoe@web", "a/b", new string('n', 512), "zoe@db", "\u00E9mile" }, names.ToArray());
        Assert.Equal(new[] { "list Example/*" }, vault.Calls.ToArray());
    }

    [Fact]
    public async Task A_name_that_the_rules_refuse_never_reaches_the_vault()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);
        var wrong = new List<string>();
        foreach (
            string name in new[] { "", "a*", "*", "wh?t", "a\0", "a\tb", "a\r\nb", "\u007F", "\u0085", new string('n', 513) }
        )
        {
            foreach (string call in new[] { "get", "set", "remove" })
            {
                Exception? thrown = await Record.ExceptionAsync(() => CallAsync(store, call, name));
                if (thrown is not ArgumentException { ParamName: "name" })
                {
                    wrong.Add($"{call} of {RemoteText.Escape(name, 8)}: {thrown?.GetType().Name ?? "no exception"}");
                }
            }
        }

        Assert.Empty(wrong);
        Assert.Empty(vault.Calls);
    }

    // Windows took "a:target=b" behind an application and did not list it there, so it keeps it as another name.
    [Fact]
    public async Task A_name_does_not_hold_what_Windows_takes_for_the_end_of_a_namespace()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);
        foreach (string name in new[] { "a:target=b", "a:TARGET=b", ":target=" })
        {
            foreach (string call in new[] { "get", "set", "remove" })
            {
                ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() => CallAsync(store, call, name));
                Assert.Equal("name", refused.ParamName);
                Assert.Contains("':target='", refused.Message, StringComparison.Ordinal);
            }
        }

        Assert.Empty(vault.Calls);
        vault.Put("Example/a:target=b", 1);
        vault.Put("Example/a:target", 1);
        Assert.Equal(new[] { "a:target" }, (await store.GetNamesAsync()).ToArray());
    }

    [Fact]
    public async Task A_name_may_hold_everything_else_and_512_characters()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);
        foreach (
            string name in new[] { "a", " ", "/", @"DOMAIN\alice@db", "[2001:db8::1]:22", "\u540D\u524D", new string('n', 512) }
        )
        {
            await SetAsync(store, name, 7);

            Assert.Equal(new byte[] { 7 }, vault.Find("Example/" + name));
            Assert.Equal(new byte[] { 7 }, await GetAsync(store, name));
        }
    }

    [Fact]
    public void An_application_has_1_to_64_characters_and_no_slash_wildcard_or_control_character()
    {
        var vault = new FakeCredentialVault();
        foreach (string application in new[] { "", "a/b", "/", "a*", "a?", "a\nb", "\u009B", new string('a', 65) })
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() => new WindowsSecretStore(application, vault));
            Assert.Equal("application", refused.ParamName);
        }

        foreach (string application in new[] { "a", @"Example\Terminal 2", new string('a', 64) })
        {
            Assert.Equal(application, new WindowsSecretStore(application, vault).Application);
        }
    }

    // Windows finds an entry "LegacyGeneric:target=a/b" as "a/b" too, so it would be one of the application "a".
    [Fact]
    public void An_application_does_not_hold_what_Windows_takes_for_the_end_of_a_namespace()
    {
        var vault = new FakeCredentialVault();
        foreach (string application in new[] { "LegacyGeneric:target=a", "legacygeneric:TARGET=a", "a:Target=", ":target=" })
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() => new WindowsSecretStore(application, vault));
            Assert.Equal("application", refused.ParamName);
            Assert.Contains("':target='", refused.Message, StringComparison.Ordinal);
        }

        foreach (string application in new[] { "a:b=c", "target=a", "a:target", "a:target =", ":target:=" })
        {
            Assert.Equal(application, new WindowsSecretStore(application, vault).Application);
        }
    }

    [Fact]
    public void What_an_application_keeps_stays_beyond_the_logon_session()
    {
        // The constructor asks Windows nothing.
        Assert.Same(CredentialVault.Computer, new WindowsSecretStore("Darkraise.Tests").Vault);
    }

    [Fact]
    public async Task A_null_is_refused()
    {
        var store = new WindowsSecretStore("Example", new FakeCredentialVault());
        using RemoteSecret secret = RemoteSecret.FromText("s");

        Assert.Throws<ArgumentNullException>(() => new WindowsSecretStore(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.GetAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.SetAsync(null!, secret));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.SetAsync("a", null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.RemoveAsync(null!));
    }

    [Fact]
    public async Task A_secret_has_at_most_2560_bytes()
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);
        byte[] longest = [.. Enumerable.Range(0, 2560).Select(i => (byte)(i % 251))];

        await SetAsync(store, "key", longest);
        ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() => SetAsync(store, "key", [.. longest, 1]));

        Assert.Equal(2560, WindowsSecretStore.MaxSecretLength);
        Assert.Equal("secret", refused.ParamName);
        Assert.Contains("2560", refused.Message, StringComparison.Ordinal);
        Assert.Equal(longest, vault.Find("Example/key"));
        Assert.Equal(new[] { "write Example/key" }, vault.Calls.ToArray());
    }

    [Theory]
    [InlineData("get", 5)]
    [InlineData("set", 5)]
    [InlineData("remove", 5)]
    [InlineData("names", 5)]
    [InlineData("get", 1312)]
    [InlineData("set", 1312)]
    [InlineData("remove", 1312)]
    [InlineData("names", 1312)]
    [InlineData("set", 1168)]
    public async Task A_vault_that_fails_is_an_exception_with_the_number_and_never_none(string call, int error)
    {
        var store = new WindowsSecretStore("Example", new FakeCredentialVault { Error = error });

        RemoteException failed = await Assert.ThrowsAsync<RemoteException>(() => CallAsync(store, call, "alice@db"));

        Assert.False(failed.IsTransient);
        Assert.Null(failed.Endpoint);
        Win32Exception inner = Assert.IsType<Win32Exception>(failed.InnerException);
        Assert.Equal(error, inner.NativeErrorCode);
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"Windows error {error}"),
            failed.Message,
            StringComparison.Ordinal
        );
        // Windows' own text is in the language of the system.
        Assert.DoesNotContain(inner.Message, failed.Message, StringComparison.Ordinal);
        Assert.Equal(call != "names", failed.Message.Contains("\"alice@db\"", StringComparison.Ordinal));
        Assert.Equal(error == 1312, failed.Message.Contains("no credential store", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("remove")]
    public async Task A_message_escapes_what_would_reorder_it(string call)
    {
        var store = new WindowsSecretStore("Example", new FakeCredentialVault { Error = 5 });

        RemoteException failed = await Assert.ThrowsAsync<RemoteException>(() => CallAsync(store, call, "a\u202Eb"));

        Assert.Contains(@"""a\u202Eb""", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_secret_disposed_before_the_call_runs_leaves_the_entry_as_it_was()
    {
        var vault = new FakeCredentialVault();
        vault.Put("Example/db", 1, 2, 3);
        var store = new WindowsSecretStore("Example", vault);
        RemoteSecret secret = RemoteSecret.FromText("new");
        secret.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.SetAsync("db", secret));

        Assert.Equal(new byte[] { 1, 2, 3 }, vault.Find("Example/db"));
        Assert.Empty(vault.Calls);
    }

    [Fact]
    public async Task A_secret_disposed_while_it_is_copied_leaves_the_entry_as_it_was()
    {
        var vault = new FakeCredentialVault();
        vault.Put("Example/db", 1, 2, 3);
        RemoteSecret secret = RemoteSecret.FromText("new");
        byte[]? copy = null;
        var store = new WindowsSecretStore("Example", vault)
        {
            CopiedForTests = copied =>
            {
                copy = copied;
                secret.Dispose();
            },
        };

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.SetAsync("db", secret));

        Assert.Equal(new byte[] { 1, 2, 3 }, vault.Find("Example/db"));
        Assert.Empty(vault.Calls);
        Assert.Equal(new byte[3], copy);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task The_copy_handed_to_windows_is_cleared_and_the_secret_stays_the_callers(int error)
    {
        byte[]? copy = null;
        byte[]? before = null;
        var store = new WindowsSecretStore("Example", new FakeCredentialVault { Error = error })
        {
            CopiedForTests = copied =>
            {
                copy = copied;
                before = [.. copied];
            },
        };
        using RemoteSecret secret = RemoteSecret.FromText("s3cret");

        Exception? thrown = await Record.ExceptionAsync(async () => await store.SetAsync("db", secret));

        if (error == 0)
        {
            Assert.Null(thrown);
        }
        else
        {
            Assert.IsType<RemoteException>(thrown);
        }

        Assert.Equal("s3cret"u8.ToArray(), before);
        Assert.Equal(new byte[6], copy);
        Assert.Equal("s3cret"u8.ToArray(), secret.Span.ToArray());
    }

    // The vault blocks, as Windows may, until the test lets it go. A store that asked it on the caller's thread would come
    // back only then, with a task that is done.
    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("remove")]
    [InlineData("names")]
    public async Task A_call_runs_off_the_callers_thread_and_ends_once_it_was_started(string call)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        var vault = new FakeCredentialVault
        {
            Entered = () =>
            {
                entered.TrySetResult();
                release.Wait(Limit);
            },
        };
        vault.Put("Example/db", 1);
        using var cancellation = new CancellationTokenSource();

        Task running = CallAsync(new WindowsSecretStore("Example", vault), call, "db", cancellation.Token);
        bool wasDone;
        try
        {
            await entered.Task.WaitAsync(Limit);
            wasDone = running.IsCompleted;
            await cancellation.CancelAsync();
        }
        finally
        {
            release.Set();
        }

        await running.WaitAsync(Limit);
        Assert.False(wasDone);
        Assert.Single(vault.Calls);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("remove")]
    [InlineData("names")]
    public async Task A_call_cancelled_before_it_starts_never_reaches_the_vault(string call)
    {
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CallAsync(store, call, "db", new CancellationToken(canceled: true))
        );

        Assert.Empty(vault.Calls);
    }

    private static async Task CallAsync(
        WindowsSecretStore store,
        string call,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        switch (call)
        {
            case "get":
                (await store.GetAsync(name, cancellationToken))?.Dispose();
                break;
            case "set":
                using (RemoteSecret secret = RemoteSecret.FromText("new"))
                {
                    await store.SetAsync(name, secret, cancellationToken);
                }

                break;
            case "remove":
                await store.RemoveAsync(name, cancellationToken);
                break;
            case "names":
                await store.GetNamesAsync(cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(call), call, "No such call.");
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
}
