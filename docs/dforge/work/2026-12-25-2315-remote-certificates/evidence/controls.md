# The controls of the tests that run on CI alone

A test at a server or on Linux cannot be seen to fail on this PC, so it holds its own twin (D4 of the plan): the same login or connect with only the refused property put right. One line a test, written in the commit that brings it, for the
draft's server tests in phase 10: `- Class.Method: <what is put right in the twin, and the reason that the refusal is held to>`. A good way names the refused twin.

- SshAgentOpenSshTests.A_key_that_was_added_for_one_host_signs_for_that_host_alone: the same login over a connection that is bound to the host the key was added for is accepted, before and after; unbound it is `NotSigned` by the agent's refusal, and bound to another host the key is not listed
- SshKeyFileTests.The_certificate_beside_a_key_file_of_each_format_logs_in: the certificate file is put beside the same key file, which alone is refused, because the server knows the authority and not the key
- SshUserCertificateTests.A_certificate_that_ssh_keygen_signed_logs_in: the refused twin is over the same key, signed by the same authority for the user `somebody`; the log says `name is not a listed principal`
- SshUserCertificateTests.The_key_logs_in_after_a_certificate_that_the_server_refuses: for each of five reasons the certificate is made again with that one property right, and accepted; the log names each reason but the unknown authority, for which `sshd` writes nothing
- SshUserCertificateTests.The_server_runs_the_command_that_a_certificate_forces: the certificate without `force-command` runs what the client asks for; nothing is refused here, the output is what differs
- SshUserCertificateTests.The_key_logs_in_where_no_certificate_is_known: the same login at the OpenSSH servers ends with the certificate; at Dropbear it is `Refused` and the key in it `Accepted`
- SshHostCertificateTests.A_covered_host_that_shows_no_certificate_is_asked_about: the same line for another host gives the question without a problem, and where OpenSSH may show its certificate nobody is asked; the question is held to `Missing`
- SshHostCertificateTests.A_host_is_refused_when_its_key_or_its_authority_is_revoked: the same `@revoked` line for `another.example` connects by the certificate; each refusal is held to the status `Revoked` and to nobody being asked; where the bare key would do, the host of a revoked authority shows that, and the question is held to `Missing`
- SshKeyFileTests.Each_file_that_puttygen_writes_logs_in: the refused twin is the plain file of each type before `authorized_keys` has the keys that PuTTYgen printed
- SshKeyFileTests.A_certificate_that_puttygen_stored_is_offered_before_anybody_is_asked: the server is told of the authority; before that it refuses the stored certificate, the listed one and the key, and the passphrase is asked for zero times
- SshSecurityKeyTests.A_key_that_wants_a_PIN_is_refused_without_one: the same key signs with the flag for a PIN too, by its line and by its certificate; the log says `user verification requirement not met`
- SshSecurityKeyTests.A_key_whose_line_wants_no_touch_logs_in_without_one: the refused twin is the same untouched signature under a line without `no-touch-required`; the log says `user presence (authenticator touch) requirement not met`
- SshSecurityKeyTests.A_certificate_that_wants_no_touch_logs_in_without_one: the refused twin is the certificate without the extension `no-touch-required`, under the same line of the authority; the log names the missing touch
- SshResolvedHostTests.The_certificates_that_the_files_name_reach_a_host: two refused twins: the same files without the `CertificateFile` line (`Refused`), and with another authority in `known_hosts` (status `Unknown`, nobody to ask)
- SshUserCertificateTests.A_certificate_over_each_type_of_key_logs_in: the refused twin is a certificate over the same key by an authority that the server was not told of; it and the key are `Refused`
- SshUserCertificateTests.An_expired_certificate_is_refused_and_the_login_goes_on: the certificate without an end is accepted; the log says `Certificate invalid: expired`
- SshHostCertificateTests.A_host_is_trusted_by_the_authority_of_its_certificate: the refused twin is the same connect with a line for another authority: status `Unknown`, with the certificate of the real one in the context
- SshHostCertificateTests.A_certificate_for_another_name_leaves_the_key_to_a_person: under the name in the certificate nobody is asked; under the other the question is held to `WrongHost`
- SshSecurityKeyTests.A_security_key_of_each_kind_logs_in: the refused twin is the same login before the server knows the keys, which then asks for no signature
- SshSecurityKeyTests.A_certificate_over_a_security_key_logs_in: the refused twin is the same certificate before the server is told of the authority, and no signature is asked for
- SshSecurityKeyTests.A_signature_without_a_touch_is_refused: the same two keys with the flag of a touch log in; the log says that the requirement of user presence is not met
- SshAlgorithmTests.Each_algorithm_that_a_server_shares_with_the_policy_works: the refused twin is a policy whose only host key algorithm is one that no server has a key for: no agreement, a `RemoteProtocolException`
- SshHostAgentTests.A_security_key_that_ssh_keygen_made_logs_in: the refused twin is the same login before `authorized_keys` has the two keys, which then asks for no touch
- SshHostAgentTests.A_certificate_that_ssh_add_took_along_logs_in: the refused twin is the same agent before the server is told of the authority: the certificate and the key are both `Refused`
- SshHostAgentTests.A_key_that_was_added_for_one_host_logs_in_there_alone: with `-h next` added the same key logs in at the other host; without it the attempt is `NotTried`, held to the text that the agent holds no key that may be used
- SshForwardedAgentTests.A_program_on_the_server_logs_in_with_a_certificate_of_the_agent: the refused twin is the same key without its certificate in the agent: `Permission denied`
- SshForwardedAgentTests.A_key_that_was_added_for_a_way_leads_a_program_to_its_end_and_nowhere_else: with `-h 'here>third'` added the same program gets in at the third host, which refused it before with `Permission denied`
- SshOtherHostTests.A_host_proves_itself_with_a_security_key: the refused twins are a line with the same key for `another.example`, and one with another authority: status `Unknown`, nobody to ask
- SshOtherHostTests.A_certificate_that_does_not_count_is_told_to_a_person_or_ends_the_connect: a certificate with that one property right, or the policy or line that takes it, connects with nobody asked; each question is held to its `HostCertificateProblem`, each refusal to its words
- SshOtherHostTests.New_keys_come_after_the_time_of_the_certificate_has_run_out: the next connect to the same host is asked about, held to `Expired`, so the time had run out for certain
- SshOtherHostTests.A_jump_host_and_the_host_behind_it_each_show_their_certificate: two refused twins, each with another authority for one of the hosts; the exception names the host it is about
