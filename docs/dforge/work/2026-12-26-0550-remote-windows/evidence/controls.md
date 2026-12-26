# The controls of the tests that do not run on this PC

Nobody sees such a test fail here (D6 of the plan), so each carries its control in itself. One line a test, written in the commit that brings it: `- Class.Method: <what would turn it red, and the control it carries>`.

- CredentialManagerTests.Windows_keeps_a_generic_credential_without_a_user_name: a wrong type, a wrong size or a blob that is cut short; the same target is read as 1168 before the write and after the delete, and a write of one byte too many leaves the entry as it was
- CredentialManagerTests.The_store_keeps_its_secrets_in_the_credential_manager: a store that keeps nothing or loses the name's characters; before `SetAsync` and after `RemoveAsync` the same name gives null and is not in the list
- CredentialManagerTests.Each_import_that_reads_credentials_reaches_Windows: a wrong entry point throws and wrong arguments give another number; both calls ask for a name that nobody has and have to answer 1168, the control being that number and not merely a failure
