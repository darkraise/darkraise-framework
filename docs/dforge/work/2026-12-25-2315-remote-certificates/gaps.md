# The clauses that no test of the draft proves

Found by the three readers (`evidence/draft-*.md`); one row a gap. The phase fills **Tests** with `Class.Method`, several with `;`, in its commit; `evidence/work_check.py` holds it to that.
N32 is gone: `RemoteText.Escape` cuts at 256 characters by itself.

| Id | Rule | What has to be shown | Phase | Tests |
|---|---|---|---|---|
| N1 | 2 | `ReadUnverified` refuses more entries than `MaxCertificateEntries` | 4 | SshCertificateTests.Reading_one_unverified_keeps_to_the_limit_of_entries_too |
| N2 | 1 | A NUL in an option's name is refused (the draft accepts it) | 4 | SshCertificateTests.A_NUL_in_the_name_of_an_option_is_malformed |
| N3 | 3, 7 | A key file loads with a certificate beside it whose authority signed with SHA-1, or is of a newer type, and keeps it as unverified | 4 | CertificateFileTests.A_certificate_that_cannot_be_verified_here_comes_with_its_key |
| N4 | 7 | A `-cert.pub` with more entries than the limit: the key loads and the problem says so | 4 | CertificateFileTests.A_certificate_with_more_entries_than_the_limit_is_left_out |
| N5 | 7 | A `-cert.pub` beside a PEM file, and beside a PKCS#8 file | 4 | CertificateFileTests.The_certificate_beside_a_PEM_or_PKCS8_file_comes_with_its_key |
| N6 | 1 | `ssh-keygen` reads a certificate with empty lists and an empty key id (from the dropped test) | 4 | SshCertificateOpenSshTests.Ssh_keygen_reads_what_the_tests_sign |
| N7 | 11 | A line of 68 characters is refused for its length, the count of lines being right | 4 | PuttyKeyFileTests.A_line_has_at_most_64_characters_and_only_the_last_is_padded |
| N8 | 11 | Base64 padding in the middle of the lines is refused | 4 | PuttyKeyFileTests.A_line_has_at_most_64_characters_and_only_the_last_is_padded |
| N9 | 15 | A derivation that was cancelled leaves no secret in its buffers | 4 | PuttyKeyFileTests.A_derivation_that_was_cancelled_leaves_nothing_in_memory |
| N10 | 12 | A certificate over a security key as the algorithm of a PuTTY file is `Unsupported` | 4 | PuttyKeyFileTests.A_stored_certificate_over_a_security_key_is_unsupported |
| N11 | 16 | An RSA key in which only q^-1 is wrong is refused | 4 | PuttyKeyFileTests.An_RSA_key_in_which_only_the_inverse_of_a_prime_is_wrong_is_malformed |
| N12 | 18 | `LoadAsync` of an encrypted PuTTY file: a wrong passphrase, asked again, then the right one | 4 | SshPrivateKeyLoadTests.A_PuTTY_file_asks_again_after_a_wrong_passphrase |
| N13 | 18 | The same with no answer | 4 | SshPrivateKeyLoadTests.An_encrypted_PuTTY_file_without_a_passphrase_says_so |
| N14 | 12, 13 | Nobody is asked for an encrypted PuTTY file that is too large, damaged or encrypted in an unknown way | 4 | SshPrivateKeyLoadTests.Nobody_is_asked_for_a_PuTTY_file_that_cannot_be_opened |
| N15 | 17 | A stored certificate past a limit is `TooLarge` | 4 | PuttyKeyFileTests.A_stored_certificate_past_a_limit_is_too_large |
| N16 | 26 | A `@revoked` line whose certificate cannot be read gives a warning | 5 | KnownHostsCertificateTests.A_line_that_should_revoke_and_cannot_be_read_is_named_in_a_warning |
| N17 | 26 | A `@revoked` line for the authority that does not cover this host or port leaves it counting, without `ssh-keygen` | 5 | KnownHostsCertificateTests.A_line_that_revokes_for_other_hosts_changes_nothing_for_this_one |
| N18 | 28 | The warnings of a verification are waited for by a signal, not by a hundred yields | 5 | KnownHostsCertificateTests.Connects_whose_certificates_fail_alike_ask_once; KnownHostsCertificateTests.A_yes_to_one_certificate_is_none_to_another_that_has_come_to_be_judged_otherwise |
| N19 | 27 | A host known by another key shows a valid certificate: accepted, nobody asked, the file unchanged | 5 | KnownHostsCertificateTests.A_valid_certificate_wins_over_the_other_keys_that_a_host_is_known_by |
| N20 | 27 | No prompt callback and a certificate that fails: refused, with status and reason | 5 | KnownHostsCertificateTests.Without_a_prompt_a_certificate_that_does_not_count_ends_in_a_refusal_that_says_why |
| N21 | 27 | A revoked authority where `AllowsBareKey` is false | 5 | KnownHostsCertificateTests.Where_only_certificates_are_taken_nobody_is_asked_about_the_key |
| N22 | 26 | A security key as the authority of a line | 5 | KnownHostsCertificateTests.An_authority_may_be_a_security_key |
| N23 | 39 | The scripted server announces all three extensions together | 5 | SshServerPeerCertificateTests.What_the_server_announces_is_one_message; SshTransportCertificateTests.A_server_announces_that_it_takes_logins_bound_to_its_host_key |
| N24 | 23 | `AllowsBareKey` goes by the type of the key: `HostKeys = [RsaSha256]`, `HostCertificates = [RsaSha512]`, answer `Accept` goes on | 5 | SshTransportCertificateTests.Whether_a_key_is_taken_alone_goes_by_its_type |
| N25 | 21, 24 | A malformed certificate at a later exchange | 5 | SshTransportCertificateTests.A_damaged_certificate_at_new_keys_ends_the_connection |
| N26 | 22 | `rsa-sha2-512-cert-v01@openssh.com` agreed and the proof signed with `rsa-sha2-256` | 5 | SshTransportCertificateTests.The_host_proves_itself_with_the_algorithm_that_was_agreed_on |
| N27 | 23 | A certificate not yet valid, and a verifier that always answers `AcceptCertificate` | 5 | SshTransportCertificateTests.What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection |
| N28 | 23 | The same with an authority's signature that `AuthoritySignatures` leaves out | 5 | SshTransportCertificateTests.What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection |
| N29 | 23 | Expiry goes by the clock of the connection: a window in which the system's clock would judge otherwise | 5 | SshTransportCertificateTests.What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection |
| N30 | 24 | `Changed` from a certificate to one over another key, from a certificate to another bare key, and from a bare key to a certificate over another key | 5 | SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without |
| N31 | 24 | The same key without its certificate at a later exchange: the message says that the certificate is missing | 5 | SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys |
| N33 | 30 | A certificate type outside `KeyTypes` in an agent's list is an unsupported key and skipped | 6 | SshAgentCertificateTests.A_certificate_of_a_type_that_is_not_known_here_is_listed_as_a_key_that_cannot_be_used; SshAuthenticatorAgentCertificateTests.A_certificate_of_a_type_that_is_not_known_here_is_not_offered |
| N34 | 31 | A `webauthn-sk-ecdsa` signature over 4,096 bytes is refused | 6 | SshAgentCertificateTests.A_browsers_signature_has_a_limit_too |
| N35 | 38 | An agent that never answers the binding uses up the time limit and is passed over | 6 | SshAuthenticatorAgentCertificateTests.An_agent_that_never_answers_the_binding_is_passed_over |
| N36 | 32 | A loaded key's own certificates are offered, first, and once when the method has the same one | 6 | SshAuthenticatorCertificateTests.The_certificate_that_came_with_a_loaded_key_is_offered_first_and_once |
| N37 | 34a | The length of the host-bound form, host key included, decides whether an offer is too long | 6 | SshAuthenticatorCertificateTests.The_host_that_a_request_names_counts_for_its_length |
| N38 | 32 | A PuTTY file's stored certificate together with a method's list, and with an empty one | 6 | SshAuthenticatorCertificateFileTests.The_certificate_in_a_PuTTY_file_stands_in_front_of_the_list_of_the_method |
| N39 | 32 | A security key's `.pub` or `-cert.pub` beside a file that shows no public half does not hide that file | 6 | SshAuthenticatorCertificateFileTests.What_a_security_key_left_beside_a_file_does_not_hide_the_file |
| N40 | 34a | A certificate too long for a packet beside a key file: the key is offered | 6 | SshAuthenticatorCertificateFileTests.A_certificate_beside_a_file_that_is_too_long_leaves_the_key_its_turn |
| N41 | 39 | A key file with a host-bound signature | 6 | SshAuthenticatorCertificateFileTests.A_key_file_signs_for_the_host_that_the_request_names |
| N42 | 3 | An unverified certificate beside a key file is offered at a login | 6 | SshAuthenticatorCertificateFileTests.A_certificate_beside_a_file_that_cannot_be_verified_here_is_offered |
| N43 | 32 | A key partly accepted from the agent is not offered again by a key file | 7 | SshAuthenticatorAgentCertificateTests.A_key_that_was_accepted_from_the_agent_is_not_offered_from_its_file |
| N44 | 32 | The agent lists a certificate without its bare key, and the application has one over that key | 7 | SshAuthenticatorAgentCertificateTests.A_certificate_over_a_key_that_the_agent_lists_in_another_one_alone_is_passed_over |
| N45 | 31 | A login in which the agent answers in the form of a browser: the blob reaches the server unchanged | 7 | SshAuthenticatorSecurityKeyTests.The_signature_of_a_browser_reaches_the_server_unchanged |
| N46 | 35 | Two waits in one login, each with its own `Completion` | 7 | SshAuthenticatorSecurityKeyTests.Two_waits_in_one_login_end_each_by_itself |
| N47 | 35 | The link ends, or the caller cancels, while the callback runs | 7 | SshAuthenticatorSecurityKeyTests.The_wait_is_over_when_the_login_ends_while_the_callback_runs |
| N48 | 42 | The log says that a wait is over on the ways that fail | 7 | SshAuthenticatorSecurityKeyTests.The_wait_is_over_in_whatever_way_it_ends; SshAuthenticatorSecurityKeyTests.What_the_callback_throws_ends_the_login_before_the_agent_is_asked |
| N49 | 36 | A silent agent at a login | 7 | SshAuthenticatorAgentTests.An_agent_that_does_not_answer_in_time_is_passed_over |
| N50 | 37 | Another algorithm, nonsense and too much for a message are `NotTried`: the attempts are asserted | 7 | SshAuthenticatorAgentTests.A_key_that_the_agent_does_not_sign_with_is_passed_over |
| N51 | 37 | A key that was declined is asked for again in the walk after a partial success | 7 | SshAuthenticatorAgentCertificateTests.A_key_that_was_declined_is_asked_for_again_behind_a_partial_success |
| N52 | 37 | Two methods over one agent: a declined key is asked for once, its certificate and itself counted together | 7 | SshAuthenticatorAgentCertificateTests.A_key_that_was_declined_is_asked_for_once_in_a_walk |
| N53 | 27 | `HostKeys = []` with the real `KnownHostsVerifier`: a valid certificate connects, an expired one is refused without a question | 8 | SshConnectionCertificateTests.A_policy_with_certificates_alone_asks_nobody_about_a_key |
| N54 | 40 | A host certificate behind an `SshJumpRoute` | 8 | SshConnectionCertificateTests.A_jump_host_and_the_host_behind_it_are_each_trusted_by_their_certificate |
| N55 | 40 | `Info` of a connection that came back | 8 | SshConnectionCertificateTests.A_connection_that_came_back_names_the_certificate_of_its_own_connect |
| N56 | 41a | `HostKeyAlgorithms` with certificate names alone against a host without one | 8 | SshHostResolverCertificateTests.A_host_without_a_certificate_is_not_reached_where_the_lines_take_nothing_else |
| N57 | 41a | `PubkeyAcceptedAlgorithms` with certificates at a login | 8 | SshHostResolverCertificateTests.A_login_uses_a_certificate_as_far_as_the_lines_allow |
| N58 | 41 | An old encrypted PEM file with its certificate beside it: nobody is asked before the server has judged | 8 | SshHostResolverCertificateTests.An_old_key_file_with_a_certificate_beside_it_asks_nobody_before_the_server_has_judged |
| N59 | 41 | A stale `.pub` of a security key beside a PEM file keeps the file | 8 | SshHostResolverCertificateTests.A_stale_public_file_of_a_security_key_keeps_no_key_file_out |
| N60 | 41 | The file of a security key with no agent says to use `ssh-add`, without a question | 8 | SshHostResolverCertificateTests.The_file_of_a_security_key_that_no_agent_has_says_what_to_do_without_a_question |
| N61 | 41 | Certificates and `SecurityKeyWait` on the options of jump hosts | 8 | SshHostResolverCertificateTests.A_jump_host_has_its_own_certificates_and_says_when_its_security_key_waits |
| N62 | 41 | A PuTTY file with a stored certificate as `IdentityFile` | 8 | SshHostResolverCertificateTests.A_PuTTY_file_logs_in_with_the_certificate_that_it_stores |
| N63 | 41 | A certificate file that cannot be read at a later login is passed over, and the login goes on | 9 | SshHostResolverRenewalTests.A_certificate_file_that_cannot_be_read_at_a_later_login_is_passed_over |
| N64 | 10, 41 | The file of a security key whose key an agent has already offered or declined in this walk adds no attempt | 7 | SshAuthenticatorSecurityKeyTests.The_file_of_a_security_key_that_an_agent_has_offered_is_no_attempt |
