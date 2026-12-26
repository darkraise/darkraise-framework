# Public API: Agent, Authentication, Keys, KnownHosts, Transport

Read in today's code unless a line says "paper". Paths are under `src/Darkraise/Remote/Ssh/`. "Additive" = can come after the freeze without a break.

## 1. Counts

| Folder | Public types | Members | Without `///` |
|---|---|---|---|
| Agent | 5 | 15 | 0 |
| Authentication | 13 | 55 | 0 |
| Keys | 14 | 79 | 0 |
| KnownHosts | 5 | 23 | 0 |
| Transport | 6 | 46 | 0 |
| **All** | **43** | **218** | **0** |

Types: `git grep -nE '^public (static |sealed |abstract |partial )*(class|record|interface|enum|struct)' -- <the five folders> | wc -l`. Members: a throwaway Python script: `public` and `protected` lines, enum and interface members inside public types, with or without a `///` above. Compiler-made members are not counted.

## 2. Change, or keep though doubtful

Uses = matching lines in src (without `///`) / tests / README. No sample uses the module.

| Id | Today | Should be | Why | Uses | Severity |
|---|---|---|---|---|---|
| AA-1 | `KnownHostsVerifier` asks about a changed key as about a new one | `public bool AskAboutChangedKeys { get; init; }`, default false: refused without a question | Owner's decision (paper: programme design.md:91-93). The name there, `AsksAboutChangedKeys`, would be the only setting in the third person: `HashNewHosts`, `AllowUnapplied`, `FollowLinks` | section 5 | High |
| AA-2 | Paper, `api-changes.md` Q1: "`KnownHostsFile.RemoveAsync` is the way after a real change" | README and `SshHostKeyException` say: after a person's yes `file.AddAsync(refused.Context.Endpoint, refused.Context.Key, hashHost)` | `RemoveAsync` drops the keys of all types, and the next connect is a first contact with whoever answers then. If the old key stands in one of the `ReadOnlyFiles`, the host stays `Changed`: a dead end. `AddAsync` stores the very key the person saw and works in both cases (`KnownHostsFileFinding.Status`: known beats changed) | README names neither today | High |
| AA-3 | `SshHostKeyException` has `Context` and `Status` | also `public IReadOnlyList<SshPublicKey> KnownKeys { get; }`, never null; the message names each known key's fingerprint and `file:line` | With AA-1 no prompt brings `HostKeyPrompt.KnownKeys` any more. Only a revoked key's message names a line. An application of `SshHostResolver` cannot learn which file the lines chose | made in 6 places / 4 / – | High, with AA-1 |
| AA-4 | `SshCertificate.IsVerified { get; }` | `IsSignatureVerified` | True for any certificate that somebody signed with an authority of their own; in a dialog "verified" reads as trusted | 2/29/1 | Medium |
| AA-5 | `SshKeyError.Malformed` for an RSA key under 1,024 bits (`Keys/SshPublicKeyRsa.cs:47-58`) | new last member `TooSmall` | The key is sound and too short; `TooLarge` exists. Only the text and the internal `ShortRsaKeySize` say it, and another reason later changes behaviour. Pinned by `RsaSha1Tests.A_key_below_1024_bits_is_none` and `SshPublicKeyTests.Anything_but_the_one_encoding_of_a_key_is_refused` (row 1,023 bits) | 1 throw/2/1 | Medium |
| AA-6 | `SshPublicKeyAuthentication(IReadOnlyList<string> keyFiles, …)` keeps a relative path and reads it at each connect | `Path.GetFullPath` in the constructor; `SshPassphraseRequest.Path` is then the full path | `KnownHostsFile` and `SshConfiguration` complete theirs when made. After a change of the current directory a reconnect reads another | 1 line, 2 texts | Low |
| AA-7 | `HostKeyContext` does not say how the host signed | `public SshSignatureAlgorithm? HostKeyAlgorithm { get; init; }` | `deferred.md` item 3, section 5. Additive | 1 place fills it | Low |
| AA-8 | `HostKeyStatus.Revoked`: "The key was withdrawn" | "…, or the authority that its certificate names" | `KnownHostsJudgement.cs:27-29` gives it for both | text | Low |
| AA-9 | `HostKeyContext.CheckCertificate(IReadOnlyList<SshPublicKey> authorities, DateTimeOffset now)` | say that it knows of no revocation: refuse a revoked key first, leave revoked authorities out | A verifier of an application forgets it silently | text | Low |
| AA-10 | `HostCertificateProblem`: "the first of them, in the order they have here" | "the first that the check meets" | A new problem can only be appended (values are compiled into callers), so the order would stop being true. `CertificateCheckTests` walks the enum | text, 1 test | Low |
| AA-11 | `KnownHostsFile.AddAsync(…, bool hashHost, CancellationToken cancellationToken = default)` | `bool hashHost = false` | AA-2 makes applications call it; `HashNewHosts` has that default. Additive | 0/28/0 | Low |
| AA-12 | `SshAlgorithms.Modern` documents its lists as a fact | "A later version may drop or add one; who needs fixed lists sets them" | Stands only on paper (part 11's contract, rule 41) | text | Low |
| AA-13 | `SshAgentConnector.NamedPipe(string name)` is silent about other systems | "Elsewhere it is a Unix socket in the folder for temporary files, which any user may have made: use `UnixSocket`" | A false agent learns user and host. Tests run it on Linux, so text and no throw | text | Low |

Keep though doubtful:

- **`HostKeyDecision.AcceptCertificate`**: a verifier that forgets the name takes any host of the authority for any other, and `SshTransportHandshake.FindFlaw` (95-110) lets `WrongHost` pass without a log line. A check there would break the documented alias pattern `context with { Endpoint = alias }`. The documentation warns; add a log line.
- **`SshAlgorithmException.Kind == HostKey` for a key that is too short**: the lists then have an algorithm in common and only the text has the size. A size is additive.
- **`HostKeyContext.AllowsBareKey` is internal**: an application's verifier may ask a person about a key that the connection then refuses, under a policy that it narrowed itself. Additive.
- **`SshAuthenticationAttempt.WhyNotTried`** also holds the sentence of `NotSigned`. The key file's path is in that text alone; additive.
- **Internal constructors of exceptions and `SshAgentIdentity`**: no application can make one for its tests. Ruling API-27 (paper): additive.

## 3. Fine as they are

- Agent: `SshAgentClient` (it only lists keys, which is how an application fills `OnlyKeys`), `SshAgentIdentity`, `SshAgentException`, `SshAgentError`.
- Authentication: all but AA-6; `SshAuthenticationMethod` has a `private protected` constructor and can grow.
- Keys: `SshPublicKey`, `SshPrivateKey` (private half unreachable, whoever loads it disposes it), `SshPassphraseRequest`, `SshKeyException`, `SshCertificateRole`, `SshSignatureAlgorithm`.
- KnownHosts: `HostKeyAnswer`, `HostKeyPrompt`.
- Transport: `SshAlgorithmException`, `SshAlgorithmKind`, `SshCipherAlgorithm`, `SshKeyExchangeAlgorithm`, `SshMacAlgorithm`.
- No secret found in a record, `ToString` or message. Positional records grow by `init` members, as three have, never by a parameter.

Seen independently of list D: **33**, the default body of `IHostKeyVerifier.GetKnownKeyTypesAsync`: a wrapper that forgets it makes a host with two keys `Changed`, and with AA-1 nobody is asked, so land both together. **34**, `KnownHostsWriteFailure.Exception`.

## 4. Contradictions

- `HashNewHosts` and `hashHost` (AA-11); relative paths (AA-6).
- `Certificates`: null means "look beside the file" at `SshPublicKeyAuthentication` and throws at `SshAgentAuthentication`; `SshAuthenticationAttempt.CertificateId` is `SshCertificate.KeyId` escaped. Keep.
- Requests are records (`SshPasswordRequest`) or classes (`SshPasswordChangeRequest`). The rule is on paper only (part 3's `contract-login.md:69`): a class where a member is the other side's text, because a record's `ToString` prints it. Add it to README's S rules.

## 5. Host keys

**Today.** `KnownHostsVerifier` is the only public verifier; `SshHostResolver` wraps it in the internal `ConfiguredHostKeyVerifier` for a `HostKeyAlias`. `KnownHostsJudgement` decides in this order: revoked key or authority: refused; valid certificate: `AcceptCertificate`; policy without the bare key: refused, `Status` null; listed: `Accept`; else the prompt, told `Unknown` or `Changed` (also for a key of another type than the known ones). Without a prompt both are refused.

**Revoked:** no question, `Status` `Revoked`, message with `file:line`. A `@revoked` line that cannot be read revokes nothing and logs a Warning.

**A changed key that is refused** has `Status` `Changed`, `Context`, `Endpoint` and the text "The host … is known by other keys and has shown <type> <fingerprint>, which was not accepted.": no known key, no file. With `HostKeyAlias`, `Context.Endpoint` is the alias with port 22, the name that `AddAsync` needs. In a later key exchange (`SshTransportReceiver.cs:355`) `Changed` comes with the real endpoint: never offer to store that key.

**Places that AA-1 changes**
- `KnownHostsJudgement`: a refusal for `Changed` behind the `IsKnown` branch, by a flag of constructor and `ReadAsync`. `Settle()` then throws also when a host became `Changed` while the question was open; the loops in `KnownHostsVerifier` stay. The fuzz target calls the constructor (`tests/Darkraise.Imaging.Testing/Fuzzing/RemoteKnownHostsTarget.cs:195`).
- `KnownHostsText.NotAccepted`; `KnownHostsFileFinding` keeps the line of each own key (AA-3).
- Texts: `KnownHostsVerifier` (summary, remarks, `prompt`), `HostKeyPrompt`, `SshHostKeyException.Status`, `SshHostResolver.cs:79-82`.
- `SshHostResolverTrust`: an unset `StrictHostKeyChecking` becomes `ask`; `Answers.Ask` and the wrapper of `AskAboutNew` go.
- README 120-152 (sample `host-keys`), 985-990 (sample `certificates`), a sentence for AA-2; the spec, lines 376-381.
- Paper: the sample's scenario `refused-host-key` expects "asked once, with `Changed`" (contract.md:155, draft `Scenarios.cs:89-100`); now no question.

**Tests that pin the question** (set the flag, or expect the refusal)
- `KnownHostsVerifierTests`: `The_prompt_is_told_whether_the_host_is_new_or_shows_another_key`, `A_key_that_is_to_be_remembered_is_trusted_from_then_on`, `A_first_contact_is_asked_about_again_when_the_host_is_known_by_the_time_of_the_answer`, `Of_two_keys_accepted_at_once_for_a_new_host_one_is_asked_about_again`, `An_answer_that_accepts_holds_as_long_as_the_files_say_what_was_shown`
- `KnownHostsCertificateTests`: `A_certificate_that_does_not_count_leaves_the_key_and_the_prompt_is_told_why`, `A_line_without_a_marker_names_no_authority`, `The_key_is_stored_and_never_its_certificate_or_an_authority`
- `ConfiguredHostKeyVerifierTests.The_alias_is_what_a_person_is_asked_about_and_what_is_stored`
- `SshHostResolverTrustTests`: `What_becomes_of_a_key_that_is_not_trusted` (row ""), `Hosts_with_the_same_rules_share_a_verifier` ("asked" then shares the verifier of "web")
- `RemoteReadmeTests.A_new_host_is_asked_about_and_a_changed_one_is_refused`
- Green, but proving less without the flag: `KnownHostsVerifierTests.Connects_that_wait_hear_what_the_question_that_counted_was_about`, `.A_key_that_is_not_accepted_ends_in_an_exception_that_says_what_was_known` (row 4)

**SHA-1 (deferred item 3): add AA-7.** The name is that of `SshConnectionInfo.HostKeyAlgorithm`; null when whoever made the context did not say. `SshTransportReceiver.ContextOf` fills it from `exchange.Agreement.HostKey`; prompt and exception have it through `Context`. `KnownHostsVerifier.Question` must hold it too, or a yes to a SHA-2 signature also answers for a waiting connect with SHA-1. It helps after an `ssh_config` block with `+ssh-rsa`, where nobody was asked about `Legacy`. `Context.Key.KeySize` shows a short key already. Drop it first.

## Not settled by reading

- That the loops can stay under AA-1: a test where the host becomes `Changed` while others wait.
- .NET's Unix path of a named pipe (AA-13) is from memory: run `NamedPipe` on Linux.

## Not read

The packet, cipher and key exchange classes, the parsers of key files, most of the `SshAuthenticator*` walk, `KnownHostsFileEditor`, `KnownHostsFileStorage`.
