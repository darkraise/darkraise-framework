# The controls of the tests that run on CI alone

A test at a server or on Linux cannot be seen to fail on this PC, so it holds its own twin (D3 of the plan): the same way with only the refused property put right, or, where the test shows a good way, the state before it. Each `server` and `linux` test that `flows.md` names has its line here from the start, also one that is
older than this part. A phase that writes one, or changes what one of these expects, writes the line in the same commit: `- Class.Method: <what is put right in the twin, and what the refusal is held to>`, 20 characters at least, no two alike. The scenarios of the sample (`job`) have their failures at the scripted server, so they need none.

- LegacyServerTests.The_key_of_an_old_server_is_stored_found_again_and_refused_once_it_has_changed: the second connect finds the stored key with nobody to ask; another RSA key in the same line is refused with the status `Changed`. Phase 6 adds its `KnownKeys`
- SshHostCertificateTests.A_host_is_refused_when_its_key_or_its_authority_is_revoked: the same `@revoked` line for `another.example` connects by the certificate; each refusal is held to `Revoked` and to nobody being asked
- SshForwardTests.A_port_that_nobody_listens_on_is_reported_and_the_forward_goes_on: over the same dynamic forward the port of the server itself is reached after the closed one; the refusal is held to its reason and target
- SshReconnectTests.What_was_cut_comes_back_with_its_forwards: both forwards carry bytes before the cut, and the socket through them is reset by it; the end is held to a transient `RemoteConnectionException`
- SshJumpHostTests.A_host_is_reached_over_two_others: nothing is refused here; the verifier is asked for each of the three hosts in order, and the server names 127.0.0.1 as the client, which it does not for a direct connect
- SshResolvedHostTests.A_host_is_reached_by_the_name_that_a_file_gives_it: nothing is refused here; the name `inside` stands in no name service, so without the file there is no such host, and the endpoint is held to the one of the file
- SftpBrowsingTests.Renames_onto_another_file_only_when_told_to: the same rename with `overwrite` replaces the file; without it the refusal is held to `FileAlreadyExists` and to both contents as they were
