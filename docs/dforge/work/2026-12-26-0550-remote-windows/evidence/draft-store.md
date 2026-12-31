# The draft of the secret store, held against its contract, today's tree and its users

Read, not compiled or run. Lines are the draft's, commit `ca8fc1c61`. Store = `src/Darkraise.Win32UI/Remote/WindowsSecretStore.cs`,
Vault = `src/Darkraise.Win32UI/Platform/Windows/Remote/CredentialVault.cs`, Sample = `tests/Darkraise.Core.Tests/Remote/SecretStoreSampleTests.cs`
(the same text is "Keeping secrets" in core's README). "Suspected": only Windows can decide.

## Faults

- **K1 High**, Sample:240-241, 246-250, 270, 288, contract "Documents": `entry` is set at each call, `typed` only when the user types, and all hosts of one callback share both (a jump host and
  its target; `SshHostResolver.AskPassword`). The user types the jump host's password, the target's stored one is returned: after the login the jump host's password is written over the target's
  good one and is sent to the target next time. When both are typed, the first is never offered. Mend: keep each typed secret with its own entry (a dictionary), offer each.
- **K2 High**, Sample:246-257, 271-278: a stored password that the server refused stays when the user does not want the new one kept, or when the write fails, and is sent first at each later login.
  Over `SshReconnectingConnection` `Attempt` begins at 1 at each reconnect, so it goes out at each one while the login succeeds in the end: accounts and addresses get locked. The contract is
  silent. Mend: remember per entry that it was refused, do not return it again, and `RemoveAsync` it when another password let the user in and is not kept.
- **K3 Medium**, Sample:259, 288: what is typed at a later reconnect is never offered and stays in memory to the end; who has no store is asked at each reconnect. Mend: the README shows a holder of
  the accepted secret for the connection's life, and says to return null when nobody is there.
- **K4 Medium**, Sample:246: an expired password. The stored one is accepted, `ChangePassword` gives a new one, `typed` is null: nothing is kept, and the old one is sent next time.
  Mend: the sample puts a copy of the new one into the same pair of entry and secret.
- **K5 Medium**, core README: "keep it only when `Info.AuthenticationMethod` is `password`". That is the last method only: with password and then a code nothing is ever kept. The sample checks
  nothing, so a refused password is offered when a key lets the user in. Mend: look in `Info.AuthenticationAttempts` for a password `Accepted` or `PartiallyAccepted`.
- **K6 Medium**, contract "Secret storage" (the proxies' `Credentials`): that callback has no attempt number. A stored wrong password fails every connect with `RemoteAuthenticationException` and
  the user is never asked. Mend: README and sample: after that exception with the proxy as `Endpoint` skip the entry and ask; put the user name into the entry's name.
- **K7 Medium**, core README, the passphrase "kept in the same way": a path can hold `?` (`\\?\`) or pass 512 characters; the `ArgumentException` leaves the callback and ends the login. With
  `SshPublicKeyAuthentication` a login does not prove the passphrase. Mend: say that only a returned `SshPrivateKey.LoadAsync` proves it; escape the path; a sample.
- **K8 Medium**, Sample:242: servers that take the password by keyboard-interactive only never get the stored one, and the text does not say so. It must not answer any prompt, which may ask for a
  code. Mend: one paragraph with what a program may match (one hidden prompt, the first round).
- **K9 Medium, suspected**, rule 23, Win32UI README: users are sent to the Control Panel. Its editor is believed to write UTF-16, the store hands bytes on as they are: an edited password is
  wrong. Mend: write "delete it there, change it in the application"; look once by hand.
- **K10 Low**, Win32UI README sample: `RemoteText.Escape(name)` cuts at 256 characters, names have 512. Mend: `RemoteText.Escape(name, 512)`.
- **K11 Low**, rule 22: `Deploy` and `deploy` of a Unix host share an entry. Documented. Mend: none, or escape capitals.
- **K12 Low, suspected**, Store:206-222: spaces at the ends of a name are let in; only the fake shows that `a` and `a ` are two entries. A real test decides.
- **K13 Low, suspected**, Store:59: `:` and `=` are let in; Windows also writes targets as `namespace:attribute=target`, so `LegacyGeneric:target=x` may mean another's entry. Same.
- **K14 Low**, `IRemoteSecretStore.SetAsync`: of two calls for one name that are not awaited the older may win. Mend: a sentence in its documentation.
- **K15 Low**, Sample:270: one private address behind two jump hosts is one entry. Mend: a sentence: put the route into the name.

Traced and right: cancelled calls; a disposed secret; clearing before `CredFree`; no roaming; 1312; the struct's layout.

## Tests that prove too little

- `WindowsSecretStoreTests.A_name_is_compared_without_regard_to_case`, `.An_empty_secret_is_kept_and_is_not_none`,
  `.A_name_may_hold_everything_else_and_512_characters`: they prove the fake's dictionary.
- `WindowsSecretStoreTests.What_an_application_keeps_stays_beyond_the_logon_session`, `CredentialVaultTests.Only_the_vault_of_the_tests_forgets_at_the_end_of_the_session`: they compare
  constants; none reads `Persist`, `UserName` or `Comment` back.
- `CredentialVaultTests.Windows_keeps_a_generic_credential_without_a_user_name`: skipped off the runner; never writes in another case; takes any error for the secret that is too long.
- `CredentialVaultTests.The_store_keeps_its_secrets_in_the_credential_manager`: `RemoveAsync` in `finally` throws when the store fails and hides the first failure.
- `NativeStructTests.Each_import_that_reads_credentials_reaches_Windows`: passes with 1312 too, and never reaches `CredWriteW`, `CredDeleteW` or `CredFree`.
- `WindowsSecretStoreTests.A_message_escapes_what_would_reorder_it`: `get` only.
- `SecretStoreSampleTests.What_the_user_does_not_want_kept_is_not`: begins with an empty store, so misses K2.
- `SecretStoreSampleTests.A_login_that_fails_changes_nothing_in_the_store`: takes the refused password left in the store for right (K2).
- All of `SecretStoreSampleTests`: one host, one login method, no reconnect.

## Flows

| Id | Flow or failure | Rules | The draft's tests | To write |
|---|---|---|---|---|
| V1 | Keep, read, list, remove | 23 | runner CredentialVaultTests.The_store_keeps_its_secrets_in_the_credential_manager | real: the same, not skipped |
| V2 | A newer secret replaces the old one | 23 | fake WindowsSecretStoreTests.A_secret_is_kept_under_the_application_and_the_name_until_it_is_removed | real: a shorter one |
| V3 | The name in another case | 22 | fake WindowsSecretStoreTests.A_name_is_compared_without_regard_to_case | real: write twice, one entry |
| V4 | An empty secret | 23 | fake WindowsSecretStoreTests.An_empty_secret_is_kept_and_is_not_none | real: empty, not null |
| V5 | A secret of 2,560 bytes, and of one more | 22 | fake WindowsSecretStoreTests.A_secret_has_at_most_2560_bytes | real: 2,560 bytes come back |
| V6 | A name that is refused | 22 | fake WindowsSecretStoreTests.A_name_that_the_rules_refuse_never_reaches_the_vault | |
| V7 | Slash, backslash, colon, other scripts, 512 characters | 22 | fake WindowsSecretStoreTests.A_name_may_hold_everything_else_and_512_characters | real: each name |
| V8 | Spaces at the ends of a name (K12) | 22 | | real: `a`, `a ` and ` a` are three entries |
| V9 | An application's name that is refused | 23 | fake WindowsSecretStoreTests.An_application_has_1_to_64_characters_and_no_slash_wildcard_or_control_character | |
| V10 | An application with `:` or `=` (K13) | 23 | | real: only its own entries |
| V11 | No entry of that name | 24 | runner CredentialVaultTests.Windows_keeps_a_generic_credential_without_a_user_name | real: null, false, empty list |
| V12 | The list holds all that the store wrote | 23 | | real: 100 entries, odd names among them |
| V13 | The list with other programs' entries | 23 | fake CredentialVaultTests.A_list_gives_the_generic_targets_and_clears_every_secret | real: `App` beside `App2` |
| V14 | Another program wrote the entry | 23 | | real: its bytes come back; `SetAsync` replaces it, user name and comment too |
| V15 | The user edits or deletes it in the Control Panel (K9) | 23 | | device: delete gives null; what an edit leaves |
| V16 | It is there after logging off and a restart | 23 | | runner: `Persist` 2 read back; device: a restart |
| V17 | It does not roam | 23 | | runner: as V16 |
| V18 | Logon without a store (1312) | 24 | fake WindowsSecretStoreTests.A_vault_that_fails_is_an_exception_with_the_number_and_never_none | device: over SSH |
| V19 | Cancelled before it starts | 26 | fake WindowsSecretStoreTests.A_call_cancelled_before_it_starts_never_reaches_the_vault | |
| V20 | Cancelled while it runs | 26 | fake WindowsSecretStoreTests.A_call_runs_off_the_callers_thread_and_ends_once_it_was_started | |
| V21 | Secret disposed before the call | 25 | fake WindowsSecretStoreTests.A_secret_disposed_before_the_call_runs_leaves_the_entry_as_it_was | |
| V22 | Secret disposed during the call | 25 | fake WindowsSecretStoreTests.A_secret_disposed_while_it_is_copied_leaves_the_entry_as_it_was | |
| V23 | The store's copy is cleared | 25 | fake WindowsSecretStoreTests.The_copy_handed_to_windows_is_cleared_and_the_secret_stays_the_callers | |
| V24 | Windows' copy is cleared | 25 | fake CredentialVaultTests.A_secret_is_taken_out_of_windows_memory_and_cleared_there | |
| V25 | Many calls at once | 22 | | real: 50 names; one name read while written |
| V26 | Login, nothing stored; stored and right; stored and wrong | Doc | core SecretStoreSampleTests.A_password_is_asked_for_only_when_none_is_stored_or_the_stored_one_is_refused | |
| V27 | Login, refused, the user keeps nothing (K2) | Doc | | core: the refused one is gone and not sent again |
| V28 | Login, typed wrong, then right | Doc | core SecretStoreSampleTests.The_password_that_let_the_user_in_is_kept_and_not_one_before_it | |
| V29 | Login, nobody to ask | Doc | | core: null at attempt 2, one password sent |
| V30 | Login that fails | Doc | core SecretStoreSampleTests.A_login_that_fails_changes_nothing_in_the_store | |
| V31 | Login, the store fails | Doc | core SecretStoreSampleTests.A_store_that_fails_costs_neither_the_login_nor_the_session | |
| V32 | Login cancelled while the user types | Doc | core SecretStoreSampleTests.A_password_that_is_typed_after_the_connect_was_cancelled_is_cleared | |
| V33 | Login over a jump host (K1) | Doc | | core: two hosts, each password under its own entry |
| V34 | Reconnect with a wrong stored password (K2, K3) | Doc | | core: three reconnects, it is sent once |
| V35 | Expired password (K4) | Doc | | core: the new one is kept |
| V36 | Password and a second factor (K5) | Doc | | core: kept; not offered when only a key let the user in |
| V37 | Password by keyboard-interactive (K8) | Doc | | core: a prompt for a code never gets the stored one |
| V38 | Passphrase: none, right, wrong, odd path (K7) | Doc | fake RemoteReadmeTests.A_passphrase_is_kept_listed_read_and_removed | core: `LoadAsync` with each |
| V39 | Proxy password: right, wrong (K6) | Doc | | core: after the refusal the user is asked, for SOCKS5 and HTTP |

## Gaps

| Rule | What has to be shown |
|---|---|
| 22 | Windows itself compares without regard to case when it writes, also outside ASCII |
| 22 | The longest target, 64 + 1 + 512 characters, is written, listed and removed |
| 23 | `UserName` and `Comment` are null, `Type` is generic, read back from Windows |
| 23 | The product's `Persist` is 2 in the credential that Windows returns |
| 23 | A store whose application is written in another case sees the same entries |
| 24 | The message of set and remove is escaped too |
| 25 | The bytes are cleared when making the `RemoteSecret` throws |
| 26 | Nothing is logged |

## Faults to plant

`V22` in the last column is the test that stands in that row of Flows.

| Rule | The fault | File, the text that stands there once | Tests that go red |
|---|---|---|---|
| 25 | No second look at the secret | Store `_ = secret.Span;` | V22 |
| 25 | The copy is not cleared | Store `CryptographicOperations.ZeroMemory(copy);` | V23 |
| 25 | Windows' copy is not cleared | Vault `CryptographicOperations.ZeroMemory(blob);` | V24 |
| 25 | A list's are not | Vault `CryptographicOperations.ZeroMemory(BlobOf(entries[i]));` | V13 |
| 23 | Every type is listed | Vault `entries[i]->Type == NativeMethods.CRED_TYPE_GENERIC` | V13 |
| 23 | Kept for the session only | Vault `new(NativeMethods.CRED_PERSIST_LOCAL_MACHINE)` | CredentialVaultTests.Only_the_vault_of_the_tests_forgets_at_the_end_of_the_session |
| 23 | A slash is let in | Store `application.Contains('/')` | V9 |
| 22 | Wildcards are let in | Store `c is '*' or '?'` | V6 |
| 22 | No limit | Store `if (secret.Length > MaxSecretLength)` | V5 |
| 24 | 1312 reads as none | Store `NotFound => null,` | V18 |
| 24 | A failed list is empty | Store `throw Failure("The names of the secrets could not be read", error);` | V18 |
| 26 | Set ignores the token | Store `Task.Run(() => Write(name, target, secret), cancellationToken)` | V19 |
| Doc | The stored one at each attempt | Sample `if (request.Attempt == 1)` | V26, `RemoteReadmeTests.Readme_sample_equals_the_test_body` |

## The quick program

- Product: `src/Darkraise.Win32UI/Remote/**`, `src/Darkraise.Win32UI/Platform/Windows/Remote/**`.
- `src/Darkraise.Win32UI/Core`, `NativeMethods.*.cs`: `Advapi32`, `Advapi32.Credentials`, `Crypt32`, `Kernel32`, `Kernel32.Comm`, `Kernel32.FileMapping`, `Kernel32.Processes`,
  `Kernel32.ProcessMemory`, `User32.CopyData`, `User32.Windows`; and `NativeConstants.cs`, `NativeStructs.cs`, `NativeStructs.User32.cs`.
- Tests: `tests/Darkraise.Win32UI.Tests/Remote/**`, `tests/Darkraise.Win32UI.Tests/Automation/Windows/PumpedTestWindow.cs`, `tests/Darkraise.Tests/Remote/Guards/RemoteSurfaceRules.cs`.
- Package: `Microsoft.Extensions.TimeProvider.Testing` 10.0.0. By name, `Darkraise.Testing` has every xUnit member used, and no internal of core is used; overloads: only a build shows.

What will not work there:

- `RemoteSurfaceRules.IsOurs` wants an assembly name that starts with `Darkraise`, else S2, S4, S6 and S10 check nothing. Name it `Darkraise.Win32UI.Remote.Dev`. Not `Darkraise.Win32UI.Tests`:
  core grants that name its internals, which hides a wrong use.
- `RemoteMarkingTests.Each_type_and_each_public_member_is_documented` reads the assembly's `.xml`: `GenerateDocumentationFile` on, CS1591 off for the tests.
- `IsAotCompatible` warns at the tests' reflection: off there. `NoWarn` DRREMOTE001, which the tests need, hides a type without its mark. So the
  analyzers' pass compiles the product half alone, with neither.
- `tools/remote-check.sh`: `is_fresh` and `project_of` know `src/<project>` only; `tools/tests/test_remote_check.py` has fixed lists to extend. It runs on Windows only.

## What turns red in today's tree

- `tests/Darkraise.Core.Tests/Remote/RemoteReadmeTests.cs`: `Every_sample_of_the_readme_has_a_test_body`, `Readme_sample_equals_the_test_body`,
  until the row `secret-login` is in. The draft's change applies.
- `tests/Darkraise.Win32UI.Tests/Imaging/Architecture/WindowsImagingAssemblyTests.cs`: `CallsOnlyWindowsSystemLibraries`, until `crypt32` is in.
  The draft's change applies, as does that of the `.csproj`.
- Gate 19 in `docs/dforge/gates.md`, `tools/tests/test_remote_gates_acceptance.py`, `tools/tests/test_remote_test_servers_qa_acceptance.py`: the draft's
  texts do not apply. Change `Paths`, `Applies` and the last clause in all three, and keep today's words on SHA-1 and CBC.
- `CLAUDE.md`: does not apply; its lines go to the guides of `src/Darkraise.Win32UI`, `src/Darkraise/Remote` and `docs/guides/projects.md`, within the limits of `tools/tests/test_guides.py`.
- Core's README: does not apply as a whole ("Old servers" is not there); its own paragraphs still fit. The Win32UI README's applies.
- Green by reading: `Win32UINativeReferenceTests`, `InteropDeclarationTests`, `CoreTestsPartsTests`, the core surface rules on `IRemoteSecretStore`.
