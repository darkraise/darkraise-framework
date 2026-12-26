# The controls of the tests that do not run on this PC

Nobody sees such a test fail here (D6 of the plan), so each carries its control in itself. One line a test, written in the commit that brings it: `- Class.Method: <what would turn it red, and the control it carries>`.

- CredentialManagerTests.Windows_keeps_a_generic_credential_without_a_user_name: a wrong type, a wrong size or a blob that is cut short; the same target is read as 1168 before the write and after the delete, and a write of one byte too many leaves the entry as it was
- CredentialManagerTests.The_store_keeps_its_secrets_in_the_credential_manager: a store that keeps nothing or loses the name's characters; before `SetAsync` and after `RemoveAsync` the same name gives null and is not in the list
- CredentialManagerTests.Each_import_that_reads_credentials_reaches_Windows: a wrong entry point throws and wrong arguments give another number; both calls ask for a name that nobody has and have to answer 1168, the control being that number and not merely a failure
- CredentialManagerTests.Windows_keeps_spaces_at_the_ends_of_a_name: a Windows that trims or refuses such a name, which the message shows; the name without its spaces has to read as 1168 while the one with them is there
- CredentialManagerTests.Windows_keeps_a_colon_and_an_equals_sign_in_an_application: a Windows that takes what stands before the sign for a namespace of its own, or refuses it; what stands behind the sign has to read as 1168
- CredentialManagerTests.Windows_finds_an_entry_without_the_LegacyGeneric_at_its_start: a Windows that keeps the two names apart or lists the entry under the shorter one; another name of the same application reads as 1168
- CredentialManagerTests.Windows_takes_two_cases_of_a_name_for_one: a Windows that keeps an entry for each case, also outside ASCII, which the list then shows; a third name, one character longer, stays an entry of its own with its own secret
- RunnerCredentialTests.What_the_store_keeps_outlives_the_logon_and_stays_on_this_computer: a store that writes for the session (1) or lets the entry roam (3); the same entry written by the vault of the session reads back as 1
- RunnerPageantTests.Pageant_lists_its_key_through_its_pipe: a wrong suffix, prefix or owner, so that no pipe is found; the window may not be looked for, and the same way finds nothing before Pageant runs and after it has ended
- RunnerPageantTests.Pageant_lists_its_key_through_its_window_alone: a wrong number, struct or mapping, for then Pageant gives 0; the connector is given no pipe, and finds nothing before Pageant runs and after it has ended
- RunnerPageantTests.Pageant_writes_the_name_of_its_pipe_for_ssh_config: a suffix of ours that is not Pageant's, or a line of another form; the file is Pageant's own, and core's connector lists the key by the name in it
- RunnerPageantTests.A_question_left_open_holds_up_the_window_and_not_the_pipe: a Pageant that signs without its question, or serves its window meanwhile; the window lists before the question, the pipe during it, and both waits end only with Pageant
- RunnerAgentTests.Windows_own_agent_lists_a_key_and_logs_in_with_it: another agent behind the pipe, or none; the same login fails before `ssh-add` has given it the key, and the list is empty before and after
- RunnerAgentOffTests.Without_Windows_agent_a_login_goes_on_with_its_next_method: an agent that runs, whose pipe is looked for first, or a connect with another limit, whose number stands in the reason; the first attempt is not tried and the second is the one accepted
- RunnerPortTests.A_port_of_the_runner_opens_and_keeps_its_settings: a setting that does not reach the driver; two sets that differ in each value are read back, and a second open while the port is open has to fail
