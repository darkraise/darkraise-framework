# The controls of the tests that run on CI alone

A test at a server or on Linux cannot be seen to fail on this PC, so it holds its own twin (D4 of the plan): the same connect or login with only the refused property put right, in the same test. One line a test, in the commit that brings it:
`- Class.Method: <what is put right in the twin, and the reason that the refusal is held to>`. A good way names the refused twin. The lines below are for the draft's two tests, which phase 9 holds to them, and for the tests of earlier parts that the draft lets run at the old server.

- LegacyServerTests.An_old_server_is_reached_with_the_legacy_profile_alone: the same options with `Modern` are refused with the kind `KeyExchange`, and with a minimum of 2,048 bits with the kind `HostKey`; only the policy differs
- LegacyServerTests.Each_legacy_algorithm_that_a_server_has_works: the policy has the one member in its list and `Info` has to name it, so a connection that took another algorithm is red; what a server does not offer is not in its row, by `offers.json`
- SshLoginTests.A_password_logs_in: the same login with a wrong password is refused, in the test `A_wrong_password_is_refused`
- SshLoginTests.A_wrong_password_is_refused: the same login with the right password goes through, in the test `A_password_logs_in`
- SshLoginTests.A_key_file_logs_in_to_the_server_that_was_announced: the key file is the one that `servers.py` announces for the server; at the old one it is the RSA key, which `Modern` cannot log in with there
- SshSessionTests.A_command_gives_its_status_and_both_outputs: the status and both outputs are compared, and the status is not 0
- SshSessionTests.A_signal_ends_a_command: the command would run for longer than the test may take, so only the signal ends it in time
- SshSessionTests.A_shell_sees_how_large_its_terminal_is: the size is changed while the shell runs, and both sizes have to come back from the program in it
- SshChannelTests.Many_commands_run_at_once: every command's own output is compared, so a channel that mixed them up is red
- SshTransferTests.Both_ways_stay_whole_while_the_keys_are_replaced: each block that comes back is compared with the one that was sent, and the keys have to have been replaced at least four times
- SftpBrowsingTests.Lists_what_the_host_has: the entries were made by commands on the host itself, and names, kinds, sizes, rights and times are held to those
- SftpTreeTests.Moves_a_tree_of_odd_names_each_way: the tree that came back is compared with the one that was sent, name by name and byte by byte
- ServerProgramsTests.A_server_that_takes_a_login_with_SHA1_alone_starts: the same login of the container's own client without the line that allows `ssh-rsa` is refused with "Permission denied"
- ServerProgramsTests.A_server_with_nothing_but_a_cipher_in_CBC_mode_starts: the same login without `-c aes256-cbc` is refused, and the client names that cipher as all that the server offers
- ServerProgramsTests.A_server_with_a_host_key_of_1024_bits_starts: the same login that wants the host to sign with `ssh-rsa` is refused for the type of the host key, so the good one was signed with SHA-2; `ssh-keygen -l` says the size
- ServerProgramsTests.A_server_of_the_users_own_ends_by_itself_and_says_why_it_did_not_start: the same server without the broken line starts, and ends by the limit, whose code 124 is compared
