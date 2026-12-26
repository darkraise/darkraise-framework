S-F1 Medium SecretStoreSampleTests.cs:58: LoginSecrets learns of a refusal only from the next question. Server hangs up at last refusal, or stops offering password and a key lets in: refused stored password sent again at each login/reconnect. (rule 28, K2)
S-F2 Medium :33,:58: a jump host's password typed right at the third question (IsLast) is refused/discarded at first reconnect (rule 30).
S-F3 Low :38-46: RemoveAsync throwing before SetAsync; IsTyped false already.
S-F4 Low :35: no test holds that target's password typed right at third question is used again (IsLast=false).
S-F5 Low Win32UI/README.md:360: control characters not listed among refused.
edits: rule30 'RemoteSecret? known = held.Password is { } password ? new RemoteSecret(password.Span) : null;' -> 'RemoteSecret? known = null;' ; rule33 catch (Exception e) when (e is RemoteException or ArgumentException) {path is too long} -> only RemoteException
SERIAL (1-serial-product)
A-F1 Medium SerialTerminal.cs:127: no test holds registry key of public GetPortNames(); wrong path => empty list, all green (RunnerPortTests skips, and the step allows it; push 1 showed COM2). Same as E-F2 (RunnerPortTests.cs:18, portable-tests.yml:1683).
A-F2 Low SerialCalls.cs:9: comment "no logic", ErrorOf turns 0 into 31, no test shows the branch; "no test sees these calls work" outdated by RunnerPortTests.
A-F3 Low SerialTerminalLogTests.cs:62: "line for the end after Completion" held for a loss only, not for a disposal (SerialTerminal.cs:696-697 may be swapped, green).
PAGEANT
C-F1 Medium PageantTurn.cs:84: "still waits" is transient but a login whose only method is Pageant makes it NotTried => SshAuthenticationException, never transient => SshReconnectingConnection stops for good while the question is on screen. SshAuthenticatorAgent.cs:38, SshAuthenticatorWalk.cs:266, SshReconnectingConnection.cs:348. No flow, README silent (README Win32UI:293-296).
C-F2 Medium PageantTurn.cs:140: any left exchange counts as an open question, also a list that would end in ms; all that wait fail with an untrue reason; a server with a forwarded agent can cause it in a loop. The code follows rule 20 to the letter.
C-F3 Low SshAgentConnectorTests.cs:200: nobody holds rule 37's 250 ms (20*ConnectMilliseconds stays green).
C-F4 Low PageantConnectorTests.cs:698: waits for mapping gone, turn given back after it: rare false red.
CI/DOCS
E-F1 Medium RunningPageant.cs:67 / portable-tests.yml:1679: Pageant started with no end of its own and inherits the pipe tee reads; if the test program dies, the step hangs to the job's 15 min and the logs are lost.
E-F3 Low remote-check.sh:112: names with ':' in a case's argument left out of the not-run list.
E-F4 Low portable-tests.yml:1711: native floor 250 of ~414.
E-F5 Low test_remote_ci_scope.py:350: hash test checks word order only.
E-F6 Low Win32UI/README.md:251: hanging read: sentence wrong (probe still finds the loss).
E-F7 Low Win32UI/README.md:360: control characters (= S-F5).
E-F8 Low deferred.md 3: does not say that nothing of the Credential Manager is tried on this PC.
SERIAL TERMINAL TESTS (all under tests/Darkraise.Win32UI.Tests/Remote)
D-F1 Medium SerialHardwareTests.cs:68: any device that echoes what is typed is taken for "TX tied to RX"; the test then sends 20,000 random bytes to e.g. a router's console, demands them back, and is red on a healthy port before lines, break, pull-out and reopen have run. Only proof of E51 and N14, never run (item 1 of deferred.md).
D-F2 Low SerialTerminalScheduleTests.cs:135: a fault of the reader or the clock task shows as a 10 s hang, its exception never told (117-119 print only the Status).
D-F3 Low SerialTerminalEndTests.cs:391: ThrowsAnyAsync<Exception> over writing.WaitAsync(Limit) passes on the TimeoutException too: rule 10's "leaves nobody waiting" is not shown for a driver that ignores the token of its write.
D-F4 Low SerialTerminalReadTests.cs:140: E18 does not hold "resume at 512 KiB" of rule 7 (ResumeAt = 1 should stay green).
D-F5 Low SerialTerminalWriteTests.cs:100, BreakTests.cs:145, EndTests.cs:61: bare waits of 20 ms stand for "nothing happens"; contract.md says they give way to a test clock where a phase touches them.
D-F6 Low SerialTerminalReadTests.cs:304: orphaned comment above AssertLostAsync.
