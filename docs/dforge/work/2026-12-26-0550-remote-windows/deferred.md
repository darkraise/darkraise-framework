## 1. A real serial adapter

- Kind: later
- Why: no computer of the project has a port. `SerialHardwareTests` does the whole check when `DARKRAISE_SERIAL_PORT` names one: ten minutes of a person who pulls the adapter out and puts it back, best with TX tied to RX, once with an FTDI or CP210x chip and once with a board that has USB of its own
- Affects: nothing

## 2. A type of the module for a login that keeps its password

- Kind: later
- Why: the README shows it as a sample class of 90 lines. Part 11 builds an application that uses it, and that shows whether a public type is worth its upkeep
- Affects: nothing

## 3. What only a person can look at

- Kind: later
- Why: gpg-agent's window with `enable-putty-support`; the button "no" of Pageant's question; the touch of a security key in Windows' agent; an elevated program beside a Pageant that is not, and the other way; an entry edited in the Control Panel; a store in a logon over SSH. Each has a test against a stand-in or a sentence in the README, and part 11's sample app is the easy way to look
- Affects: nothing

## 4. Core asks nobody who owns the pipe of an agent

- Kind: later
- Why: `SshAgentPipeConnector`, which an `IdentityAgent` line and the default agent use, connects at the level of identification and does not look at the owner. Windows' own agent runs as another user, so a rule needs a list of owners that are let in, for each name. The READMEs say what it means; `PageantConnector` does check
- Affects: nothing
