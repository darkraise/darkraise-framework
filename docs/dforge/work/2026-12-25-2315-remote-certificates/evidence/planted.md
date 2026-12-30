# Faults to plant

Each one breaks one clause of a security rule, and the tests beside it have to go red. The phase that has the code open writes the entry into `planted.py`; `Nn` and `Un` stand for the tests that `gaps.md` and `flows.md` name then.
A phase that changes a security rule, or finds one here without a fault, adds a row. What `planted.py` does stands in the plan, D3.

| Id | Rule | The fault | Tests that go red | Phase |
|---|---|---|---|---|
| F1 | 1 | Bytes behind the end of a certificate are taken: the end is not asked for, and what stands behind it is cut off before the signature is read | SshCertificateTests.What_is_no_certificate_or_not_signed_by_its_authority_is_refused | 4 |
| F2 | 2 | The number of principals is not held against `MaxCertificateEntries`, by either way to read one | SshCertificateTests.As_many_entries_as_the_limit_are_within_it_and_one_more_is_not; N1 | 4 |
| F3 | 3 | The authority's signature is not verified | SshCertificateTests.What_is_no_certificate_or_not_signed_by_its_authority_is_refused; SshCertificateTests.No_certificate_with_a_changed_bit_is_a_verified_one | 4 |
| F4 | 3 | A signature that cannot be checked here counts as verified | SshCertificateTests.A_signature_that_cannot_be_checked_here_leaves_the_certificate_unverified | 4 |
| F5 | 5 | Any authority will do | CertificateCheckTests.The_first_problem_there_is_is_named | 4 |
| F6 | 5 | A critical option is overlooked | CertificateCheckTests.The_first_problem_there_is_is_named | 4 |
| F7 | 4, 5 | A certificate still holds at the moment it ends | CertificateCheckTests.A_certificate_is_valid_from_its_first_moment_until_its_last_but_not_at_it | 4 |
| F8 | 5, 6 | No principals at all means every host | CertificateCheckTests.A_principal_is_one_pattern_for_the_name_or_the_address_of_the_host | 4 |
| F9 | 5 | The algorithm that the authority signed with is not looked at | CertificateCheckTests.The_authority_signs_with_an_algorithm_of_the_connection | 4 |
| F10 | 5 | A short RSA key is good enough for an authority | CertificateCheckTests.An_RSA_authority_needs_as_long_a_key_as_any_other_RSA_key_of_the_connection | 4 |
| F11 | 9 | The application is left out of what a security key has signed | SecurityKeySignatureTests.A_signature_holds_for_its_application_data_and_key_alone | 4 |
| F12 | 10 | A security key's file asks for its passphrase before it is refused | OpenSshKeyFileTests.The_file_of_a_security_key_sends_its_user_to_the_agent | 4 |
| F13 | 7 | A certificate over another key is taken from beside the file | CertificateFileTests.A_certificate_that_does_not_count_is_left_out_with_the_reason | 4 |
| F14 | 13 | The memory that Argon2 is asked for is not held against its limit | PuttyKeyFileTests.What_a_file_asks_of_Argon2_is_held_against_the_limits_before_it_is_done | 4 |
| F15 | 15 | The MAC is not compared | PuttyKeyFileTests.A_changed_byte_in_any_field_is_found_by_the_MAC | 4 |
| F16 | 15 | The comment is left out of the MAC | PuttyKeyFileTests.A_changed_byte_in_any_field_is_found_by_the_MAC | 4 |
| F17 | 15 | What was decrypted stays in its buffer | PuttyKeyFileTests.Nothing_of_a_key_is_left_in_memory | 4 |
| F18 | 16 | Halves that do not belong together are taken | PuttyKeyFileTests.A_private_part_that_is_not_that_of_the_public_half_is_malformed | 4 |
| F19 | 16 | q^-1 of an RSA key is not checked | N11 | 4 |
| F20 | 26, 27 | An authority that a line revokes still counts | KnownHostsCertificateTests.A_revoked_key_and_a_revoked_authority_are_refused_without_a_question; N21 | 5 |
| F21 | 27 | The key of a revoked certificate is not revoked | KnownHostsCertificateTests.A_revoked_certificate_revokes_its_key_for_the_file_too | 5 |
| F22 | 26 | A line without a marker names an authority | KnownHostsCertificateTests.A_line_without_a_marker_names_no_authority | 5 |
| F23 | 25, 27 | The question does not say that the certificate failed | KnownHostsCertificateTests.A_certificate_that_does_not_count_leaves_the_key_and_the_prompt_is_told_why | 5 |
| F24 | 27 | A person is asked about a bare key that the policy does not take | KnownHostsCertificateTests.Where_only_certificates_are_taken_nobody_is_asked_about_the_key | 5 |
| F25 | 27 | With nobody to ask, a key whose certificate fails is let through | N20 | 5 |
| F26 | 20 | The certificates do not lead for a host that an authority covers | KexListsTests.A_certificate_that_was_asked_for_leads_and_the_others_stand_behind_the_keys | 5 |
| F27 | 22 | The host's proof by another algorithm than was agreed is taken | N26 | 5 |
| F28 | 22 | The host's proof is not verified | SshTransportCertificateTests.What_is_no_certificate_or_not_the_hosts_ends_the_connect_before_anybody_is_asked | 5 |
| F29 | 23 | `AcceptCertificate` is believed without a look at the certificate | SshTransportCertificateTests.A_certificate_that_the_verifier_trusts_has_to_hold | 5 |
| F30 | 23 | `Accept` is enough where the policy takes no bare key | SshTransportCertificateTests.What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone | 5 |
| F31 | 23 | Expiry goes by the system's clock | N29 | 5 |
| F32 | 24 | A later exchange compares the key and not the whole certificate | SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys | 5 |
| F33 | 33 | A PK_OK for another certificate is taken | SshAuthenticatorCertificateTests.An_ok_has_to_show_the_certificate_that_was_offered | 6 |
| F34 | 33 | A certificate over a short RSA key is offered | SshAuthenticatorCertificateTests.A_certificate_over_a_small_RSA_key_is_not_offered | 6 |
| F35 | 32 | A key that was accepted already is offered again in a certificate | SshAuthenticatorCertificateTests.After_a_partial_success_neither_the_key_nor_a_certificate_over_it_is_offered_again; U16 | 6 |
| F36 | 32 | A key file is opened before the server has judged | SshAuthenticatorCertificateFileTests.Nobody_is_asked_for_a_passphrase_when_the_server_refuses_the_certificate_and_the_key | 6 |
| F37 | 34a | The length of a signed request is not measured | N37; N40 | 6 |
| F38 | 31 | A browser's signature is taken for any key | SshAgentCertificateTests.A_browsers_signature_is_taken_for_that_of_an_ECDSA_security_key_alone | 6 |
| F39 | 38 | Any answer of the agent means bound | SshAgentBindingTests.Only_the_word_for_success_is_a_binding | 6 |
| F40 | 38, 39 | The login names the bare key of a host that showed a certificate | SshConnectionCertificateTests.The_login_names_the_host_that_was_proved | 6 |
| F41 | 35 | The user is asked for a touch before the server wants the key | SshAuthenticatorSecurityKeyTests.The_application_is_told_when_the_server_would_take_the_key | 7 |
| F42 | 35 | The wait is not over when the callback throws | SshAuthenticatorSecurityKeyTests.What_the_callback_throws_ends_the_login_before_the_agent_is_asked | 7 |
| F43 | 36 | The binding has no limit | SshAuthenticatorAgentCertificateTests.All_that_comes_before_the_list_has_one_limit | 7 |
| F44 | 37 | A key that its user declined is asked for again | N52 | 7 |
| F45 | 37 | A fault of the agent passes for a no of its user | N50 | 7 |
| F46 | 41b | The key of a host that an authority covers is stored unasked | SshHostResolverTrustTests.The_key_of_a_new_host_that_an_authority_covers_is_not_stored_unasked; SshHostResolverCertificateTests.A_new_host_is_stored_unasked_unless_an_authority_covers_it | 8 |
| F47 | 41a | A part of the list that is empty means the default | SshHostResolverAlgorithmsTests.Each_list_works_on_the_one_of_the_module; SshHostResolverCertificateTests.A_host_without_a_certificate_is_not_reached_where_the_lines_take_nothing_else; SshHostResolverCertificateTests.A_login_uses_a_certificate_as_far_as_the_lines_allow | 8 |
| F48 | 41 | An old PEM file asks for its passphrase before the server has judged | N58 | 8 |
| F49 | 41 | A certificate is read once, as the host is resolved | SshHostResolverRenewalTests.A_certificate_renewed_on_disk_is_found_when_a_connection_comes_back; SshHostResolverRenewalTests.A_key_replaced_with_its_certificate_is_found_when_a_connection_comes_back; SshHostResolverRenewalTests.The_certificates_of_a_jump_host_and_of_the_host_behind_it_are_read_again | 9 |
| F50 | 41 | A certificate file that cannot be read ends the login | SshHostResolverRenewalTests.A_certificate_file_that_cannot_be_read_at_a_later_login_is_passed_over | 9 |
| F51 | 21 | What the host shows is not held against the type that was agreed | SshTransportCertificateTests.What_is_no_certificate_or_not_the_hosts_ends_the_connect_before_anybody_is_asked | 5 |
| F52 | 28 | `AcceptAndRemember` stores the certificate | KnownHostsCertificateTests.The_key_is_stored_and_never_its_certificate_or_an_authority | 5 |
| F53 | 40 | The connection names a certificate although the key itself was accepted | SshConnectionCertificateTests.The_connection_names_the_certificate_that_vouched_for_the_host | 8 |
| F54 | 2 | A NUL in the name of an option is taken | N2 | 4 |
| F55 | 26 | A line that should revoke and cannot be read is dropped without a word | N16 | 5 |
| F56 | 23 | What the policy allows an authority to sign with does not reach the verifier or the check behind it | N28; SshTransportCertificateTests.The_verifier_judges_by_what_the_connection_asks_of_an_authority | 5 |
| F57 | 27 | A yes that another connect got counts without a look at one's own certificate | KnownHostsCertificateTests.A_yes_to_one_certificate_is_none_to_another_that_has_come_to_be_judged_otherwise | 5 |
